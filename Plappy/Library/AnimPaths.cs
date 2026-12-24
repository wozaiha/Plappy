using System.Text.RegularExpressions;

namespace Plappy.Library;

/// <summary>How an animation is started: an emote, or one of the four idle postures with their numbered poses.</summary>
internal enum Posture
{
    Emote,
    Stand,
    Chair,
    Ground,
    Doze,
}

/// <summary>A human's shared body PAP: <c>chara/human/c0801/animation/a0001/bt_common/emote/s_pose01_loop.pap</c>.</summary>
internal readonly record struct PapPath(string Race, string Key)
{
    public override string ToString() => AnimPaths.Pap(Race, Key);
}

/// <summary>
/// The names behind animation files: which timeline a PAP belongs to, which keys are one emote (its start and loop, its sitting versions),
/// and how a pose key is reached. No game access: the offline tests compile this file.
/// </summary>
internal static partial class AnimPaths
{
    [GeneratedRegex(@"^chara/human/(c\d{4})/animation/a0001/bt_common/(.+)\.pap$")]
    private static partial Regex Body();

    [GeneratedRegex(@"^emote/([sjl]_)?pose(\d\d)$")]
    private static partial Regex Pose();

    [GeneratedRegex(@"^emote/[usjl]_(?!pose\d)(.+)$")]
    private static partial Regex Seated();

    /// <summary>The game path as Penumbra keys it: lower case, forward slashes.</summary>
    public static string Normalize(string path) => path.Replace('\\', '/').Trim().TrimStart('/').ToLowerInvariant();

    public static string Pap(string race, string key) => $"chara/human/{race}/animation/a0001/bt_common/{key}.pap";

    /// <summary>The game path of a race's body skeleton.</summary>
    public static string Skeleton(string race) => $"chara/human/{race}/skeleton/base/b0001/skl_{race}b0001.sklb";

    /// <summary>The race and timeline key of a normalized body PAP path, or null for any other file (a job's, a face's, a monster's).</summary>
    public static PapPath? Parse(string path) =>
        Body().Match(path) is { Success: true } match && Playable(match.Groups[2].Value) ? new PapPath(match.Groups[1].Value, match.Groups[2].Value) : null;

    /// <summary>Emotes and idles only: movement, faces and the height-adjusting layers over a hug aren't something to pick.</summary>
    private static bool Playable(string key) =>
        key.StartsWith("emote/", StringComparison.Ordinal) || key.StartsWith("emote_sp/", StringComparison.Ordinal) || key == "resident/idle";

    /// <summary>The key without its part of the emote: <c>emote/s_pose01_loop</c> and <c>_start</c> are both <c>emote/s_pose01</c>.</summary>
    public static string BaseKey(string key)
    {
        foreach (var part in (string[])["_loop", "_start", "_end"])
            if (key.EndsWith(part, StringComparison.Ordinal))
                return key[..^part.Length];
        return key;
    }

    /// <summary>Whether a key is the clip that plays on, rather than one that leads into it or out of it.</summary>
    public static bool PlaysOn(string key) => !key.EndsWith("_start", StringComparison.Ordinal) && !key.EndsWith("_end", StringComparison.Ordinal);

    /// <summary>The emote a key belongs to: clapping on a chair (<c>emote/s_clap</c>) is still <c>emote/clap</c>.</summary>
    public static string Family(string key)
    {
        var basic = BaseKey(key);
        return basic is "emote/s_doze" ? basic : Seated().Match(basic) is { Success: true } match ? "emote/" + match.Groups[1].Value : basic;
    }

    /// <summary>The posture a key plays in and its pose number (0 is the posture's own idle); an emote for anything else.</summary>
    public static (Posture Posture, int Number) PoseOf(string key)
    {
        var basic = BaseKey(key);
        switch (basic)
        {
            case "resident/idle": return (Posture.Stand, 0);
            case "emote/sit": return (Posture.Chair, 0);
            case "emote/jmn": return (Posture.Ground, 0);
            case "emote/bed_liedown": return (Posture.Doze, 0);
        }
        if (Pose().Match(basic) is not { Success: true } match)
            return (Posture.Emote, 0);
        var posture = match.Groups[1].Value switch
        {
            "s_" => Posture.Chair,
            "j_" => Posture.Ground,
            "l_" => Posture.Doze,
            _ => Posture.Stand,
        };
        return (posture, int.Parse(match.Groups[2].Value));
    }

    /// <summary>The game's emote names by <see cref="Family"/>, set once the game's sheets are read.</summary>
    public static IReadOnlyDictionary<string, string> EmoteNames { get; set; } = new Dictionary<string, string>();

    /// <summary>What a key is called in the lists: "Ground sit 2", the emote's name, or the key itself.</summary>
    public static string Label(string key)
    {
        var (posture, number) = PoseOf(key);
        var name = posture switch
        {
            Posture.Stand => "Idle",
            Posture.Chair => "Sit",
            Posture.Ground => "Ground sit",
            Posture.Doze => "Doze",
            _ => null,
        };
        if (name != null)
            return number == 0 ? name : $"{name} {number}";
        var basic = BaseKey(key);
        if (EmoteNames.TryGetValue(basic, out var emote))
            return emote;
        var last = basic[(basic.LastIndexOf('/') + 1)..].Replace('_', ' ').Trim();
        return last.Length == 0 ? basic : char.ToUpperInvariant(last[0]) + last[1..];
    }
}
