using System;
using System.Threading;

namespace FCZBroadcaster.Services.AudioService
{
    /// <summary>
    /// Lock-free single-producer single-consumer ring buffer for real-time audio
    /// Based on architecture used in professional broadcast software (SAM Broadcaster, Rocket Broadcaster)
    /// </summary>
    public class LockFreeRingBuffer
    {
        private readonly float[] _buffer;
        private readonly int _capacity;
        private int _writeIndex;
        private int _readIndex;
        
        public LockFreeRingBuffer(int capacity)
        {
            _capacity = capacity;
            _buffer = new float[capacity];
            _writeIndex = 0;
            _readIndex = 0;
        }
        
        /// <summary>
        /// Number of samples available to read
        /// </summary>
        public int AvailableRead
        {
            get
            {
                int write = Volatile.Read(ref _writeIndex);
                int read = _readIndex;
                return write >= read ? (write - read) : (_capacity - read + write);
            }
        }
        
        /// <summary>
        /// Number of samples that can be written
        /// </summary>
        public int AvailableWrite
        {
            get
            {
                int write = _writeIndex;
                int read = Volatile.Read(ref _readIndex);
                int available = read > write ? (read - write - 1) : (_capacity - write + read - 1);
                return Math.Max(0, available);
            }
        }
        
        /// <summary>
        /// Write samples to the ring buffer (producer)
        /// </summary>
        public int Write(float[] source, int offset, int count)
        {
            int available = AvailableWrite;
            int toWrite = Math.Min(count, available);
            
            if (toWrite == 0) return 0;
            
            int writeIdx = _writeIndex;
            int firstPart = Math.Min(toWrite, _capacity - writeIdx);
            
            // Manual copy to avoid Array.Copy type mismatch issues
            // Copy first part (up to end of buffer)
            for (int i = 0; i < firstPart; i++)
            {
                _buffer[writeIdx + i] = source[offset + i];
            }
            
            // Copy second part (wrap around to beginning)
            if (toWrite > firstPart)
            {
                int secondPart = toWrite - firstPart;
                for (int i = 0; i < secondPart; i++)
                {
                    _buffer[i] = source[offset + firstPart + i];
                }
            }
            
            // Update write index with memory barrier
            Volatile.Write(ref _writeIndex, (writeIdx + toWrite) % _capacity);
            return toWrite;
        }
        
        /// <summary>
        /// Read samples from the ring buffer (consumer)
        /// </summary>
        public int Read(float[] destination, int offset, int count)
        {
            int available = AvailableRead;
            int toRead = Math.Min(count, available);
            
            if (toRead == 0) return 0;
            
            int readIdx = _readIndex;
            int firstPart = Math.Min(toRead, _capacity - readIdx);
            
            // Manual copy to avoid Array.Copy type mismatch issues
            // Copy first part (up to end of buffer)
            for (int i = 0; i < firstPart; i++)
            {
                destination[offset + i] = _buffer[readIdx + i];
            }
            
            // Copy second part (wrap around to beginning)
            if (toRead > firstPart)
            {
                int secondPart = toRead - firstPart;
                for (int i = 0; i < secondPart; i++)
                {
                    destination[offset + firstPart + i] = _buffer[i];
                }
            }
            
            // Update read index with memory barrier
            Volatile.Write(ref _readIndex, (readIdx + toRead) % _capacity);
            return toRead;
        }
        
        /// <summary>
        /// Clear the ring buffer
        /// </summary>
        public void Clear()
        {
            Volatile.Write(ref _writeIndex, 0);
            Volatile.Write(ref _readIndex, 0);
        }
    }
}
