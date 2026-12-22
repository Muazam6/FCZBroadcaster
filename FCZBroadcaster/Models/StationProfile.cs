using System;
using System.Collections.Generic;

namespace FCZBroadcaster.Models
{
    /// <summary>
    /// A saved station setup: identity sent to listeners' players and directories, which
    /// servers go live, and the encoder format. Switching profiles changes all of these at once.
    /// </summary>
    public class StationProfile
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "Default";

        // Station identity (Icecast ice-* / Shoutcast icy-* headers)
        public string StationName { get; set; } = "FriendChatZone Radio";
        public string Genre { get; set; } = "Various";
        public string Description { get; set; } = "Live from FriendChatZone";
        public string WebsiteUrl { get; set; } = "https://www.friendchatzone.com";
        public bool ListInPublicDirectory { get; set; }

        // Which saved servers are enabled when this profile is active
        public List<Guid> EnabledServerIds { get; set; } = new();

        // Encoder
        public int Bitrate { get; set; } = 128;
        public int SampleRate { get; set; } = 44100;
        public int Channels { get; set; } = 2;

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        public override string ToString() => Name;
    }

    /// <summary>Identity text that goes into the source-client headers.</summary>
    public sealed class StationIdentity
    {
        public string StationName { get; init; } = string.Empty;
        public string Genre { get; init; } = "Various";
        public string Description { get; init; } = string.Empty;
        public string WebsiteUrl { get; init; } = string.Empty;
        public bool IsPublic { get; init; }

        public static StationIdentity From(StationProfile? p) => p == null
            ? new StationIdentity()
            : new StationIdentity
            {
                StationName = p.StationName ?? string.Empty,
                Genre = string.IsNullOrWhiteSpace(p.Genre) ? "Various" : p.Genre,
                Description = p.Description ?? string.Empty,
                WebsiteUrl = p.WebsiteUrl ?? string.Empty,
                IsPublic = p.ListInPublicDirectory
            };
    }
}
