using System;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.DeckService
{
    public interface IDualDeckService : IDisposable
    {
        IDeckPlayer Deck1 { get; }
        IDeckPlayer Deck2 { get; }
        
        int GetAudioData(float[] buffer, int offset, int count, int targetSampleRate);
        void EnableStreamingMode(bool enable);
        void SetDuckMultiplier(float multiplier);
    }
}

