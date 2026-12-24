namespace Plappy.Windows;

/// <summary>One change; a highlight is one of the main changes of its release.</summary>
internal sealed record ChangelogEntry(string Text, bool Highlight);

internal sealed record ChangelogRelease(string Version, IReadOnlyList<ChangelogEntry> Entries);

/// <summary>
/// What changed in each release, newest first; <see cref="ChangelogWindow"/> shows it. No game access: the offline tests compile this file, and
/// check that the newest release is the csproj's version.
/// </summary>
internal static class Changelog
{
    public static IReadOnlyList<ChangelogRelease> Releases { get; } =
    [
        new("1.0.1",
        [
            Highlight("Many more partner animations are found: Plappy now goes by your Penumbra folders too (2P, 3P and so on), not only by the mods' names. Set yours under Partner folders in the settings."),
            Highlight("Without a chair or bed, or without the emote unlocked, your character sits on the ground and the animation plays there, so people around you see it too."),
            Highlight("Partners who would face away from each other are turned around automatically. Change it with Facing under Edit roles."),
            Entry("Roles are guessed better: a pair split over two mods, or a male and a female version on one emote. If a mod has a role on several emotes, you can pick which one plays."),
            Entry("The partner list shows whoever can take part first, and says what the others need. Playing with others needs Slappy & Grabby 0.1.1874 or newer."),
            Entry("Fixed: Moving yourself with Simple Heels moved your partners too."),
            Entry("Fixed: Some emotes you have unlocked weren't found."),
        ]),
        new("1.0.0",
        [
            Highlight("The first version: a library of the partner animations in your Penumbra mods, with moving previews, favorites, categories and search."),
            Highlight("Play one with your partners: lined up, and started at the same moment for everyone. This needs Slappy & Grabby on both sides."),
            Highlight("Play one in GPose with partners Plappy adds there."),
            Entry("If your partner doesn't have the mod, the sync plugin you both use sends them the animation."),
            Entry("An animation can start Slappy & Grabby's DPS and end it when it ends. Plappy picks who gives and who receives, or you set it under Edit roles."),
            Entry("Move and turn your character with arrows and a ring, and keep the position with the animation. This needs Simple Heels."),
        ]),
    ];

    private static ChangelogEntry Entry(string text) => new(text, false);

    private static ChangelogEntry Highlight(string text) => new(text, true);
}
