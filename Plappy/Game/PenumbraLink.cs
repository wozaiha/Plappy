using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Penumbra.Api.Enums;
using Penumbra.Api.Helpers;
using Penumbra.Api.IpcSubscribers;
using Plappy.Library;

namespace Plappy.Game;

/// <summary>
/// What Plappy asks of Penumbra. Files go on only as temporary mods, which live in Penumbra's memory: the user's collections and mod settings
/// are never written. Without Penumbra every call answers as if nothing is there. Framework thread only.
/// </summary>
internal sealed class PenumbraLink : IDisposable
{
    private const int BreakingVersion = 5;
    private const string Identity = "Plappy";
    /// <summary>Over the user's own mods, whose priorities are rarely past two digits.</summary>
    private const int Priority = 9999;
    private const int FirstGPose = 200;

    private readonly IPluginLog log;
    private readonly ApiVersion version;
    private readonly GetModDirectory modDirectory;
    private readonly GetModPath modPath;
    private readonly GetCollections collections;
    private readonly GetCollectionForObject collectionForObject;
    private readonly GetCurrentModSettings modSettings;
    private readonly GetAllModSettings allSettings;
    private readonly ResolveGameObjectPath resolve;
    private readonly ResolvePlayerPath resolvePlayer;
    private readonly AddTemporaryMod addMod;
    private readonly RemoveTemporaryMod removeMod;
    private readonly CreateTemporaryCollection createCollection;
    private readonly AssignTemporaryCollection assignCollection;
    private readonly DeleteTemporaryCollection deleteCollection;
    private readonly RedrawObject redraw;
    private readonly GetGameObjectResourcePaths resources;
    private readonly GetMetaManipulations manipulations;
    private readonly SetCutsceneParentIndex setParent;
    private readonly GetCutsceneParentIndex getParent;
    private readonly List<IDisposable> events = [];

    public PenumbraLink(IDalamudPluginInterface pi, IPluginLog log)
    {
        this.log = log;
        version = new ApiVersion(pi);
        modDirectory = new GetModDirectory(pi);
        modPath = new GetModPath(pi);
        collections = new GetCollections(pi);
        collectionForObject = new GetCollectionForObject(pi);
        modSettings = new GetCurrentModSettings(pi);
        allSettings = new GetAllModSettings(pi);
        resolve = new ResolveGameObjectPath(pi);
        resolvePlayer = new ResolvePlayerPath(pi);
        addMod = new AddTemporaryMod(pi);
        removeMod = new RemoveTemporaryMod(pi);
        createCollection = new CreateTemporaryCollection(pi);
        assignCollection = new AssignTemporaryCollection(pi);
        deleteCollection = new DeleteTemporaryCollection(pi);
        redraw = new RedrawObject(pi);
        resources = new GetGameObjectResourcePaths(pi);
        manipulations = new GetMetaManipulations(pi);
        setParent = new SetCutsceneParentIndex(pi);
        getParent = new GetCutsceneParentIndex(pi);
        events.Add(Initialized.Subscriber(pi, () => { Ready = Ask(); LibraryChanged?.Invoke(); }));
        events.Add(Disposed.Subscriber(pi, () => Ready = false));
        events.Add(ModAdded.Subscriber(pi, _ => LibraryChanged?.Invoke()));
        events.Add(ModDeleted.Subscriber(pi, _ => LibraryChanged?.Invoke()));
        events.Add(ModMoved.Subscriber(pi, (from, to) =>
        {
            FolderRenamed?.Invoke(from, to);
            LibraryChanged?.Invoke();
        }));
        events.Add(ModDirectoryChanged.Subscriber(pi, (_, _) => LibraryChanged?.Invoke()));
        Ready = Ask();
    }

    /// <summary>Whether Penumbra runs with the API version this was written for.</summary>
    public bool Ready { get; private set; }

    /// <summary>A mod came, went or moved. Any thread.</summary>
    public event Action? LibraryChanged;

    /// <summary>A mod's folder has another name now: the old one, then the new. Any thread.</summary>
    public event Action<string, string>? FolderRenamed;

    /// <summary>The mod folder, or null without Penumbra.</summary>
    public string? Root => Call(() => modDirectory.Invoke() is { Length: > 0 } root ? root : null, null, "read the mod folder");

    /// <summary>Where these mods are in Penumbra's mod list, by folder on disk: <c>Animations/Sex/2P/A mod</c>.</summary>
    public Dictionary<string, string> Places(IEnumerable<string> mods) => Call(() =>
    {
        var places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
            if (modPath.Invoke(mod) is (PenumbraApiEc.Success, var place, _, _))
                places[mod] = place;
        return places;
    }, [], "read where the mods are");

    /// <summary>The user's own collections, by name.</summary>
    public List<(Guid Id, string Name)> Collections() =>
        Call(() => collections.Invoke().Select(pair => (pair.Key, pair.Value)).OrderBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase).ToList(), [], "list the collections");

    /// <summary>The collection an actor's files come from.</summary>
    public Guid? CollectionOf(int index) =>
        Call(() => collectionForObject.Invoke(index) is { ObjectValid: true } found ? found.EffectiveCollection.Id : (Guid?)null, null, "read an actor's collection");

    /// <summary>The options a collection has on in a mod, by group; null when the mod is off there.</summary>
    public IReadOnlyDictionary<string, List<string>>? Options(Guid collection, string mod) => Call(() =>
    {
        var (code, settings) = modSettings.Invoke(collection, mod, string.Empty, false);
        return code == PenumbraApiEc.Success && settings is { Item1: true } on ? on.Item3 : null;
    }, null, "read a mod's options");

    /// <summary>The mods that are on in a collection, by folder, with their priority and options.</summary>
    public IReadOnlyDictionary<string, (int Priority, Dictionary<string, List<string>> Options)> Enabled(Guid collection) => Call(() =>
        (allSettings.Invoke(collection, false, false, 0).Item2 ?? []).Where(pair => pair.Value.Item1).ToDictionary(pair => pair.Key, pair => (pair.Value.Item2, pair.Value.Item3)), [], "list a collection's mods");

    /// <summary>What the actor loads for a game path: a file on disk (with backslashes, as Windows writes them), or a game path.</summary>
    public string Resolve(string path, int index) => Call(() => Tidy(resolve.Invoke(path, index)), path, "resolve a path");

    public string ResolvePlayer(string path) => Call(() => Tidy(resolvePlayer.Invoke(path)), path, "resolve a path");

    public static bool SameFile(string a, string b) => string.Equals(Tidy(a), Tidy(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Puts files over a collection's own, in place of the ones set under the same tag before.</summary>
    public bool Put(Guid collection, string tag, IReadOnlyDictionary<string, string> files) =>
        Did(() => addMod.Invoke($"{Identity} {tag}", collection, new Dictionary<string, string>(files), string.Empty, Priority), "put files on an actor");

    public void Take(Guid collection, string tag) => Did(() => removeMod.Invoke($"{Identity} {tag}", collection, Priority), "take files off an actor");

    /// <summary>
    /// A collection of Plappy's own, in memory only, given to an actor that can't share the one it has: it holds the files the actor is drawn
    /// with now, so they look the same.
    /// </summary>
    /// <param name="untie">
    /// For a GPose actor that isn't you: Penumbra takes it for the one it was copied from, who would get the collection too. Tied to itself, it
    /// is someone of its own.
    /// </param>
    /// <param name="wardrobe">More files for it, under those they are drawn with, together with what your mods change besides files.</param>
    public Guid? CopyOf(int index, string name, bool untie, IReadOnlyDictionary<string, string>? wardrobe = null) => Call(() =>
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (file, paths) in resources.Invoke((ushort)index)[0] ?? [])
            if (Path.IsPathRooted(file))
                foreach (var path in paths)
                    files[path] = file;
        var changes = manipulations.Invoke(index);
        if (untie && index >= FirstGPose)
            setParent.Invoke(index, index);
        if (createCollection.Invoke(Identity, name, out var id) != PenumbraApiEc.Success)
            return (Guid?)null;
        if (wardrobe != null)
            addMod.Invoke($"{Identity} wardrobe", id, new Dictionary<string, string>(wardrobe), manipulations.Invoke(0), Priority - 2);
        if (addMod.Invoke($"{Identity} look", id, files, changes, Priority - 1) is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged &&
            assignCollection.Invoke(id, index, true) == PenumbraApiEc.Success)
            return id;
        deleteCollection.Invoke(id);
        return null;
    }, null, "make a temporary collection");

    /// <summary>The world actor a GPose actor was copied from; -1 for none.</summary>
    public int ParentOf(int index) => Call(() => getParent.Invoke(index), -1, "read an actor's source");

    /// <summary>Makes a spawned GPose actor use another actor's collection.</summary>
    public void SetParent(int index, int parent) => Did(() => setParent.Invoke(index, parent), "tie an actor to its source");

    public void Delete(Guid collection) => Did(() => deleteCollection.Invoke(collection), "delete a temporary collection");

    public void Redraw(int index) => Call(() => { redraw.Invoke(index, RedrawType.Redraw); return true; }, false, "redraw an actor");

    private bool Ask()
    {
        try { return version.Invoke().Breaking == BreakingVersion; }
        catch (IpcNotReadyError) { return false; }
        catch (Exception e)
        {
            log.Warning(e, "Could not ask Penumbra for its version.");
            return false;
        }
    }

    private bool Did(Func<PenumbraApiEc> call, string what)
    {
        var code = Call(call, PenumbraApiEc.UnknownError, what);
        if (code is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged)
            return true;
        log.Debug($"Could not {what}: {code}.");
        return false;
    }

    private T Call<T>(Func<T> call, T without, string what)
    {
        if (!Ready)
            return without;
        try { return call(); }
        catch (IpcNotReadyError)
        {
            Ready = false;
            return without;
        }
        catch (Exception e)
        {
            log.Warning(e, $"Could not {what} in Penumbra.");
            return without;
        }
    }

    // Penumbra answers a file swap with backslashes and a file with either.
    private static string Tidy(string path) => Path.IsPathRooted(path) ? path.Replace('/', '\\') : path.Replace('\\', '/');

    public void Dispose()
    {
        foreach (var subscription in events)
            subscription.Dispose();
    }
}
