using System;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.RecordingService
{
    public interface IRecordingService
    {
        event EventHandler<RecordingSession>? RecordingStatusChanged;
        event EventHandler<TimeSpan>? RecordingDurationChanged;
        
        Task StartRecordingAsync(RecordingSession session);
        Task StopRecordingAsync();
        Task PauseRecordingAsync();
        Task ResumeRecordingAsync();
        void WriteAudioData(float[] audioData);
        RecordingSession? CurrentSession { get; }
        bool IsRecording { get; }
    }
}

