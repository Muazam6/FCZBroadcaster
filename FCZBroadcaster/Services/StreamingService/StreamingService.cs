using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Diagnostics;

namespace FCZBroadcaster.Services.StreamingService
{
    /// <summary>
    /// Icecast / Shoutcast source client.
    /// - Each server has its own bounded send queue and send task (a slow server never stalls the others).
    /// - Reconnect is cancellable: pressing Stop really stops it.
    /// - "Now playing" metadata is pushed to the server's admin API and re-sent after reconnects.
    /// </summary>
    public class StreamingService : IStreamingService, IDisposable
    {
        private readonly ConcurrentDictionary<Guid, StreamConnection> _activeConnections = new();
        private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _reconnectTokens = new();
        private readonly ConcurrentDictionary<Guid, string> _lastMetadata = new();
        private readonly ConcurrentDictionary<Guid, StreamServer> _knownServers = new();
        private readonly HttpClient _httpClient;
        private volatile bool _disposing;

        private readonly ConcurrentDictionary<Guid, int> _reconnectCounts = new();
        private int _bitrate = 128;
        private int _sampleRate = 44100;
        private int _channels = 2;
        private StationIdentity _station = new();
        private bool _reconnectEnabled = true;
        private int _maxReconnectAttempts = 5;   // 0 = unlimited
        private int _baseReconnectDelaySeconds = 3;

        public void ConfigureStation(StationIdentity identity) => _station = identity ?? new StationIdentity();

        public void ConfigureReconnect(bool enabled, int maxAttempts, int baseDelaySeconds)
        {
            _reconnectEnabled = enabled;
            _maxReconnectAttempts = Math.Clamp(maxAttempts, 0, 1000);
            _baseReconnectDelaySeconds = Math.Clamp(baseDelaySeconds, 1, 120);
        }

        public StreamConnectionStats GetStats(Guid serverId)
        {
            _reconnectCounts.TryGetValue(serverId, out int rc);
            if (_activeConnections.TryGetValue(serverId, out var c))
                return new StreamConnectionStats(true, c.Connection.BytesSent, c.Connection.DroppedChunks, rc, c.Connection.QueueDepth);
            return new StreamConnectionStats(false, 0, 0, rc, 0);
        }

        public event EventHandler<StreamServer>? StreamStatusChanged;
        public event EventHandler<(Guid ServerId, int Listeners)>? ListenersCountChanged;

        public StreamingService()
        {
            var handler = new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(8),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            };
            _httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        }

        public void ConfigureAudioFormat(int bitrateKbps, int sampleRate, int channels = 2)
        {
            if (bitrateKbps > 0) _bitrate = bitrateKbps;
            if (sampleRate > 0) _sampleRate = sampleRate;
            if (channels is 1 or 2) _channels = channels;
        }

        // ------------------------------------------------------------------ connect / disconnect

        public async Task<bool> ConnectAsync(StreamServer server, bool notifyFailure = true)
        {
            // A manual connect supersedes any reconnect loop that is running for this server
            CancelReconnect(server.Id);
            _reconnectCounts[server.Id] = 0;
            AppLog.RegisterSecret(server.Password);
            AppLog.Info("Connection", $"Connecting to {server.Name} ({server.Protocol}, {server.EndpointDisplay})...");
            return await ConnectCoreAsync(server, notifyFailure, CancellationToken.None).ConfigureAwait(false);
        }

        private async Task<bool> ConnectCoreAsync(StreamServer server, bool notifyFailure, CancellationToken token)
        {
            _knownServers[server.Id] = server;
            try
            {
                if (_activeConnections.TryRemove(server.Id, out var existing))
                    await SafeDisconnectAsync(existing.Connection).ConfigureAwait(false);

                server.Status = StreamStatus.Connecting;
                RaiseStatus(server);

                SourceConnectionBase connection = server.Protocol switch
                {
                    StreamProtocol.Icecast => new IcecastConnection(server, _bitrate, _sampleRate, _channels, _station),
                    StreamProtocol.Shoutcast => new ShoutcastConnection(server, _bitrate, _station),
                    _ => throw new NotSupportedException($"Protocol {server.Protocol} is not supported yet")
                };

                connection.Faulted += ex => OnConnectionFaulted(server, connection, ex);
                bool connected = await connection.ConnectAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested || _disposing)
                {
                    await SafeDisconnectAsync(connection).ConfigureAwait(false);
                    return false;
                }

                if (connected)
                {
                    _activeConnections[server.Id] = new StreamConnection
                    {
                        Server = server,
                        Connection = connection,
                        ConnectedAt = DateTime.Now
                    };

                    server.Status = StreamStatus.Connected;
                    server.ConnectedAt = DateTime.Now;
                    if (string.IsNullOrWhiteSpace(server.StatusMessage) || server.StatusMessage.StartsWith("Reconnect", StringComparison.OrdinalIgnoreCase))
                        server.StatusMessage = "Connected successfully";
                    AppLog.Success("Connection", $"{server.Name}: {server.StatusMessage}");
                    RaiseStatus(server);

                    // Restore the current title after a (re)connect
                    if (_lastMetadata.TryGetValue(server.Id, out var title) && !string.IsNullOrWhiteSpace(title))
                        _ = UpdateMetadataAsync(server.Id, title);

                    return true;
                }

                if (string.IsNullOrWhiteSpace(server.StatusMessage))
                    server.StatusMessage = "Failed to connect - check server settings";
                AppLog.Warn("Connection", $"{server.Name}: {server.StatusMessage}");
                if (notifyFailure)
                {
                    server.Status = StreamStatus.Error;
                    RaiseStatus(server);
                }
                return false;
            }
            catch (Exception ex)
            {
                server.StatusMessage = $"Error: {ex.Message}";
                AppLog.Error("Connection", $"{server.Name}: {server.StatusMessage}");
                if (notifyFailure)
                {
                    server.Status = StreamStatus.Error;
                    RaiseStatus(server);
                }
                return false;
            }
        }

        public async Task DisconnectAsync(Guid serverId)
        {
            bool wasReconnecting = CancelReconnect(serverId);

            if (_activeConnections.TryRemove(serverId, out var connection))
            {
                await SafeDisconnectAsync(connection.Connection).ConfigureAwait(false);
                connection.Server.Status = StreamStatus.Disconnected;
                connection.Server.ConnectedAt = null;
                connection.Server.StatusMessage = "Disconnected";
                AppLog.Info("Connection", $"{connection.Server.Name}: disconnected");
                RaiseStatus(connection.Server);
            }
            else if (wasReconnecting && _knownServers.TryGetValue(serverId, out var server))
            {
                // Stop pressed while a reconnect loop was waiting: reflect that in the UI too
                server.Status = StreamStatus.Disconnected;
                server.ConnectedAt = null;
                server.StatusMessage = "Disconnected";
                RaiseStatus(server);
            }
        }

        private void OnConnectionFaulted(StreamServer server, SourceConnectionBase connection, Exception ex)
        {
            AppLog.Warn("Connection", $"{server.Name}: connection lost — {ex.Message}");

            // Only act if this is still the live connection for that server
            if (!_activeConnections.TryGetValue(server.Id, out var current) || !ReferenceEquals(current.Connection, connection))
                return;
            if (!_activeConnections.TryRemove(server.Id, out _))
                return;

            _ = SafeDisconnectAsync(connection);

            if (server.AutoReconnect && _reconnectEnabled && !_disposing)
            {
                server.Status = StreamStatus.Reconnecting;
                server.StatusMessage = "Connection lost — reconnecting...";
                RaiseStatus(server);

                var cts = new CancellationTokenSource();
                _reconnectTokens.AddOrUpdate(server.Id, cts, (_, prev) => { prev.Cancel(); return cts; });
                _ = Task.Run(() => ReconnectAsync(server, cts.Token));
            }
            else
            {
                server.Status = StreamStatus.Error;
                server.StatusMessage = "Connection lost";
                server.ConnectedAt = null;
                RaiseStatus(server);
            }
        }

        private async Task ReconnectAsync(StreamServer server, CancellationToken token)
        {
            int maxAttempts = _maxReconnectAttempts;          // 0 = unlimited
            int baseDelayMs = _baseReconnectDelaySeconds * 1000;
            const int maxDelayMs = 60000;

            try
            {
                for (int i = 0; maxAttempts == 0 || i < maxAttempts; i++)
                {
                    if (token.IsCancellationRequested || _disposing)
                        return;

                    // base, base, 2x, 4x ... capped at 60 s
                    int delay = Math.Min(baseDelayMs * (1 << Math.Clamp(i - 1, 0, 5)), maxDelayMs);
                    int count = _reconnectCounts.AddOrUpdate(server.Id, 1, (_, v) => v + 1);
                    server.ReconnectCount = count;
                    server.Status = StreamStatus.Reconnecting;
                    server.StatusMessage = maxAttempts == 0
                        ? $"Reconnecting (attempt {i + 1}) in {delay / 1000} s..."
                        : $"Reconnecting ({i + 1}/{maxAttempts}) in {delay / 1000} s...";
                    AppLog.Info("Reconnect", $"{server.Name}: {server.StatusMessage}");
                    RaiseStatus(server);

                    await Task.Delay(delay, token).ConfigureAwait(false);

                    // notifyFailure: false — don't flip UI to Offline between retry attempts
                    if (await ConnectCoreAsync(server, notifyFailure: false, token).ConfigureAwait(false))
                    {
                        AppLog.Success("Reconnect", $"{server.Name}: back on air after {i + 1} attempt(s)");
                        return;
                    }
                }

                if (token.IsCancellationRequested || _disposing)
                    return;

                server.Status = StreamStatus.Error;
                server.StatusMessage = "Reconnection failed — went offline";
                server.ConnectedAt = null;
                AppLog.Error("Reconnect", $"{server.Name}: gave up after {maxAttempts} attempts");
                RaiseStatus(server);
            }
            catch (OperationCanceledException)
            {
                // Stop pressed / manual reconnect — exit quietly
            }
            finally
            {
                if (_reconnectTokens.TryGetValue(server.Id, out var cts) && cts.Token == token)
                {
                    _reconnectTokens.TryRemove(server.Id, out _);
                    cts.Dispose();
                }
            }
        }

        private bool CancelReconnect(Guid serverId)
        {
            if (_reconnectTokens.TryRemove(serverId, out var cts))
            {
                try { cts.Cancel(); } catch { }
                return true;
            }
            return false;
        }

        private static async Task SafeDisconnectAsync(SourceConnectionBase connection)
        {
            try { await connection.DisconnectAsync().ConfigureAwait(false); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Disconnect error: {ex.Message}"); }
        }

        private void RaiseStatus(StreamServer server)
        {
            try { StreamStatusChanged?.Invoke(this, server); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"StreamStatusChanged handler error: {ex.Message}"); }
        }

        // ------------------------------------------------------------------ audio

        public Task SendAudioDataAsync(Guid serverId, byte[] audioData)
        {
            if (audioData != null && audioData.Length > 0 &&
                _activeConnections.TryGetValue(serverId, out var connection))
            {
                connection.Connection.Enqueue(audioData);
            }
            return Task.CompletedTask;
        }

        public void BroadcastAudio(byte[] audioData)
        {
            if (audioData == null || audioData.Length == 0) return;
            foreach (var c in _activeConnections.Values)
                c.Connection.Enqueue(audioData);
        }

        // ------------------------------------------------------------------ metadata

        public async Task UpdateMetadataAllAsync(string metadata)
        {
            var tasks = new List<Task>();
            foreach (var c in _activeConnections.Values.ToList())
                tasks.Add(UpdateMetadataAsync(c.Server.Id, metadata));
            if (tasks.Count > 0)
                await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        public async Task UpdateMetadataAsync(Guid serverId, string metadata)
        {
            metadata = (metadata ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (metadata.Length > 255) metadata = metadata.Substring(0, 255);
            _lastMetadata[serverId] = metadata;

            if (string.IsNullOrWhiteSpace(metadata))
                return;
            if (!_activeConnections.TryGetValue(serverId, out var connection))
                return;

            var server = connection.Server;
            try
            {
                bool ok = server.Protocol switch
                {
                    StreamProtocol.Icecast => await SendIcecastMetadataAsync(server, metadata).ConfigureAwait(false),
                    StreamProtocol.Shoutcast => await SendShoutcastMetadataAsync(server, metadata).ConfigureAwait(false),
                    _ => false
                };
                if (ok) AppLog.Info("Metadata", $"{server.Name}: now playing \"{metadata}\"");
                else AppLog.Warn("Metadata", $"{server.Name} rejected the title update (check admin/source password)");
            }
            catch (Exception ex)
            {
                // Metadata is best-effort: never disturb the audio stream because of it
                AppLog.Warn("Metadata", $"Title update failed for {server.Name}: {ex.Message}");
            }
        }

        private async Task<bool> SendIcecastMetadataAsync(StreamServer server, string song)
        {
            string host = StreamHelpers.NormalizeHost(server.ServerUrl);
            string mount = string.IsNullOrWhiteSpace(server.MountPoint) ? "/" : server.MountPoint.Trim();
            if (!mount.StartsWith("/")) mount = "/" + mount;

            string url = $"http://{host}:{server.Port}/admin/metadata?mount={Uri.EscapeDataString(mount)}" +
                         $"&mode=updinfo&charset=UTF-8&song={Uri.EscapeDataString(song)}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            string user = string.IsNullOrWhiteSpace(server.Username) || server.Username == "Username" ? "source" : server.Username;
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{server.Password}")));
            request.Headers.UserAgent.ParseAdd($"FCZBroadcaster/{AppConstants.Version}");

            using var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }

        private async Task<bool> SendShoutcastMetadataAsync(StreamServer server, string song)
        {
            string host = StreamHelpers.NormalizeHost(server.ServerUrl);
            string password = server.Password ?? string.Empty;
            int hashIdx = password.IndexOf(":#", StringComparison.Ordinal);
            if (hashIdx >= 0) password = password.Substring(0, hashIdx);
            int? sid = StreamHelpers.ParseShoutcastStreamId(server.MountPoint);

            // admin.cgi lives on the listener (base) port. Try the configured port first, then port-1
            // in case the user entered the source port (base+1).
            foreach (var port in new[] { server.Port, server.Port - 1 }.Where(p => p > 0).Distinct())
            {
                string url = $"http://{host}:{port}/admin.cgi?pass={Uri.EscapeDataString(password)}&mode=updinfo" +
                             (sid.HasValue ? $"&sid={sid.Value}" : string.Empty) +
                             $"&song={Uri.EscapeDataString(song)}";
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    // SHOUTcast v1 refuses admin.cgi requests without a browser-style User-Agent
                    request.Headers.TryAddWithoutValidation("User-Agent", $"Mozilla/5.0 (compatible; FCZBroadcaster/{AppConstants.Version})");
                    using var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                        return true;
                }
                catch (HttpRequestException)
                {
                    // try next port
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ queries

        public IEnumerable<StreamServer> GetActiveStreams() =>
            _activeConnections.Values.Select(c => c.Server).ToList();

        public StreamStatus GetStreamStatus(Guid serverId) =>
            _activeConnections.TryGetValue(serverId, out var connection)
                ? connection.Server.Status
                : StreamStatus.Disconnected;

        public async Task<(bool Success, string Message)> TestConnectionAsync(StreamServer server)
        {
            if (server == null) return (false, "No server selected");
            if (_activeConnections.ContainsKey(server.Id))
                return (true, "This server is live right now — the connection is working.");

            // Work on a copy so the test never changes the saved server's status
            var probe = new StreamServer
            {
                Id = Guid.NewGuid(),
                Name = server.Name,
                ServerUrl = server.ServerUrl,
                Port = server.Port,
                MountPoint = server.MountPoint,
                Username = server.Username,
                Password = server.Password,
                Protocol = server.Protocol,
                AutoReconnect = false
            };
            AppLog.RegisterSecret(server.Password);

            SourceConnectionBase connection = probe.Protocol switch
            {
                StreamProtocol.Icecast => new IcecastConnection(probe, _bitrate, _sampleRate, _channels, _station),
                StreamProtocol.Shoutcast => new ShoutcastConnection(probe, _bitrate, _station),
                _ => throw new NotSupportedException($"{probe.Protocol} is not supported")
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                bool ok = await connection.ConnectAsync(CancellationToken.None).ConfigureAwait(false);
                sw.Stop();
                string msg = ok
                    ? $"Login accepted by {server.Name} in {sw.ElapsedMilliseconds} ms — ready to go live."
                    : (probe.StatusMessage ?? "The server refused the connection.");
                AppLog.Write(ok ? AppLogLevel.Success : AppLogLevel.Warning, "Connection", $"Test {server.Name}: {msg}");
                return (ok, msg);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Connection", $"Test {server.Name}: {ex.Message}");
                return (false, ex.Message);
            }
            finally
            {
                await SafeDisconnectAsync(connection).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            _disposing = true;
            foreach (var id in _reconnectTokens.Keys.ToList())
                CancelReconnect(id);

            foreach (var connection in _activeConnections.Values)
            {
                try
                {
                    if (!connection.Connection.DisconnectAsync().Wait(TimeSpan.FromSeconds(2)))
                        System.Diagnostics.Debug.WriteLine($"Disconnect timeout for {connection.Server.Name}");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error disconnecting {connection.Server.Name}: {ex.Message}");
                }
            }
            _activeConnections.Clear();
            _httpClient.Dispose();
        }

        private class StreamConnection
        {
            public StreamServer Server { get; set; } = null!;
            public SourceConnectionBase Connection { get; set; } = null!;
            public DateTime ConnectedAt { get; set; }
        }
    }

    /// <summary>
    /// Shared TCP plumbing for source connections: connect with timeout, keepalive,
    /// and an independent bounded send queue drained by its own task.
    /// </summary>
    internal abstract class SourceConnectionBase
    {
        // ~5 seconds of 128 kbps MP3 in LAME-sized chunks. When the network can't keep up the
        // oldest audio is dropped so listeners stay live instead of drifting further behind.
        private const int QueueCapacity = 192;
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan WriteStallTimeout = TimeSpan.FromSeconds(15);

        protected readonly StreamServer Server;
        protected TcpClient? Client;
        protected NetworkStream? Stream;

        private Channel<byte[]>? _queue;
        private long _bytesSent;
        private long _droppedChunks;
        public long BytesSent => Interlocked.Read(ref _bytesSent);
        public long DroppedChunks => Interlocked.Read(ref _droppedChunks);
        public int QueueDepth => _queue?.Reader.CanCount == true ? _queue.Reader.Count : 0;
        private CancellationTokenSource? _sendCts;
        private Task? _sendTask;
        private int _faulted;

        public event Action<Exception>? Faulted;

        protected SourceConnectionBase(StreamServer server) => Server = server;

        public abstract Task<bool> ConnectAsync(CancellationToken token);

        protected async Task OpenSocketAsync(string host, int port, CancellationToken token)
        {
            await CloseSocketAsync().ConfigureAwait(false);

            var client = new TcpClient
            {
                NoDelay = true,
                SendBufferSize = 256 * 1024,
                ReceiveBufferSize = 64 * 1024,
            };
            Client = client;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(ConnectTimeout);
            try
            {
                await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException($"Timed out connecting to {host}:{port}");
            }

            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            try
            {
                // keepalive after 30 s idle, probe every 2 s (Windows-specific tuning)
                byte[] keepAliveValues = new byte[12];
                BitConverter.GetBytes((uint)1).CopyTo(keepAliveValues, 0);
                BitConverter.GetBytes((uint)30000).CopyTo(keepAliveValues, 4);
                BitConverter.GetBytes((uint)2000).CopyTo(keepAliveValues, 8);
                client.Client.IOControl(IOControlCode.KeepAliveValues, keepAliveValues, null);
            }
            catch { /* not fatal on non-Windows / restricted stacks */ }

            Stream = client.GetStream();
        }

        protected async Task WriteHandshakeAsync(string text, CancellationToken token)
        {
            if (Stream == null) throw new InvalidOperationException("Not connected");
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await Stream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
            await Stream.FlushAsync(timeout.Token).ConfigureAwait(false);
        }

        /// <summary>Starts the dedicated send loop once the handshake succeeded.</summary>
        protected void StartSending()
        {
            _queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
            _sendCts = new CancellationTokenSource();
            var token = _sendCts.Token;
            var queue = _queue;
            var stream = Stream!;
            _sendTask = Task.Run(() => SendLoopAsync(queue, stream, token));
        }

        public void Enqueue(byte[] data)
        {
            var q = _queue;
            if (q == null || Volatile.Read(ref _faulted) != 0) return;
            // Queue full = the network can't keep up; the oldest chunk is dropped to stay live
            if (q.Reader.CanCount && q.Reader.Count >= QueueCapacity)
                Interlocked.Increment(ref _droppedChunks);
            q.Writer.TryWrite(data);
        }

        private async Task SendLoopAsync(Channel<byte[]> queue, NetworkStream stream, CancellationToken token)
        {
            try
            {
                while (await queue.Reader.WaitToReadAsync(token).ConfigureAwait(false))
                {
                    while (queue.Reader.TryRead(out var chunk))
                    {
                        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
                        stall.CancelAfter(WriteStallTimeout);
                        try
                        {
                            await stream.WriteAsync(chunk, stall.Token).ConfigureAwait(false);
                            Interlocked.Add(ref _bytesSent, chunk.Length);
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            throw new TimeoutException("Server stopped accepting audio (network stalled)");
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // normal shutdown
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref _faulted, 1) == 0)
                {
                    try { Faulted?.Invoke(ex); } catch { }
                }
            }
        }

        public async Task DisconnectAsync()
        {
            Interlocked.Exchange(ref _faulted, 1); // suppress fault events during intentional close
            try { _sendCts?.Cancel(); } catch { }
            _queue?.Writer.TryComplete();

            var task = _sendTask;
            if (task != null)
            {
                try { await Task.WhenAny(task, Task.Delay(2000)).ConfigureAwait(false); } catch { }
            }

            await CloseSocketAsync().ConfigureAwait(false);
            try { _sendCts?.Dispose(); } catch { }
            _sendCts = null;
            _sendTask = null;
            _queue = null;
        }

        protected Task CloseSocketAsync()
        {
            try { Stream?.Dispose(); } catch { }
            try { Client?.Dispose(); } catch { }
            Stream = null;
            Client = null;
            return Task.CompletedTask;
        }

        protected static string Sanitize(string? value) =>
            (value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
    }

    internal sealed class IcecastConnection : SourceConnectionBase
    {
        private readonly int _bitrate;
        private readonly int _sampleRate;
        private readonly int _channels;
        private readonly StationIdentity _station;

        public IcecastConnection(StreamServer server, int bitrate, int sampleRate, int channels, StationIdentity station) : base(server)
        {
            _bitrate = bitrate;
            _sampleRate = sampleRate;
            _channels = channels;
            _station = station ?? new StationIdentity();
        }

        public override async Task<bool> ConnectAsync(CancellationToken token)
        {
            try
            {
                string host = StreamHelpers.NormalizeHost(Server.ServerUrl);
                await OpenSocketAsync(host, Server.Port, token).ConfigureAwait(false);

                string user = string.IsNullOrWhiteSpace(Server.Username) || Server.Username == "Username" ? "source" : Server.Username;
                string auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{Server.Password}"));
                string mount = string.IsNullOrWhiteSpace(Server.MountPoint) ? "/stream" : Server.MountPoint.Trim();
                if (!mount.StartsWith("/")) mount = "/" + mount;

                string request =
                    $"SOURCE {mount} HTTP/1.0\r\n" +
                    $"Host: {host}:{Server.Port}\r\n" +
                    $"Authorization: Basic {auth}\r\n" +
                    $"User-Agent: FCZBroadcaster/{AppConstants.Version}\r\n" +
                    "Content-Type: audio/mpeg\r\n" +
                    $"ice-name: {Sanitize(string.IsNullOrWhiteSpace(_station.StationName) ? Server.Name : _station.StationName)}\r\n" +
                    $"ice-genre: {Sanitize(_station.Genre)}\r\n" +
                    (string.IsNullOrWhiteSpace(_station.Description) ? string.Empty : $"ice-description: {Sanitize(_station.Description)}\r\n") +
                    (string.IsNullOrWhiteSpace(_station.WebsiteUrl) ? string.Empty : $"ice-url: {Sanitize(_station.WebsiteUrl)}\r\n") +
                    $"ice-public: {(_station.IsPublic ? 1 : 0)}\r\n" +
                    $"ice-bitrate: {_bitrate}\r\n" +
                    $"ice-audio-info: ice-samplerate={_sampleRate};ice-bitrate={_bitrate};ice-channels={_channels}\r\n" +
                    "\r\n";

                await WriteHandshakeAsync(request, token).ConfigureAwait(false);

                string response = await ReadHttpHeadAsync(token).ConfigureAwait(false);
                int status = ParseStatusCode(response);

                if (status == 200)
                {
                    Server.StatusMessage = "Connected successfully";
                    StartSending();
                    return true;
                }

                Server.StatusMessage = status switch
                {
                    401 => "Icecast rejected the login — check source username/password",
                    403 => "Icecast refused the mount (already in use, or too many sources)",
                    404 => "Icecast mount point not found",
                    0 => string.IsNullOrWhiteSpace(response) ? "No response from Icecast server" : $"Unexpected reply: {FirstLine(response)}",
                    _ => $"Icecast error {status}: {FirstLine(response)}"
                };
                await DisconnectAsync().ConfigureAwait(false);
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                Server.StatusMessage = $"Icecast: {ex.Message}";
                await DisconnectAsync().ConfigureAwait(false);
                return false;
            }
        }

        private async Task<string> ReadHttpHeadAsync(CancellationToken token)
        {
            var buffer = new byte[4096];
            int total = 0;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                while (total < buffer.Length && Stream != null)
                {
                    int read = await Stream.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    string text = Encoding.UTF8.GetString(buffer, 0, total);
                    if (text.Contains("\r\n\r\n", StringComparison.Ordinal) || text.Contains("\n\n", StringComparison.Ordinal))
                        return text;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // timeout — return what we have
            }
            return Encoding.UTF8.GetString(buffer, 0, total);
        }

        internal static int ParseStatusCode(string response)
        {
            // "HTTP/1.0 200 OK" (Icecast) — parse the status line, don't just search for "200"
            string line = FirstLine(response);
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(parts[1], out int code))
                return code;
            return 0;
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int idx = text.IndexOfAny(new[] { '\r', '\n' });
            return (idx >= 0 ? text.Substring(0, idx) : text).Trim();
        }
    }

    internal sealed class ShoutcastConnection : SourceConnectionBase
    {
        private readonly int _bitrate;
        private readonly StationIdentity _station;

        public ShoutcastConnection(StreamServer server, int bitrate, StationIdentity station) : base(server)
        {
            _bitrate = bitrate;
            _station = station ?? new StationIdentity();
        }

        public override async Task<bool> ConnectAsync(CancellationToken token)
        {
            string? lastError = null;
            string host = StreamHelpers.NormalizeHost(Server.ServerUrl);

            foreach (var port in StreamHelpers.GetShoutcastSourcePorts(Server.Port))
            {
                token.ThrowIfCancellationRequested();
                if (await TryConnectOnPortAsync(host, port, token).ConfigureAwait(false))
                    return true;
                lastError = Server.StatusMessage;
            }

            Server.StatusMessage = lastError ??
                "Shoutcast connection failed. Try source port = listener port + 1 (e.g. 8001).";
            return false;
        }

        private async Task<bool> TryConnectOnPortAsync(string host, int port, CancellationToken token)
        {
            try
            {
                await OpenSocketAsync(host, port, token).ConfigureAwait(false);

                var sourcePassword = StreamHelpers.BuildShoutcastSourcePassword(Server.Password, Server.MountPoint);
                await WriteHandshakeAsync(sourcePassword + "\r\n", token).ConfigureAwait(false);

                string response = await StreamHelpers.ReadShoutcastAuthResponseAsync(Stream!, TimeSpan.FromSeconds(10)).ConfigureAwait(false);

                if (StreamHelpers.IsShoutcastAuthFailure(response))
                {
                    Server.StatusMessage = "Invalid Shoutcast password";
                    await CloseSocketAsync().ConfigureAwait(false);
                    return false;
                }

                if (!StreamHelpers.IsShoutcastAuthSuccess(response))
                {
                    Server.StatusMessage = string.IsNullOrWhiteSpace(response)
                        ? $"No response on port {port} (try port {port + 1} for source)"
                        : $"Rejected on port {port}: {response.Trim()}";
                    await CloseSocketAsync().ConfigureAwait(false);
                    return false;
                }

                // Advertise the bitrate the encoder really produces
                string headers = StreamHelpers.BuildShoutcastIcyHeaders(Server, _bitrate, _station);
                await WriteHandshakeAsync(headers, token).ConfigureAwait(false);

                Server.StatusMessage = port == Server.Port
                    ? "Connected successfully"
                    : $"Connected on source port {port} (configured {Server.Port})";
                StartSending();
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                Server.StatusMessage = $"Port {port}: {ex.Message}";
                await CloseSocketAsync().ConfigureAwait(false);
                return false;
            }
        }
    }
}
