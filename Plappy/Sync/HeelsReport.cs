using System.Text.Json;

namespace Plappy.Sync;

/// <summary>What Simple Heels tells about your own character (its <c>GetLocalPlayer</c>). No game access: the offline tests compile this file.</summary>
internal static class HeelsReport
{
    /// <summary>
    /// The height your shoes give you while you play <paramref name="emote"/> (the emote mode and the pose; null in none), wherever a temporary
    /// offset has moved you. An offset set for that emote takes the place of the shoes', unless it goes on top of it. 0 when it can't be read.
    /// </summary>
    public static float Height(string report, (uint Mode, byte Pose)? emote)
    {
        try
        {
            using var document = JsonDocument.Parse(report);
            var root = document.RootElement;
            if (!root.TryGetProperty("DefaultOffset", out var height))
                return 0;
            // The first one that is for this emote counts, as in Simple Heels.
            if (emote is { } plays && root.TryGetProperty("EmoteConfigs", out var configs) && configs.ValueKind == JsonValueKind.Array)
                foreach (var config in configs.EnumerateArray())
                    if (config.TryGetProperty("Emote", out var own) && Is(own, plays) || config.TryGetProperty("LinkedEmotes", out var linked) && linked.EnumerateArray().Any(one => Is(one, plays)))
                        return config.TryGetProperty("RelativeOffset", out var onTop) && onTop.GetBoolean() ? height.GetSingle() : 0;
            return height.GetSingle();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return 0; }
    }

    private static bool Is(JsonElement emote, (uint Mode, byte Pose) plays) =>
        (emote.TryGetProperty("e", out var mode) ? mode.GetUInt32() : 0) == plays.Mode && (emote.TryGetProperty("c", out var pose) ? pose.GetInt32() : 0) == plays.Pose;
}
