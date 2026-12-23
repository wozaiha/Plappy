namespace Plappy.Library;

/// <summary>A mod that is on in a collection, with its settings there.</summary>
internal sealed record WornMod(ModData Mod, string Root, int Priority, IReadOnlyDictionary<string, List<string>> Options);

/// <summary>
/// What a collection's mods change about how characters look: a spawned partner with a collection of their own wears a design's modded gear
/// through it. No game access: the offline tests compile this file.
/// </summary>
internal static class Wardrobe
{
    /// <summary>Game path to file on disk. As in Penumbra, the mod with the higher priority wins, then the group, then the options over the defaults.</summary>
    public static Dictionary<string, string> Files(IEnumerable<WornMod> mods)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var worn in mods.OrderByDescending(worn => worn.Priority))
            foreach (var option in Active(worn.Mod, worn.Options))
                foreach (var (path, local) in option.Files)
                    if (IsLook(path))
                        files.TryAdd(path, Path.GetFullPath(Path.Combine(worn.Root, local.Replace('/', '\\'))));
        return files;
    }

    private static IEnumerable<ModOption> Active(ModData mod, IReadOnlyDictionary<string, List<string>> options) => mod.Groups
        .Select((group, i) => (Group: group, Index: i)).OrderByDescending(row => row.Group.Priority).ThenByDescending(row => row.Index)
        .SelectMany(row => row.Group.Active(options.GetValueOrDefault(row.Group.Name) ?? row.Group.DefaultPicks())).Append(mod.Default);

    // Bodies, faces, hair, gear and their skeletons; animations are Plappy's to choose.
    private static bool IsLook(string path) => path.StartsWith("chara/", StringComparison.Ordinal) && !path.Contains("/animation/", StringComparison.Ordinal);
}
