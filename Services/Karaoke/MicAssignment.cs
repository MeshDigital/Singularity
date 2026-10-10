using System;
using System.Collections.Generic;
using Singularity.Configuration;
using Singularity.Karaoke.Audio;

namespace Singularity.Services.Karaoke;

/// <summary>Which device and channel a singer uses. An empty device id means the Windows default microphone.</summary>
public sealed record MicAssignment(int Player, string DeviceId, MicChannel Channel)
{
    /// <summary>Identifies the capture device; players sharing one (a two-mic adapter) share one capture.</summary>
    public string DeviceKey => DeviceId ?? "";

    /// <summary>The most singers at once.</summary>
    public const int MaxPlayers = 3;

    /// <summary>The configured singers: player 1 always, players 2 and 3 when enabled (numbered as set up, so P3 stays P3).</summary>
    public static IReadOnlyList<MicAssignment> FromConfig(AppConfig config)
    {
        var players = new List<MicAssignment> { new(1, config.KaraokeMicDeviceId ?? "", Parse(config.KaraokeMicChannel)) };
        // dev: --players N sings with N singers for this run; a player who isn't set up shares player 1's mic.
        int? forced = RuntimeOptions.Players;
        void Add(int player, bool enabled, string? deviceId, string? channel)
        {
            if (forced is { } n && player > n) return;
            if (enabled) players.Add(new MicAssignment(player, deviceId ?? "", Parse(channel)));
            else if (forced is not null) players.Add(players[0] with { Player = player });
        }
        Add(2, config.KaraokeMic2Enabled, config.KaraokeMic2DeviceId, config.KaraokeMic2Channel);
        Add(3, config.KaraokeMic3Enabled, config.KaraokeMic3DeviceId, config.KaraokeMic3Channel);
        return players;
    }

    public static MicChannel Parse(string? value) =>
        Enum.TryParse<MicChannel>(value, ignoreCase: true, out var channel) ? channel : MicChannel.Mix;
}
