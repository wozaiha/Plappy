using System.Security.Cryptography;
using Dalamud.Plugin.Services;
using Plappy.Library;

namespace Plappy.Game;

/// <summary>
/// The animation mods in Penumbra's folder, read off the framework thread, and their PAPs by content, which is how a partner's copy of a file
/// is found: the same mod may have another folder, name or options there. Only reads.
/// </summary>
internal sealed class ModLibrary(Configuration config, PenumbraLink penumbra, IFramework framework, IPluginLog log) : IDisposable
{
    // A burst of changes (an import, a mass delete) is one scan.
    private const int Settle = 1500;
    // Penumbra looks through all its mods for each one it is asked about: this many a frame.
    private const int Batch = 100;

    private readonly CancellationTokenSource stop = new();
    private Dictionary<string, ModData> mods = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, HashSet<string>> skeletons = [];
    private volatile Dictionary<long, List<string>>? sizes;
    private Dictionary<string, PeopleHint> hints = new(StringComparer.OrdinalIgnoreCase);
    private Task? scan, index, check;
    private long wanted;
    private int generation;

    public bool Scanning => scan is { IsCompleted: false };

    /// <summary>Why the last scan found nothing, or null.</summary>
    public string? Problem { get; private set; }

    public string? Root { get; private set; }

    /// <summary>A scan's animations, on the framework thread.</summary>
    public event Action<List<PairAnimation>>? Scanned;

    /// <summary>The mod folder changed (any thread): scan once it has settled.</summary>
    public void Changed() => Interlocked.Exchange(ref wanted, Environment.TickCount64 + Settle);

    /// <summary>Scans again when a mod was moved into or out of a partner folder: Penumbra doesn't tell.</summary>
    public void Recheck()
    {
        var (known, before, folders) = (mods, hints, config.PartnerFolders);
        if (!penumbra.Ready || Scanning || check is { IsCompleted: false } || known.Count == 0)
            return;
        check = Task.Run(async () =>
        {
            var now = await Hints(known.Keys, folders).ConfigureAwait(false);
            if (penumbra.Ready && ReferenceEquals(known, mods) && known.Keys.Any(mod => now.GetValueOrDefault(mod) != before.GetValueOrDefault(mod)))
                Changed();
        }, stop.Token);
    }

    public ModData? Mod(string folder) => mods.GetValueOrDefault(folder);

    /// <summary>The files any mod has for a race's skeleton (its game path), whether the mod is on or not.</summary>
    public IReadOnlyCollection<string> Skeletons(string path) => skeletons.GetValueOrDefault(path) ?? [];

    public void Tick()
    {
        var at = Interlocked.Read(ref wanted);
        if (at == 0 || Environment.TickCount64 < at || Scanning)
            return;
        Interlocked.Exchange(ref wanted, 0);
        Root = penumbra.Root;
        if (Root is not { } root || !Directory.Exists(root))
        {
            Problem = "Penumbra isn't running.";
            return;
        }
        Problem = null;
        var (mine, folders) = (++generation, config.PartnerFolders);
        scan = Task.Run(async () =>
        {
            try { await Scan(root, folders, mine).ConfigureAwait(false); }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.Error(e, "Could not look through the mods.");
                Problem = "Your mods couldn't be looked through. The Dalamud log (/xllog) says why.";
            }
        }, stop.Token);
    }

    /// <summary>Gets <see cref="Find"/> ready off the framework thread: the first look at every file's size takes seconds in a big library.</summary>
    public void Index()
    {
        var (root, known) = (Root, mods);
        if (sizes != null || index is { IsCompleted: false } || root == null || known.Count == 0)
            return;
        index = Task.Run(() =>
        {
            var found = Sizes(root, known);
            if (ReferenceEquals(known, mods))
                sizes = found;
        }, stop.Token);
    }

    /// <summary>
    /// The copy in this library of a file someone else named by its SHA1 and size, with the mod's sounds and effects for it; null without one.
    /// Runs off the framework thread.
    /// </summary>
    public Task<(string File, IReadOnlyDictionary<string, string> Extra)?> Find(string hash, long size)
    {
        Index();
        var (root, known, indexing) = (Root, mods, index);
        return Task.Run<(string, IReadOnlyDictionary<string, string>)?>(async () =>
        {
            if (root == null)
                return null;
            if (indexing != null)
                await indexing.ConfigureAwait(false);
            var bySize = sizes;
            if (bySize == null)
            {
                bySize = Sizes(root, known);
                // Not kept when the mods were scanned again meanwhile.
                if (ReferenceEquals(known, mods))
                    sizes = bySize;
            }
            foreach (var file in bySize.GetValueOrDefault(size) ?? [])
            {
                if (Hash(file) != hash)
                    continue;
                var folder = Path.GetRelativePath(root, file).Split('\\', '/')[0];
                return (file, known.TryGetValue(folder, out var mod) ? OptionPick.Extras(mod, Path.Combine(root, folder), file) : new Dictionary<string, string>());
            }
            return null;
        }, stop.Token);
    }

    /// <summary>What the mods in <paramref name="on"/> change about looks: every mod, not only those with animations. Runs off the framework thread.</summary>
    public Task<Dictionary<string, string>> Wardrobe(IReadOnlyDictionary<string, (int Priority, Dictionary<string, List<string>> Options)> on)
    {
        var root = Root;
        return Task.Run(() => root == null ? [] : Library.Wardrobe.Files(on.Select(pair =>
        {
            stop.Token.ThrowIfCancellationRequested();
            var folder = Path.Combine(root, pair.Key);
            try { return ModData.Load(folder) is { } mod ? new WornMod(mod, folder, pair.Value.Priority, pair.Value.Options) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                log.Debug($"Skipped {pair.Key}: {e.Message}");
                return null;
            }
        }).OfType<WornMod>()), stop.Token);
    }

    /// <summary>A file's SHA1 as the sync plugins name theirs; null when it can't be read.</summary>
    public static string? Hash(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA1.HashData(stream));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// What Penumbra's mod list says about these mods, for those in a partner folder. The lookups end on the framework thread, and so does this:
    /// only a tick's delay puts the next batch in another frame, and the caller has to leave that thread itself.
    /// </summary>
    private async Task<Dictionary<string, PeopleHint>> Hints(IEnumerable<string> folders, string names)
    {
        var hints = new Dictionary<string, PeopleHint>(StringComparer.OrdinalIgnoreCase);
        foreach (var some in folders.Chunk(Batch))
            foreach (var (folder, place) in await framework.RunOnTick(() => penumbra.Places(some), delayTicks: 1, cancellationToken: stop.Token).WaitAsync(stop.Token).ConfigureAwait(false))
                if (PeopleHint.Of(place, names) is { } hint)
                    hints[folder] = hint;
        return hints;
    }

    /// <summary>What a PAP moves, for telling whether two are the same; null when it can't be read.</summary>
    private static string? Motion(string file)
    {
        try { return Havok.Motion(File.ReadAllBytes(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
    }

    private async Task Scan(string root, string folders, int mine)
    {
        var read = new Dictionary<string, ModData>(StringComparer.OrdinalIgnoreCase);
        var found = new List<PairAnimation>();
        var bones = Race.All.ToDictionary(race => AnimPaths.Skeleton(race.Code), _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            stop.Token.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(Path.Combine(folder, "meta.json")) || ModData.Load(folder) is not { } mod)
                    continue;
                foreach (var option in mod.Groups.SelectMany(group => group.Options.Concat(group.Containers)).Append(mod.Default))
                    foreach (var (path, files) in bones)
                        if (option.Files.TryGetValue(path, out var file))
                            files.Add(Path.Combine(folder, file));
                if (mod.Groups.SelectMany(group => group.Options.Concat(group.Containers)).Append(mod.Default).Any(option => option.Files.Keys.Any(path => AnimPaths.Parse(path) != null)))
                    read[mod.Folder] = mod;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                log.Debug($"Skipped {Path.GetFileName(folder)}: {e.Message}");
            }
        }
        var known = await Hints(read.Keys, folders).ConfigureAwait(false);
        // Off the framework thread again: this reads files for seconds.
        await Task.Run(() =>
        {
            foreach (var mod in read.Values)
            {
                stop.Token.ThrowIfCancellationRequested();
                try { found.AddRange(RoleGuess.Find(mod, known.GetValueOrDefault(mod.Folder), file => Motion(Path.Combine(root, mod.Folder, file)))); }
                catch (Exception e) { log.Warning(e, $"Skipped {mod.Folder}."); }
            }
            RoleGuess.Match(found);
        }, stop.Token).ConfigureAwait(false);
        await framework.RunOnFrameworkThread(() =>
        {
            if (mine != generation || stop.IsCancellationRequested)
                return;
            mods = read;
            hints = known;
            skeletons = bones;
            sizes = null;
            log.Information($"Found {found.Count} animations in {read.Count} mods.");
            Scanned?.Invoke(found);
        }).WaitAsync(stop.Token).ConfigureAwait(false);
    }

    private static Dictionary<long, List<string>> Sizes(string root, Dictionary<string, ModData> mods)
    {
        var sizes = new Dictionary<long, List<string>>();
        foreach (var mod in mods.Values)
            foreach (var file in mod.Groups.SelectMany(group => group.Kind == GroupKind.Combining ? group.Containers : group.Options).Append(mod.Default)
                         .SelectMany(option => option.Files.Where(entry => AnimPaths.Parse(entry.Key) != null).Select(entry => entry.Value)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(Path.Combine(root, mod.Folder, file));
                if (!info.Exists)
                    continue;
                if (!sizes.TryGetValue(info.Length, out var list))
                    sizes[info.Length] = list = [];
                list.Add(info.FullName);
            }
        return sizes;
    }

    public void Dispose() => stop.Cancel();
}
