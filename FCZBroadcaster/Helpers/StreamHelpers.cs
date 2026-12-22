using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Helpers
{
    public static class StreamHelpers
    {
        /// <summary>
        /// Build Icecast/Shoutcast source authentication string
        /// </summary>
        public static string BuildAuthString(string username, string password)
        {
            var credentials = $"{username}:{password}";
            var bytes = Encoding.UTF8.GetBytes(credentials);
            return Convert.ToBase64String(bytes);
        }

        /// <summary>
        /// Build stream URL from components
        /// </summary>
        public static string BuildStreamUrl(string serverUrl, int port, string mountPoint)
        {
            // Remove any trailing slashes from server URL
            serverUrl = serverUrl.TrimEnd('/');
            
            // Ensure mount point starts with /
            if (!mountPoint.StartsWith("/"))
                mountPoint = "/" + mountPoint;

            return $"http://{serverUrl}:{port}{mountPoint}";
        }

        /// <summary>
        /// Validate stream server URL
        /// </summary>
        /// <summary>
        /// Accepts "host", "host:port", "http://host/", "https://host:8000/path" and returns just the host,
        /// so a pasted URL doesn't break the raw TCP connection.
        /// </summary>
        public static string NormalizeHost(string? serverUrl)
        {
            var s = (serverUrl ?? string.Empty).Trim();
            int scheme = s.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) s = s.Substring(scheme + 3);
            int slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);
            int at = s.LastIndexOf('@');
            if (at >= 0) s = s.Substring(at + 1);
            // strip :port unless it's an IPv6 literal
            if (s.StartsWith("[", StringComparison.Ordinal))
            {
                int close = s.IndexOf(']');
                if (close > 0) s = s.Substring(1, close - 1);
            }
            else if (s.Count(c => c == ':') == 1)
            {
                s = s.Substring(0, s.IndexOf(':'));
            }
            return s;
        }

        public static bool ValidateServerUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            // Basic validation - can be enhanced
            return !url.Contains("://") || url.StartsWith("http://") || url.StartsWith("https://");
        }

        /// <summary>
        /// Format listener count for display
        /// </summary>
        public static string FormatListenerCount(int count)
        {
            if (count == 0)
                return "No listeners";
            if (count == 1)
                return "1 listener";
            return $"{count} listeners";
        }

        /// <summary>
        /// Format uptime duration
        /// </summary>
        public static string FormatUptime(TimeSpan uptime)
        {
            if (uptime.TotalDays >= 1)
                return $"{(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m";
            if (uptime.TotalHours >= 1)
                return $"{(int)uptime.TotalHours}h {uptime.Minutes}m";
            return $"{uptime.Minutes}m {uptime.Seconds}s";
        }

        /// <summary>
        /// Format bitrate for display
        /// </summary>
        public static string FormatBitrate(int bitrate)
        {
            return $"{bitrate} kbps";
        }

        public static long EstimateRecordingBytes(int bitrateKbps, TimeSpan duration, AudioFormat format, int sampleRate = 44100)
        {
            if (format == AudioFormat.WAV)
                return (long)(sampleRate * 2 * 2 * duration.TotalSeconds);

            int kbps = Math.Clamp(bitrateKbps, 32, 320);
            return (long)(kbps * 125.0 * duration.TotalSeconds);
        }

        public static string FormatFileSize(long bytes)
        {
            if (bytes >= 1_073_741_824)
                return $"{bytes / 1_073_741_824.0:0.##} GB";
            if (bytes >= 1_048_576)
                return $"{bytes / 1_048_576.0:0.#} MB";
            if (bytes >= 1024)
                return $"{bytes / 1024.0:0.#} KB";
            return $"{bytes} B";
        }

        public static string FormatRecordingSizeEstimate(int bitrateKbps, AudioFormat format, double hours = 2.0, int sampleRate = 44100)
        {
            var duration = TimeSpan.FromHours(hours);
            var bytes = EstimateRecordingBytes(bitrateKbps, duration, format, sampleRate);
            var size = FormatFileSize(bytes);
            return format == AudioFormat.WAV
                ? $"WAV is uncompressed — about {size} for a {hours:0.#}-hour show"
                : $"About {size} for a {hours:0.#}-hour show at {bitrateKbps} kbps MP3";
        }

        /// <summary>
        /// Shoutcast v1 sources often use the configured port or listener port + 1.
        /// </summary>
        public static IEnumerable<int> GetShoutcastSourcePorts(int configuredPort)
        {
            yield return configuredPort;
            if (configuredPort < 65535)
                yield return configuredPort + 1;
        }

        /// <summary>
        /// Shoutcast 2 legacy auth uses password:#streamId for multi-stream servers.
        /// </summary>
        public static string BuildShoutcastSourcePassword(string password, string mountPoint)
        {
            if (string.IsNullOrEmpty(password) || password.Contains(":#", StringComparison.Ordinal))
                return password;

            var streamId = ParseShoutcastStreamId(mountPoint);
            return streamId.HasValue ? $"{password}:#{streamId.Value}" : password;
        }

        public static int? ParseShoutcastStreamId(string mountPoint)
        {
            if (string.IsNullOrWhiteSpace(mountPoint))
                return null;

            mountPoint = mountPoint.Trim();
            if (mountPoint.StartsWith("#", StringComparison.Ordinal) &&
                int.TryParse(mountPoint.AsSpan(1), out int hashId))
            {
                return hashId;
            }

            if (mountPoint.StartsWith("/", StringComparison.Ordinal))
            {
                var rest = mountPoint.TrimStart('/');
                if (int.TryParse(rest, out int slashId) && rest == slashId.ToString())
                    return slashId;
            }

            return null;
        }

        public static bool IsShoutcastAuthSuccess(string response)
        {
            if (string.IsNullOrWhiteSpace(response))
                return false;

            var upper = response.ToUpperInvariant();
            if (upper.Contains("INVALID PASSWORD") || upper.Contains("BAD PASSWORD"))
                return false;

            return upper.Contains("OK2") ||
                   upper.StartsWith("OK") ||
                   upper.Contains("\r\nOK") ||
                   upper.Contains("\nOK");
        }

        public static bool IsShoutcastAuthFailure(string response)
        {
            if (string.IsNullOrWhiteSpace(response))
                return false;

            var upper = response.ToUpperInvariant();
            return upper.Contains("INVALID PASSWORD") || upper.Contains("BAD PASSWORD");
        }

        public static string BuildShoutcastIcyHeaders(StreamServer server)
            => BuildShoutcastIcyHeaders(server, server.Bitrate);

        public static string BuildShoutcastIcyHeaders(StreamServer server, int bitrateKbps)
            => BuildShoutcastIcyHeaders(server, bitrateKbps, null);

        public static string BuildShoutcastIcyHeaders(StreamServer server, int bitrateKbps, StationIdentity? station)
        {
            var url = !string.IsNullOrWhiteSpace(station?.WebsiteUrl) ? station!.WebsiteUrl.Trim() : server.ServerUrl.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "http://" + url;
            }

            string name = !string.IsNullOrWhiteSpace(station?.StationName) ? station!.StationName : server.Name;
            string genre = !string.IsNullOrWhiteSpace(station?.Genre) ? station!.Genre : "Various";
            return $"icy-name:{SanitizeIcyField(name)}\r\n" +
                   $"icy-genre:{SanitizeIcyField(genre)}\r\n" +
                   $"icy-url:{SanitizeIcyField(url)}\r\n" +
                   $"icy-pub:{(station?.IsPublic == true ? 1 : 0)}\r\n" +
                   $"icy-br:{bitrateKbps}\r\n" +
                   "icy-irc:#shoutcast\r\n" +
                   "icy-icq:0\r\n" +
                   "icy-aim:N/A\r\n" +
                   "\r\n";
        }

        public static async Task<string> ReadShoutcastAuthResponseAsync(Stream stream, TimeSpan timeout)
        {
            var buffer = new byte[4096];
            var totalRead = 0;
            using var cts = new CancellationTokenSource(timeout);

            try
            {
                while (totalRead < buffer.Length)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(totalRead), cts.Token);
                    if (read == 0)
                        break;

                    totalRead += read;
                    var text = Encoding.UTF8.GetString(buffer, 0, totalRead);

                    if (IsShoutcastAuthSuccess(text) || IsShoutcastAuthFailure(text))
                        return text;

                    if (text.Contains("\r\n\r\n", StringComparison.Ordinal))
                        return text;
                }
            }
            catch (OperationCanceledException)
            {
                // Return partial response on timeout.
            }

            return totalRead > 0
                ? Encoding.UTF8.GetString(buffer, 0, totalRead)
                : string.Empty;
        }

        public static async Task<(bool Success, string Message)> TestShoutcastConnectionAsync(
            string host,
            int port,
            string password,
            string mountPoint)
        {
            string? lastMessage = null;

            foreach (var tryPort in GetShoutcastSourcePorts(port))
            {
                try
                {
                    using var client = new System.Net.Sockets.TcpClient();
                    client.ReceiveTimeout = 10000;
                    client.SendTimeout = 10000;

                    var connectTask = client.ConnectAsync(host, tryPort);
                    var timeoutTask = Task.Delay(5000);
                    if (await Task.WhenAny(connectTask, timeoutTask) == timeoutTask)
                    {
                        lastMessage = $"Connection timeout on port {tryPort}.";
                        continue;
                    }

                    await connectTask;
                    using var stream = client.GetStream();

                    var sourcePassword = BuildShoutcastSourcePassword(password, mountPoint);
                    var passwordBytes = Encoding.UTF8.GetBytes(sourcePassword + "\r\n");
                    await stream.WriteAsync(passwordBytes);
                    await stream.FlushAsync();

                    var response = await ReadShoutcastAuthResponseAsync(stream, TimeSpan.FromSeconds(10));

                    if (IsShoutcastAuthFailure(response))
                        return (false, "Authentication failed. Check your Shoutcast password.");

                    if (IsShoutcastAuthSuccess(response))
                        return (true, $"Connection successful on port {tryPort}. Shoutcast password validated.");

                    lastMessage = string.IsNullOrWhiteSpace(response)
                        ? $"No auth response on port {tryPort}."
                        : $"Unexpected response on port {tryPort}: {response.Trim()}";
                }
                catch (Exception ex)
                {
                    lastMessage = $"Port {tryPort}: {ex.Message}";
                }
            }

            return (false, lastMessage ??
                "Could not connect. For Shoutcast v1, try source port = listener port + 1 (e.g. 8001).");
        }

        private static string SanitizeIcyField(string value) =>
            value?.Replace("\r", string.Empty).Replace("\n", string.Empty) ?? string.Empty;
    }
}

