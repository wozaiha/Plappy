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
        new("0.1.0",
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
