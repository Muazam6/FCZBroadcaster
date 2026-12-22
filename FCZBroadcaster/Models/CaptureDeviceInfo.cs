namespace FCZBroadcaster.Models
{
    /// <summary>Microphone/input device for the mic picker (WASAPI capture).</summary>
    public sealed class CaptureDeviceInfo
    {
        public string ProductName { get; init; } = string.Empty;
        public string DeviceId { get; init; } = string.Empty;
        public int DeviceIndex { get; init; }

        public override string ToString() => ProductName;
    }
}
