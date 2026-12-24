using Dalamud.Configuration;

namespace Plappy;

/// <summary>Whose body the partner Plappy spawns in GPose is copied from.</summary>
public enum PartnerSource
{
    You,
    Target,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const float MinTile = 110, MaxTile = 260;

    public int Version { get; set; } = 1;

    public float Tile { get; set; } = 150;
    public float Sidebar { get; set; } = 170;
    public float Details { get; set; } = 300;

    /// <summary>Move the wireframes all the time, rather than only under the mouse.</summary>
    public bool MoveWires { get; set; }

    /// <summary>Do the emote or pose for real when you have it, so people without Plappy see it too.</summary>
    public bool RealEmotes { get; set; } = true;

    /// <summary>Start an emote that plays once over and over, rather than end with it. Whoever starts it decides for everyone.</summary>
    public bool Repeat { get; set; }

    /// <summary>Move onto the host's spot with Simple Heels, so everyone sees you there.</summary>
    public bool LineUp { get; set; } = true;

    /// <summary>Pick the DPS that goes with an animation from its clips, unless it was set by hand.</summary>
    public bool AutoDps { get; set; } = true;

    /// <summary>The folders in Penumbra's mod list with partner animations, commas between them, a # where the number of people is.</summary>
    public string PartnerFolders { get; set; } = Library.PeopleHint.Default;

    public PartnerSource Partner { get; set; }

    /// <summary>The Glamourer design a spawned partner wears; empty for the look they were copied with.</summary>
    public Guid Design { get; set; }

    /// <summary>Where in the clip a picture is taken, from 0 to 1.</summary>
    public float PictureAt { get; set; } = .35f;

    /// <summary>Seconds hair and clothes get to settle before a picture.</summary>
    public float PictureWait { get; set; } = .8f;
}
