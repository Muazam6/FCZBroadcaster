namespace FCZBroadcaster.Services.AudioService
{
    /// <summary>
    /// Reusable capture buffer slice — handler must copy/process synchronously before returning.
    /// </summary>
    public readonly struct SystemAudioChunk
    {
        public byte[] Buffer { get; init; }
        public int Count { get; init; }
    }
}
