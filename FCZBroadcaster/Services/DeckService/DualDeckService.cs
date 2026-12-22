using System;
using System.Threading.Tasks;
using FCZBroadcaster.Services.Configuration;

namespace FCZBroadcaster.Services.DeckService
{
    public class DualDeckService : IDualDeckService
    {
        private readonly IConfigurationService _configurationService;
        private readonly DeckPlayer _deck1;
        private readonly DeckPlayer _deck2;
        
        // PREALLOCATED BUFFERS - No allocation in audio thread!
        // This eliminates GC pressure and allocation latency spikes
        private float[] _deck1Buffer = new float[8192];
        private float[] _deck2Buffer = new float[8192];

        public IDeckPlayer Deck1 => _deck1;
        public IDeckPlayer Deck2 => _deck2;

        public DualDeckService(IConfigurationService configurationService)
        {
            _configurationService = configurationService;
            _deck1 = new DeckPlayer(configurationService);
            _deck2 = new DeckPlayer(configurationService);
        }

        public int GetAudioData(float[] buffer, int offset, int count, int targetSampleRate)
        {
            // Resize buffers if needed (rare - only happens once)
            if (_deck1Buffer.Length < count)
            {
                _deck1Buffer = new float[count];
                _deck2Buffer = new float[count];
            }
            
            int deck1Read = _deck1.GetAudioData(_deck1Buffer, 0, count, targetSampleRate);
            int deck2Read = _deck2.GetAudioData(_deck2Buffer, 0, count, targetSampleRate);
            
            // Mix the two decks together
            for (int i = 0; i < count; i++)
            {
                float sample1 = i < deck1Read ? _deck1Buffer[i] : 0f;
                float sample2 = i < deck2Read ? _deck2Buffer[i] : 0f;
                
                // Peaks are handled by the master limiter; clamping here would hard-clip crossfades
                buffer[offset + i] = sample1 + sample2;
            }
            
            return Math.Max(deck1Read, deck2Read);
        }

        public void EnableStreamingMode(bool enable)
        {
            _deck1.EnableStreamingMode(enable);
            _deck2.EnableStreamingMode(enable);
        }

        public void SetDuckMultiplier(float multiplier)
        {
            _deck1.SetDuckMultiplier(multiplier);
            _deck2.SetDuckMultiplier(multiplier);
        }

        public void Dispose()
        {
            _deck1?.Dispose();
            _deck2?.Dispose();
        }
    }
}

