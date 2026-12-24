namespace Plappy.Library;

/// <summary>
/// One person's part in an animation: which mod it is from, which timeline it plays, the mod options picked for it (a group left out is picked
/// automatically for whoever plays it), and where they stand from the first role's spot.
/// </summary>
internal sealed class AnimRole
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The mod's folder in Penumbra's directory.</summary>
    public string Mod { get; set; } = string.Empty;

    /// <summary>The timeline that plays on, without its part: <c>emote/s_pose01</c>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Every timeline the role can play on, <see cref="Key"/> among them, when the mod has it on several ("Hum", "Sweat"); else empty.</summary>
    public List<string> Variants { get; set; } = [];

    /// <summary>Whether <see cref="Key"/> holds, rather than whichever of <see cref="Variants"/> fits who plays it.</summary>
    public bool KeyByHand { get; set; }

    /// <summary>Whose clip it plays, in a mod with one for men and another for women on the same timeline; null for whichever fits.</summary>
    public bool? Female { get; set; }

    public Dictionary<string, List<string>> Options { get; set; } = [];

    /// <summary>Metres to the left, up and forward of the first role's spot, and degrees turned from it.</summary>
    public float Left { get; set; }
    public float Up { get; set; }
    public float Forward { get; set; }
    public float Turn { get; set; }

    /// <summary>Whether <see cref="Turn"/> holds, also when it is 0, rather than what <see cref="FacingGuess"/> makes of the clips. One saved turned by a version before that is turned by hand.</summary>
    public bool FacingByHand { get => field || Turn != 0; set; }

    /// <summary>Seconds this role plays ahead of the first one.</summary>
    public float Lead { get; set; }

    public AnimRole Clone() => new()
    {
        Name = Name, Mod = Mod, Key = Key, Left = Left, Up = Up, Forward = Forward, Turn = Turn, FacingByHand = FacingByHand, Lead = Lead,
        Options = Options.ToDictionary(pair => pair.Key, pair => pair.Value.ToList()),
        Variants = [.. Variants], KeyByHand = KeyByHand, Female = Female,
    };

    /// <summary>The timelines to choose from for whoever plays it, <see cref="Key"/> first.</summary>
    public List<string> Keys() => KeyByHand ? [Key] : [Key, .. Variants.Where(key => key != Key)];
}

/// <summary>A DPS of Slappy's that starts and ends with an animation: which role gives, which receives, and where, as Slappy numbers the spots.</summary>
internal sealed record DpsLink(int Giver, int Receiver, int Spot)
{
    public const int Most = 6;

    public static readonly string[] Spots = ["Pussy", "Butthole", "Mouth", "Left hand", "Right hand", "Breasts"];

    /// <summary>Whether it can be one between <paramref name="roles"/> people.</summary>
    public bool Fits(int roles) => Giver != Receiver && Giver >= 0 && Giver < roles && Receiver >= 0 && Receiver < roles && Spot >= 0 && Spot < Spots.Length;
}

/// <summary>The DPS an animation is started with, by its roles, and whether Plappy picked them rather than the user.</summary>
internal sealed record DpsPlan(IReadOnlyList<DpsLink> Links, bool Guessed);

/// <summary>An animation of the library: two roles or more, or a single one that still needs a partner.</summary>
internal sealed class PairAnimation
{
    /// <summary>For one found in a mod: its folder, then what tells it from the mod's others. A made one has a random id.</summary>
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>The mod's name, for the search and the tile's second line.</summary>
    public string Source { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public List<AnimRole> Roles { get; set; } = [];

    /// <summary>The DPS that goes with it, when the user set it: <see cref="DpsByHand"/>.</summary>
    public List<DpsLink> Dps { get; set; } = [];

    /// <summary>Whether <see cref="Dps"/> holds, also when it is empty, rather than what <see cref="DpsGuess"/> makes of the clips. One saved by a version before that has its DPS by hand.</summary>
    public bool DpsByHand { get => field || Dps.Count > 0; set; }

    /// <summary>Whether the mod reads like a partner animation. One that doesn't shows only under the other animations.</summary>
    public bool Paired { get; set; }

    /// <summary>Whether a role faces the way the user set. Turning the first one sets how everybody faces it.</summary>
    public bool FacingHeld(int role) => Roles[0].Turn != 0 || Roles[role].FacingByHand;

    public PairAnimation Clone() => new()
    {
        Id = Id, Name = Name, Source = Source, Author = Author, Paired = Paired, Roles = [.. Roles.Select(role => role.Clone())], Dps = [.. Dps], DpsByHand = DpsByHand,
    };

    /// <summary>Takes a role out, and the DPS it was part of.</summary>
    public void RemoveRole(int index)
    {
        Roles.RemoveAt(index);
        Dps = [.. Dps.Where(link => link.Giver != index && link.Receiver != index).Select(link => link with { Giver = After(link.Giver), Receiver = After(link.Receiver) })];

        int After(int role) => role > index ? role - 1 : role;
    }
}
