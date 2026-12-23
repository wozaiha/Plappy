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

    public Dictionary<string, List<string>> Options { get; set; } = [];

    /// <summary>Metres to the left, up and forward of the first role's spot, and degrees turned from it.</summary>
    public float Left { get; set; }
    public float Up { get; set; }
    public float Forward { get; set; }
    public float Turn { get; set; }

    /// <summary>Seconds this role plays ahead of the first one.</summary>
    public float Lead { get; set; }

    public AnimRole Clone() => new()
    {
        Name = Name, Mod = Mod, Key = Key, Left = Left, Up = Up, Forward = Forward, Turn = Turn, Lead = Lead,
        Options = Options.ToDictionary(pair => pair.Key, pair => pair.Value.ToList()),
    };
}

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

    /// <summary>Whether the mod reads like a partner animation. One that doesn't shows only under the other animations.</summary>
    public bool Paired { get; set; }

    public PairAnimation Clone() => new()
    {
        Id = Id, Name = Name, Source = Source, Author = Author, Paired = Paired, Roles = [.. Roles.Select(role => role.Clone())],
    };
}
