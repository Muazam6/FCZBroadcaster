using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.RecordingService;

namespace FCZBroadcaster.ViewModels
{
    public partial class RecorderViewModel : ObservableObject
    {
        private readonly IRecordingService _recordingService;

        [ObservableProperty]
        private bool _isRecording;

        [ObservableProperty]
        private TimeSpan _recordingDuration;

        [ObservableProperty]
        private string _recordingFilePath = "C:\\Recordings";

        [ObservableProperty]
        private AudioFormat _selectedFormat = AudioFormat.MP3;

        [ObservableProperty]
        private int _selectedBitrate = 192;

        public RecorderViewModel(IRecordingService recordingService)
        {
            _recordingService = recordingService;
            _recordingService.RecordingStatusChanged += OnRecordingStatusChanged;
            _recordingService.RecordingDurationChanged += OnRecordingDurationChanged;
        }

        [RelayCommand]
        private async Task StartRecording()
        {
            var session = new RecordingSession
            {
                FilePath = $"{RecordingFilePath}\\recording_{DateTime.Now:yyyyMMdd_HHmmss}.{GetFileExtension()}",
                Format = SelectedFormat,
                Bitrate = SelectedBitrate
            };

            await _recordingService.StartRecordingAsync(session);
            IsRecording = true;
        }

        [RelayCommand]
        private async Task StopRecording()
        {
            await _recordingService.StopRecordingAsync();
            IsRecording = false;
            RecordingDuration = TimeSpan.Zero;
        }

        [RelayCommand]
        private async Task PauseRecording()
        {
            await _recordingService.PauseRecordingAsync();
        }

        [RelayCommand]
        private async Task ResumeRecording()
        {
            await _recordingService.ResumeRecordingAsync();
        }

        private void OnRecordingStatusChanged(object? sender, RecordingSession session)
        {
            IsRecording = session.Status == RecordingStatus.Recording;
        }

        private void OnRecordingDurationChanged(object? sender, TimeSpan duration)
        {
            RecordingDuration = duration;
        }

        private string GetFileExtension()
        {
            return SelectedFormat switch
            {
                AudioFormat.MP3 => "mp3",
                AudioFormat.AAC => "aac",
                AudioFormat.OGG => "ogg",
                AudioFormat.FLAC => "flac",
                _ => "wav"
            };
        }
    }
}

