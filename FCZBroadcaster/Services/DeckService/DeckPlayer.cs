using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Services.AudioService;

namespace FCZBroadcaster.Services.DeckService
{
    public class DeckPlayer : IDeckPlayer
    {
        private readonly IConfigurationService _configurationService;
        private MediaFile? _currentTrack;
        private AudioFileReader? _audioFileReader;
        private WaveOutEvent? _waveOut;
        private readonly System.Timers.Timer _positionTimer;
        private float _volume = 1.0f;
        private float _broadcastGainApplied = 1.0f;
        private float _duckMultiplier = 1.0f;
        private volatile bool _localMuted;

        /// <summary>Silence this deck on the local speakers only (stream keeps playing it).</summary>
        public bool LocalMuted
        {
            get => _localMuted;
            set => _localMuted = value;
        }
        
        // PRODUCER-CONSUMER ARCHITECTURE: Separate decoder thread from playback thread
        // This eliminates file I/O in the audio callback (the #1 cause of stuttering)
        private readonly LockFreeRingBuffer _localRingBuffer;
        private readonly LockFreeRingBuffer _broadcastRingBuffer;
        private Thread? _decoderThread;
        private CancellationTokenSource? _decoderCts;
        private readonly object _fileLock = new object();  // Only for file operations
        
        private WaveFormat? _sourceFormat;
        private ISampleProvider? _broadcastResampler;
        private int _lastTargetSampleRate;
        private bool _streamingMode = false;
        private bool _trackFinishedTriggered = false;
        private int _trackEndFinalized; // 0 = not finalized, 1 = done (Interlocked)
        private bool _wasPlayingBeforeStreaming = false;
        private bool _isActuallyPlaying = false;
        private bool _lastStopWasTrackEnd;
        private volatile bool _outputGateOpen;
        // Paused (not stopped): Play resumes from the same position instead of restarting the song.
        private volatile bool _isPaused;
        // Playback "generation": bumped on every load / play / restart / seek / stop. End-of-track work
        // started for an older generation (audio or decoder thread) is ignored, so a late finish signal
        // can never stop a song that has just been (re)started — the cause of decks freezing on song change.
        private int _gen;
        // Repeat: the decoder loops the file itself (gapless) instead of stopping and restarting.
        private volatile bool _loopEnabled;

        public bool LoopEnabled
        {
            get => _loopEnabled;
            set => _loopEnabled = value;
        }

        /// <summary>Raised (on the UI thread) each time a repeating track starts over.</summary>
        public event EventHandler? TrackLooped;

        private int NewGeneration() => Interlocked.Increment(ref _gen);

        // Buffer sizes for professional broadcast quality
        private const int RING_BUFFER_SIZE = 176400;  // 2 seconds @ 44.1kHz stereo
        private const int DECODER_CHUNK_SIZE = 8192;   // Read 8K samples at a time
        private const int MIN_BUFFER_LEVEL = 44100;    // 0.5s minimum before playback

        public event EventHandler<MediaFile>? CurrentTrackChanged;
        public event EventHandler<TimeSpan>? PlaybackPositionChanged;
        public event EventHandler<DeckPlaybackState>? PlaybackStateChanged;

        public MediaFile? CurrentTrack => _currentTrack;
        public bool IsPlaying => _streamingMode
            ? _isActuallyPlaying
            : (_waveOut?.PlaybackState == NAudio.Wave.PlaybackState.Playing);
        /// <summary>
        /// Position the listener actually hears: the decoder runs up to ~2 s ahead, so subtract what is still
        /// buffered. (Using the decoder position made the timer run ahead and then freeze at the end of a song.)
        /// </summary>
        public TimeSpan CurrentPosition
        {
            get
            {
                var reader = _audioFileReader;
                var fmt = _sourceFormat;
                if (reader == null) return TimeSpan.Zero;
                TimeSpan decoded, total;
                try { decoded = reader.CurrentTime; total = reader.TotalTime; }
                catch { return _lastReportedPosition > TimeSpan.Zero ? _lastReportedPosition : TimeSpan.Zero; }
                if (fmt == null || fmt.SampleRate <= 0 || fmt.Channels <= 0) return decoded;

                var buffer = _streamingMode ? _broadcastRingBuffer : _localRingBuffer;
                double bufferedSec = buffer.AvailableRead / (double)(fmt.SampleRate * fmt.Channels);
                var played = decoded - TimeSpan.FromSeconds(bufferedSec);
                if (played < TimeSpan.Zero)
                    played = _loopEnabled && total > TimeSpan.Zero ? played + total : TimeSpan.Zero; // just looped
                if (total > TimeSpan.Zero && played > total) played = total;
                return played;
            }
        }
        public float Volume => _volume;
        public bool LastStopWasTrackEnd => _lastStopWasTrackEnd;
        public void ClearLastStopWasTrackEnd() => _lastStopWasTrackEnd = false;

        private TimeSpan _lastReportedPosition = TimeSpan.FromSeconds(-1);

        private void OnPositionTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
        {
            if (!_outputGateOpen && !_isActuallyPlaying)
                return;

            var pos = CurrentPosition;
            if (pos >= _lastReportedPosition && (pos - _lastReportedPosition).TotalSeconds < 0.2)
                return;

            _lastReportedPosition = pos;
            PlaybackPositionChanged?.Invoke(this, pos);
        }

        /// <summary>Copy of the audio for the studio animations (beat, spectrum). Never alters the sound.</summary>
        private readonly FCZBroadcaster.Helpers.AudioPulse.Tap _pulse = FCZBroadcaster.Helpers.AudioPulse.CreateTap();

        public DeckPlayer(IConfigurationService configurationService)
        {
            _configurationService = configurationService;
            _positionTimer = new System.Timers.Timer(250);
            _positionTimer.Elapsed += OnPositionTimerElapsed;
            _positionTimer.AutoReset = true;
            
            // Initialize lock-free ring buffers
            _localRingBuffer = new LockFreeRingBuffer(RING_BUFFER_SIZE);
            _broadcastRingBuffer = new LockFreeRingBuffer(RING_BUFFER_SIZE);
        }

        private void CloseOutputGate()
        {
            _outputGateOpen = false;
            _isActuallyPlaying = false;
        }

        private async Task OpenOutputGateAfterPrefillAsync()
        {
            await Task.Run(() =>
            {
                int timeout = 0;
                while (timeout < 400)
                {
                    bool localReady = _streamingMode || _localRingBuffer.AvailableRead >= MIN_BUFFER_LEVEL;
                    bool broadcastReady = _broadcastRingBuffer.AvailableRead >=
                        (_streamingMode ? MIN_BUFFER_LEVEL / 4 : MIN_BUFFER_LEVEL);
                    if (localReady && broadcastReady)
                        return;

                    Thread.Sleep(10);
                    timeout += 10;
                }
            });

            _outputGateOpen = true;
            _isActuallyPlaying = true;
        }

        public async Task LoadTrackAsync(MediaFile mediaFile)
        {
            if (mediaFile == null || string.IsNullOrEmpty(mediaFile.FilePath) || !File.Exists(mediaFile.FilePath))
                return;

            NewGeneration();
            CloseOutputGate();
            StopDecoderThread();

            _currentTrack = mediaFile;
            _isPaused = false;
            _lastStopWasTrackEnd = false; // a load is never a natural track end
            _trackFinishedTriggered = false;
            Interlocked.Exchange(ref _trackEndFinalized, 0);

            lock (_fileLock)
            {
                // Stop and dispose any existing WaveOut
                if (_waveOut != null)
                {
                    try
                    {
                        _waveOut.PlaybackStopped -= OnPlaybackStopped;
                        _waveOut.Stop();
                        _waveOut.Dispose();
                    }
                    catch { }
                    _waveOut = null;
                }

                // Dispose any existing audio file reader
                _audioFileReader?.Dispose();

                // Clear buffers
                _localRingBuffer.Clear();
                _broadcastRingBuffer.Clear();
                _broadcastResampler = null;
                _lastReportedPosition = TimeSpan.Zero;

                // Load new track
                _audioFileReader = new AudioFileReader(_currentTrack.FilePath);
                _sourceFormat = _audioFileReader.WaveFormat;
                _audioFileReader.CurrentTime = TimeSpan.Zero;

                // Keep MediaFile.Duration aligned with real decoder length (fixes early waveform end)
                if (_audioFileReader.TotalTime > TimeSpan.Zero)
                    _currentTrack.Duration = _audioFileReader.TotalTime;

                _positionTimer.Stop();
                _wasPlayingBeforeStreaming = false;
                CloseOutputGate();
                PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Stopped);
            }

            CurrentTrackChanged?.Invoke(this, _currentTrack);
            PlaybackPositionChanged?.Invoke(this, TimeSpan.Zero);
            
            await Task.CompletedTask;
        }

        public async Task PlayTrackAsync(MediaFile mediaFile)
        {
            NewGeneration();
            CloseOutputGate();

            // If same track is already loaded, just play it
            if (_currentTrack != null && _currentTrack.FilePath == mediaFile?.FilePath && _audioFileReader != null)
            {
                if (_isPaused && !_trackFinishedTriggered)
                {
                    // RESUME from the paused position (works on air, where there is no local WaveOut,
                    // and after a Normal/Caller switch, where the WaveOut was recreated).
                    _isPaused = false;
                    StartDecoderThread();
                    if (!_streamingMode && _sourceFormat != null)
                    {
                        if (_waveOut != null && _waveOut.PlaybackState == NAudio.Wave.PlaybackState.Paused)
                        {
                            _waveOut.Play();
                        }
                        else
                        {
                            if (_waveOut != null)
                            {
                                try { _waveOut.PlaybackStopped -= OnPlaybackStopped; _waveOut.Stop(); _waveOut.Dispose(); } catch { }
                                _waveOut = null;
                            }
                            var localProvider = new RingBufferSampleProvider(_localRingBuffer, _sourceFormat, () => _trackFinishedTriggered);
                            StartLocalWaveOut(BuildLocalPlaybackChain(localProvider));
                        }
                    }
                    _outputGateOpen = true;
                    _isActuallyPlaying = true;
                    PlaybackPositionChanged?.Invoke(this, CurrentPosition);
                }
                else
                {
                    StopDecoderThread();
                    if (_waveOut != null)
                    {
                        try
                        {
                            _waveOut.PlaybackStopped -= OnPlaybackStopped;
                            _waveOut.Stop();
                            _waveOut.Dispose();
                        }
                        catch { }
                        _waveOut = null;
                    }

                    lock (_fileLock)
                    {
                        if (_audioFileReader != null)
                            _audioFileReader.CurrentTime = TimeSpan.Zero;
                    }
                    _lastReportedPosition = TimeSpan.Zero;

                    _localRingBuffer.Clear();
                    _broadcastRingBuffer.Clear();
                    _broadcastResampler = null;
                    _trackFinishedTriggered = false;
                    Interlocked.Exchange(ref _trackEndFinalized, 0);

                    StartDecoderThread();
                    await OpenOutputGateAfterPrefillAsync();

                    if (!_streamingMode && _audioFileReader != null && _sourceFormat != null)
                    {
                        var localProvider = new RingBufferSampleProvider(
                            _localRingBuffer, _sourceFormat, () => _trackFinishedTriggered);
                        StartLocalWaveOut(BuildLocalPlaybackChain(localProvider));
                    }

                    PlaybackPositionChanged?.Invoke(this, TimeSpan.Zero);
                }

                _wasPlayingBeforeStreaming = true;
                _positionTimer.Start();
                PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Playing);
                return;
            }

            // Load and play new track
            await LoadTrackAsync(mediaFile);
            
            StartDecoderThread();
            await OpenOutputGateAfterPrefillAsync();

            if (!_streamingMode && _audioFileReader != null && _sourceFormat != null)
            {
                var localProvider = new RingBufferSampleProvider(
                    _localRingBuffer, _sourceFormat, () => _trackFinishedTriggered);
                StartLocalWaveOut(BuildLocalPlaybackChain(localProvider));
            }

            _wasPlayingBeforeStreaming = true;
            _positionTimer.Start();
            PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Playing);
            PlaybackPositionChanged?.Invoke(this, TimeSpan.Zero);
        }

        /// <summary>
        /// Decoder reached EOF. Do NOT clear ring buffers yet — let WaveOut / stream
        /// drain remaining samples, then FinalizeTrackEnd stops output cleanly.
        /// Clearing while WaveOut is still reading causes stuck/repeating end audio.
        /// </summary>
        private void SignalTrackEndedFromDecoder(int gen)
        {
            if (gen != Volatile.Read(ref _gen) || _trackFinishedTriggered)
                return;

            _trackFinishedTriggered = true;
            _lastStopWasTrackEnd = true;
            // The position timer keeps running while the last ~2 s still play; FinalizeTrackEnd stops it.

            // Streaming has no WaveOut — if the broadcast buffer is already empty, finish now.
            if (_streamingMode && _broadcastRingBuffer.AvailableRead == 0)
            {
                FinalizeTrackEnd(notifyStopped: true, gen);
            }
        }

        /// <summary>
        /// Safe end-of-track teardown: stop WaveOut first, then clear buffers.
        /// </summary>
        private void FinalizeTrackEnd(bool notifyStopped, int gen)
        {
            // Ignore a late finish from a previous song / previous run of this song.
            if (gen != Volatile.Read(ref _gen))
                return;
            if (Interlocked.Exchange(ref _trackEndFinalized, 1) == 1)
                return;

            _lastStopWasTrackEnd = true;
            _trackFinishedTriggered = true;
            CloseOutputGate();
            _positionTimer.Stop();

            // Cancel decoder without Join (may be called from decoder or audio thread).
            try { _decoderCts?.Cancel(); } catch { }

            // Stop WaveOut BEFORE Clear() — concurrent Clear+Read on the SPSC ring
            // can make AvailableRead look full of stale samples (stuck end of song).
            var waveOut = _waveOut;
            _waveOut = null;
            if (waveOut != null)
            {
                try { waveOut.PlaybackStopped -= OnPlaybackStopped; } catch { }

                try
                {
                    // Already stopped when called from OnPlaybackStopped — only Stop if needed.
                    if (waveOut.PlaybackState != NAudio.Wave.PlaybackState.Stopped)
                        waveOut.Stop();
                }
                catch { }

                try { waveOut.Dispose(); } catch { }
            }

            _localRingBuffer.Clear();
            _broadcastRingBuffer.Clear();
            _broadcastResampler = null;

            _lastReportedPosition = TimeSpan.Zero;
            if (notifyStopped)
                NotifyPlaybackStoppedOnUiThread(gen);
        }

        private void NotifyPlaybackStoppedOnUiThread(int gen)
        {
            void Raise()
            {
                // A new song may have started while this was queued — don't report it as stopped.
                if (gen == Volatile.Read(ref _gen))
                    PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Stopped);
            }

            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
                Raise();
            else
                dispatcher.BeginInvoke(new Action(Raise));
        }

        private bool IsNearEndOfTrack()
        {
            if (_audioFileReader == null) return false;
            try
            {
                return _audioFileReader.CurrentTime >= _audioFileReader.TotalTime - TimeSpan.FromMilliseconds(800);
            }
            catch { return false; }
        }

        public async Task RestartCurrentTrackAsync()
        {
            if (_currentTrack == null || _audioFileReader == null || _sourceFormat == null)
                return;

            NewGeneration();
            _isPaused = false;
            CloseOutputGate();
            _lastStopWasTrackEnd = false;

            StopDecoderThread();

            if (_waveOut != null)
            {
                try
                {
                    _waveOut.PlaybackStopped -= OnPlaybackStopped;
                    _waveOut.Stop();
                    _waveOut.Dispose();
                }
                catch { }
                _waveOut = null;
            }

            lock (_fileLock)
            {
                _audioFileReader.CurrentTime = TimeSpan.Zero;
            }
            _lastReportedPosition = TimeSpan.Zero;

            _localRingBuffer.Clear();
            _broadcastRingBuffer.Clear();
            _broadcastResampler = null;
            _trackFinishedTriggered = false;
            Interlocked.Exchange(ref _trackEndFinalized, 0);

            StartDecoderThread();
            await OpenOutputGateAfterPrefillAsync();

            if (!_streamingMode)
            {
                var localProvider = new RingBufferSampleProvider(
                    _localRingBuffer, _sourceFormat, () => _trackFinishedTriggered);
                StartLocalWaveOut(BuildLocalPlaybackChain(localProvider));
            }

            _wasPlayingBeforeStreaming = true;
            _positionTimer.Start();
            PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Playing);
            PlaybackPositionChanged?.Invoke(this, TimeSpan.Zero);
        }

        private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception != null || _currentTrack == null)
                return;
            // A WaveOut from an earlier song finishing late must not stop the current one.
            if (sender != null && !ReferenceEquals(sender, _waveOut))
                return;

            // Natural end: decoder already flagged finish, or position is near EOF.
            if (_trackFinishedTriggered || IsNearEndOfTrack())
            {
                FinalizeTrackEnd(notifyStopped: true, Volatile.Read(ref _gen));
            }
            else
            {
                _lastStopWasTrackEnd = false;
            }
        }

        public Task PauseAsync()
        {
            if (_currentTrack == null || _audioFileReader == null)
                return Task.CompletedTask;

            _isPaused = true;
            CloseOutputGate();
            StopDecoderThread();
            
            if (_waveOut != null)
            {
                _waveOut.Pause();
                _positionTimer.Stop();
                _wasPlayingBeforeStreaming = false;
                _isActuallyPlaying = false;
                PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Paused);
            }
            else if (_streamingMode)
            {
                _isActuallyPlaying = false;
                _positionTimer.Stop();
                PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Paused);
            }
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            NewGeneration();
            _isPaused = false;
            StopDecoderThread();
            CloseOutputGate();
            _lastStopWasTrackEnd = false;
            
                if (_waveOut != null)
                {
                _waveOut.PlaybackStopped -= OnPlaybackStopped;
                    _waveOut.Stop();
                }
                _positionTimer.Stop();
            _wasPlayingBeforeStreaming = false;
            _isActuallyPlaying = false;
            
            PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Stopped);
            return Task.CompletedTask;
        }

        public async Task SeekAsync(TimeSpan position)
            {
            if (_audioFileReader == null || _currentTrack == null)
                return;

                    // Clamp to real decoder length (not a stale/short MediaFile.Duration)
                    var maxDuration = _audioFileReader.TotalTime > TimeSpan.Zero
                        ? _audioFileReader.TotalTime
                        : _currentTrack.Duration;
                    if (maxDuration > TimeSpan.Zero && _currentTrack.Duration != maxDuration)
                        _currentTrack.Duration = maxDuration;
                    if (position < TimeSpan.Zero) position = TimeSpan.Zero;
                    if (position > maxDuration) position = maxDuration;

            NewGeneration();
            // Remember playback state
            bool wasPlaying = _isActuallyPlaying;
            var playbackMode = _waveOut?.PlaybackState;

            // STEP 1: Stop decoder thread to prevent buffer refill during seek
            StopDecoderThread();

            // STEP 2: If playing locally, pause audio output
            if (_waveOut != null)
            {
                _waveOut.Pause();
            }

            // STEP 3: Seek to new position with block alignment
            lock (_fileLock)
            {
                if (_audioFileReader != null)
                {
                    // Calculate position in bytes and align to block boundary
                    long newPosition = (long)(position.TotalSeconds * _audioFileReader.WaveFormat.AverageBytesPerSecond);
                    newPosition -= (newPosition % _audioFileReader.WaveFormat.BlockAlign);
                    newPosition = Math.Max(0, Math.Min(newPosition, _audioFileReader.Length));
                    
                    _audioFileReader.Position = newPosition;
                    _trackFinishedTriggered = false;
                    Interlocked.Exchange(ref _trackEndFinalized, 0);
                }
            }

            // STEP 4: Clear all buffers completely
            _localRingBuffer.Clear();
            _broadcastRingBuffer.Clear();
                    _broadcastResampler = null;

            // STEP 5: Restart decoder thread to refill buffers
            if (wasPlaying || _streamingMode)
            {
                StartDecoderThread();

                // STEP 6: Wait for buffer to prefill before resuming playback
                if (_waveOut != null && playbackMode == NAudio.Wave.PlaybackState.Playing)
                {
                    await Task.Run(() =>
                    {
                        int timeout = 0;
                        int requiredBuffer = MIN_BUFFER_LEVEL / 4; // Need less buffer for resume (0.125s)
                        while (_localRingBuffer.AvailableRead < requiredBuffer && timeout < 300)
                        {
                            Thread.Sleep(10);
                            timeout += 10;
                        }
                    });

                    // STEP 7: Resume playback
                    _waveOut.Play();
                }
            }

            // Seeking back from the very end: the timer was stopped by the end-of-track handling.
            if (wasPlaying && !_isPaused)
                _positionTimer.Start();

            // Notify UI of position change
            _lastReportedPosition = position;
            PlaybackPositionChanged?.Invoke(this, position);
        }

        public void SetVolume(float volume)
        {
            _volume = Math.Clamp(volume, 0.0f, 1.0f);
            // Local level is applied in VolumeSampleProvider (per-deck), not WaveOut
        }

        /// <summary>
        /// Auto-duck multiplier applied with deck slider volume (local monitor and stream).
        /// </summary>
        public void SetDuckMultiplier(float multiplier)
        {
            _duckMultiplier = Math.Clamp(multiplier, 0.0f, 1.0f);
        }

        private ISampleProvider BuildLocalPlaybackChain(RingBufferSampleProvider localProvider)
        {
            ISampleProvider output = localProvider;
            if (_sourceFormat!.Channels == 1)
                output = new MonoToStereoSampleProvider(output);
            return new VolumeSampleProvider(output, () => _localMuted ? 0f : _volume * _duckMultiplier, _pulse, () => _volume);
        }

        private void StartLocalWaveOut(ISampleProvider outputProvider)
        {
            _waveOut = new WaveOutEvent
            {
                DesiredLatency = _configurationService.Settings.Latency,
                NumberOfBuffers = _configurationService.Settings.NumberOfBuffers,
                Volume = 1.0f // Per-deck volume is in VolumeSampleProvider (avoids shared Windows mixer)
            };
            _waveOut.PlaybackStopped += OnPlaybackStopped;
            _waveOut.Init(outputProvider);
            _waveOut.Play();
        }

        /// <summary>
        /// Streaming mode = the deck plays only into the broadcast (no local speakers), used in Caller show while live.
        /// Switching back keeps the song going from where it is; a paused deck stays paused.
        /// </summary>
        public void EnableStreamingMode(bool enable)
        {
            if (enable == _streamingMode)
                return; // called repeatedly by the studio; only act on real changes

            // "Playing" = output open and not paused / finished
            bool playingNow = !_isPaused && !_trackFinishedTriggered &&
                              (_isActuallyPlaying || _waveOut?.PlaybackState == NAudio.Wave.PlaybackState.Playing);
            _streamingMode = enable;

            if (enable)
            {
                if (_waveOut != null)
                {
                    try { _waveOut.PlaybackStopped -= OnPlaybackStopped; _waveOut.Stop(); } catch { }
                    try { _waveOut.Dispose(); } catch { }
                    _waveOut = null;
                }
                _localRingBuffer.Clear();
                _wasPlayingBeforeStreaming = playingNow;
                if (playingNow)
                {
                    _outputGateOpen = true;
                    _isActuallyPlaying = true;
                    _positionTimer.Start();
                }
            }
            else
            {
                if (playingNow && _audioFileReader != null && _sourceFormat != null && _waveOut == null)
                {
                    var localProvider = new RingBufferSampleProvider(
                        _localRingBuffer, _sourceFormat, () => _trackFinishedTriggered);
                    StartLocalWaveOut(BuildLocalPlaybackChain(localProvider));
                    _outputGateOpen = true;
                    _isActuallyPlaying = true;
                    _positionTimer.Start();
                    PlaybackStateChanged?.Invoke(this, DeckPlaybackState.Playing);
                }
                else if (!playingNow)
                {
                    _isActuallyPlaying = false;
                }
                _wasPlayingBeforeStreaming = false;
            }
        }

        public int GetAudioData(float[] buffer, int offset, int count, int targetSampleRate)
        {
            // NO LOCK - lock-free ring buffer!
            if (_audioFileReader == null || _sourceFormat == null) return 0;
            int gen = Volatile.Read(ref _gen);

            bool isActive = _outputGateOpen &&
                (_streamingMode ? _isActuallyPlaying : (_waveOut?.PlaybackState == NAudio.Wave.PlaybackState.Playing));

            // Streaming: the decoder flags EOF (_trackFinishedTriggered); drain what is buffered, then finish.
            // (Reading the file position from this audio thread raced with song changes and could
            // mark a freshly started song as "finished" — timer stopped and the deck froze.)
            if (_streamingMode)
            {
                if (_trackFinishedTriggered && _broadcastRingBuffer.AvailableRead == 0)
                {
                    FinalizeTrackEnd(notifyStopped: true, gen);
                    return 0;
                }

                // Allow drain after EOF even if gate was closed elsewhere.
                if (!isActive && !(_trackFinishedTriggered && _broadcastRingBuffer.AvailableRead > 0))
                    return 0;
            }
            else if (!isActive)
            {
                return 0;
            }

            // Create or update resampler
            if (_broadcastResampler == null || _lastTargetSampleRate != targetSampleRate)
            {
                _lastTargetSampleRate = targetSampleRate;
                var broadcastProvider = new RingBufferSampleProvider(
                    _broadcastRingBuffer, _sourceFormat, () => _trackFinishedTriggered);
                var resampler = new WdlResamplingSampleProvider(broadcastProvider, targetSampleRate);
                _broadcastResampler = resampler.WaveFormat.Channels == 1 ? resampler.ToStereo() : resampler;
            }

            int samplesRead = _broadcastResampler.Read(buffer, offset, count);

            // True EOF from provider — finish after drain.
            if (_streamingMode && _trackFinishedTriggered && samplesRead == 0)
            {
                FinalizeTrackEnd(notifyStopped: true, gen);
                return 0;
            }

            // Per-deck slider volume × auto-duck (ducking is relative to the deck slider level)
            if (samplesRead > 0)
            {
                // Ramped across the block: duck and fader moves glide instead of stepping (no zipper noise)
                if (_streamingMode) // no local speakers in this mode, so animations listen to the broadcast feed
                    _pulse.Feed(buffer, offset, samplesRead, 2, targetSampleRate, _volume);
                float gain = _volume * _duckMultiplier;
                _broadcastGainApplied = FCZBroadcaster.Helpers.AudioDsp.ApplyGainRamp(
                    buffer, offset, samplesRead, _broadcastGainApplied, gain);
            }

            return samplesRead;
        }

        // DECODER THREAD - Runs in background, fills ring buffers
        // This is the key to eliminating stuttering: file I/O happens here, NOT in audio callback
        private void DecoderThreadProc(CancellationTokenSource? cts, int gen)
        {
            if (cts == null) return;
            bool readSinceLoop = false;

                    try
                    {
                float[] decodeBuffer = new float[DECODER_CHUNK_SIZE];
                
                while (!cts.Token.IsCancellationRequested)
                        {
                    var targetBuffer = _streamingMode ? _broadcastRingBuffer : _localRingBuffer;
                    var otherBuffer = _streamingMode ? _localRingBuffer : _broadcastRingBuffer;
                    
                    if (targetBuffer.AvailableWrite >= DECODER_CHUNK_SIZE)
                    {
                        int read;
                        lock (_fileLock)
                        {
                            if (_audioFileReader == null || cts.Token.IsCancellationRequested)
                                break;

                            read = _audioFileReader.Read(decodeBuffer, 0, DECODER_CHUNK_SIZE);
                        }

                        if (read > 0)
                        {
                            readSinceLoop = true;
                            targetBuffer.Write(decodeBuffer, 0, read);

                            if (!_streamingMode)
                                otherBuffer.Write(decodeBuffer, 0, read);
                        }
                        else if (_loopEnabled && readSinceLoop && !cts.Token.IsCancellationRequested)
                        {
                            // Repeat: rewind and keep decoding — gapless, no stop / restart / new WaveOut.
                            lock (_fileLock)
                            {
                                if (_audioFileReader == null) break;
                                _audioFileReader.Position = 0;
                            }
                            readSinceLoop = false; // guard: an unreadable file must not spin forever
                            RaiseTrackLooped(gen);
                        }
                        else
                        {
                            // File EOF — drain buffered audio; do not Clear() here.
                            SignalTrackEndedFromDecoder(gen);
                            break;
                        }
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }
                }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Decoder thread error: {ex.Message}");
            }
        }

        private void RaiseTrackLooped(int gen)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            void Raise()
            {
                if (gen == Volatile.Read(ref _gen))
                    TrackLooped?.Invoke(this, EventArgs.Empty);
            }
            if (dispatcher == null) Raise();
            else dispatcher.BeginInvoke(new Action(Raise));
        }

        private void StartDecoderThread()
        {
            StopDecoderThread();
            
            var cts = new CancellationTokenSource();
            int gen = Volatile.Read(ref _gen); // this decoder belongs to the current song / run
            _decoderCts = cts;
            _decoderThread = new Thread(() => DecoderThreadProc(cts, gen))
            {
                Name = "DeckPlayer Decoder",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal  // Higher priority for smooth decoding
            };
            _decoderThread.Start();
        }

        private void StopDecoderThread()
        {
            try
            {
                _decoderCts?.Cancel();
                _decoderThread?.Join(1000);
                _decoderCts?.Dispose();
                _decoderCts = null;
                _decoderThread = null;
            }
            catch { }
        }

        // Per-deck software volume for local speakers (independent of WaveOut / other decks)
        private class VolumeSampleProvider : ISampleProvider
        {
            private readonly ISampleProvider _source;
            private readonly Func<float> _getVolume;
            private readonly FCZBroadcaster.Helpers.AudioPulse.Tap _pulse;
            private readonly Func<float> _getPulseGain;
            private float _applied = 1f;

            public WaveFormat WaveFormat => _source.WaveFormat;

            public VolumeSampleProvider(ISampleProvider source, Func<float> getVolume,
                FCZBroadcaster.Helpers.AudioPulse.Tap pulse, Func<float> getPulseGain)
            {
                _source = source;
                _getVolume = getVolume;
                _pulse = pulse;
                _getPulseGain = getPulseGain;
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int read = _source.Read(buffer, offset, count);
                if (read <= 0)
                    return read;

                // Studio animations follow the deck fader, even when the deck is muted in the headphones
                _pulse.Feed(buffer, offset, read, WaveFormat.Channels, WaveFormat.SampleRate, _getPulseGain());

                float vol = _getVolume();
                _applied = FCZBroadcaster.Helpers.AudioDsp.ApplyGainRamp(buffer, offset, read, _applied, vol);
                return read;
            }
        }

        // Ring buffer sample provider (NO callback - lock-free reads!)
        private class RingBufferSampleProvider : ISampleProvider
        {
            private readonly LockFreeRingBuffer _ringBuffer;
            private readonly Func<bool> _isTrackFinished;
            public WaveFormat WaveFormat { get; }

            public RingBufferSampleProvider(LockFreeRingBuffer ringBuffer, WaveFormat sourceFormat, Func<bool> isTrackFinished)
            {
                _ringBuffer = ringBuffer;
                _isTrackFinished = isTrackFinished;
                // CRITICAL: ISampleProvider MUST use IEEE Float format
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sourceFormat.SampleRate, sourceFormat.Channels);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                // Lock-free read - audio callback never blocks!
                int samplesRead = _ringBuffer.Read(buffer, offset, count);

                if (samplesRead < count)
                {
                    // Track finished: return real sample count (0 = WaveOut EOF).
                    // Do NOT pad forever — that left WaveOut "playing" silence and
                    // raced with Clear(), which could replay stale end-of-song audio.
                    if (_isTrackFinished())
                        return samplesRead;

                    // Underrun during normal play — pad zeros, keep WaveOut alive.
                    Array.Clear(buffer, offset + samplesRead, count - samplesRead);
                    return count;
                }

                return samplesRead;
            }
        }

        // Mono to stereo converter (duplicates mono channel to both left and right)
        private class MonoToStereoSampleProvider : ISampleProvider
        {
            private readonly ISampleProvider _source;
            private readonly WaveFormat _waveFormat;
            private float[]? _sourceBuffer;

            public WaveFormat WaveFormat => _waveFormat;

            public MonoToStereoSampleProvider(ISampleProvider source)
            {
                if (source.WaveFormat.Channels != 1)
                {
                    throw new ArgumentException("Source must be mono");
                }
                _source = source;
                _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int sourceSamplesRequired = count / 2;
                if (_sourceBuffer == null || _sourceBuffer.Length < sourceSamplesRequired)
                {
                    _sourceBuffer = new float[sourceSamplesRequired];
                }

                int sourceSamplesRead = _source.Read(_sourceBuffer, 0, sourceSamplesRequired);

                int outIndex = offset;
                for (int n = 0; n < sourceSamplesRead; n++)
                {
                    buffer[outIndex++] = _sourceBuffer[n];
                    buffer[outIndex++] = _sourceBuffer[n];
                }

                // Propagate EOF/partial reads so WaveOut can stop at end of track.
                return sourceSamplesRead * 2;
            }
        }

        public void Dispose()
        {
            try
            {
                StopDecoderThread();
                
                _positionTimer?.Stop();
                _positionTimer?.Dispose();

                lock (_fileLock)
                {
                _audioFileReader?.Dispose();
                _audioFileReader = null;
                }

                if (_waveOut != null)
                {
                    try { _waveOut.Stop(); } catch { }
                    try { _waveOut.Dispose(); } catch { }
                    _waveOut = null;
                }

                _localRingBuffer.Clear();
                _broadcastRingBuffer.Clear();
                _broadcastResampler = null;
                _currentTrack = null;
            }
            catch { }
        }
    }
}
