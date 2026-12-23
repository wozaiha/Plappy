using System.Text.Json;
using Plappy.Sync;

namespace Plappy.Library;

/// <summary>A category the user made; animations name it by its id, so a rename keeps them.</summary>
internal sealed class Category
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

/// <summary>What the user set on one animation.</summary>
internal sealed class AnimationNote
{
    public bool Favourite { get; set; }
    public List<string> Categories { get; set; } = [];

    /// <summary>The picture's file name in the pictures folder; null to show the wireframe.</summary>
    public string? Picture { get; set; }

    /// <summary>The animation as the user edited or made it, over whatever the scan finds.</summary>
    public PairAnimation? Custom { get; set; }

    public bool Hidden { get; set; }

    /// <summary>
    /// By role, where you are moved to when you play it alone or start it: from where you stand, the height without that of your shoes.
    /// </summary>
    public Dictionary<int, Placement> Offsets { get; set; } = [];

    /// <summary>By role, where you stand when someone else starts it: from the first role's spot, in place of what the animation says.</summary>
    public Dictionary<int, Placement> Spots { get; set; } = [];

    public bool Empty => !Favourite && Categories.Count == 0 && Picture == null && Custom == null && !Hidden && Offsets.Count == 0 && Spots.Count == 0;

    /// <summary>The roles were changed: <paramref name="from"/> holds where each was before, -1 for a new one. The saved places go along.</summary>
    public void MoveRoles(IReadOnlyList<int> from)
    {
        (Offsets, Spots) = (Moved(Offsets), Moved(Spots));

        Dictionary<int, Placement> Moved(Dictionary<int, Placement> places) => from.Index().Where(role => places.ContainsKey(role.Item)).ToDictionary(role => role.Index, role => places[role.Item]);
    }
}

/// <summary>The part of the library that is the user's: saved as library.json, never rebuilt.</summary>
internal sealed class LibraryNotes
{
    public int Version { get; set; } = 1;
    public List<Category> Categories { get; set; } = [];
    public Dictionary<string, AnimationNote> Animations { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Which animations the grid shows.</summary>
internal enum LibraryView
{
    Pairs,
    Favourites,
    Category,
    Uncategorized,
    Others,
    Hidden,
}

/// <summary>
/// The animations found in the mods with the user's favourites, categories, pictures and edits over them. Edits are kept for a mod that is
/// gone for now (a moved library, a mod being updated). No game access: the offline tests compile this file. Not thread-safe: the
/// framework thread's.
/// </summary>
internal sealed class LibraryStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    // Before the id of an animation the user made.
    private const string Own = "own|";

    private readonly Dictionary<string, PairAnimation> found = new(StringComparer.OrdinalIgnoreCase);
    private List<PairAnimation>? all;
    private LibraryNotes notes = new();
    private bool unread, unsaved;

    /// <summary>Goes up with every change, so a view can tell when to filter again.</summary>
    public int Revision { get; private set; }

    public IReadOnlyList<Category> Categories => notes.Categories;

    /// <summary>Why the saved file couldn't be read (it is then kept beside the new one, never written over), or written.</summary>
    public string? Problem { get; private set; }

    public void Load()
    {
        (unread, Problem) = (false, null);
        try
        {
            if (!File.Exists(path))
                return;
            notes = JsonSerializer.Deserialize<LibraryNotes>(File.ReadAllText(path), Options) ?? new LibraryNotes();
            notes.Animations = new Dictionary<string, AnimationNote>(notes.Animations, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            notes = new LibraryNotes();
            var kept = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            try
            {
                File.Copy(path, kept, true);
                Problem = $"Your library file couldn't be read. It was kept as {Path.GetFileName(kept)}.";
            }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException)
            {
                unread = true;
                Problem = $"Your library file can't be read now, so nothing is saved until it can: {e.Message}";
            }
        }
        Changed();
    }

    /// <summary>
    /// Writes the file beside the old one, then swaps them, so a crash never leaves half a file. One that couldn't be read at first (another
    /// program had it) is read now, with what was changed since put over it.
    /// </summary>
    public void Save()
    {
        if (unread)
        {
            var since = notes;
            Load();
            foreach (var (id, note) in since.Animations)
                notes.Animations[id] = note;
            notes.Categories.AddRange(since.Categories.Where(category => notes.Categories.TrueForAll(other => other.Id != category.Id)));
            Changed();
            if (unread)
                return;
        }
        // An animation the user made and deleted leaves nothing to put a star or a category on.
        foreach (var id in notes.Animations.Where(pair => pair.Value.Empty || pair.Value.Custom == null && pair.Key.StartsWith(Own, StringComparison.Ordinal)).Select(pair => pair.Key).ToList())
            notes.Animations.Remove(id);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(notes, Options));
            File.Move(temporary, path, true);
            if (unsaved)
                (unsaved, Problem) = (false, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (unsaved, Problem) = (true, $"Your library couldn't be saved. It is tried again with the next change: {e.Message}");
        }
    }

    /// <summary>A mod's folder was renamed: what the user set on its animations goes along, and so do the roles that use it. The caller saves.</summary>
    public void MoveMod(string from, string to)
    {
        foreach (var (id, note) in notes.Animations.ToList())
        {
            foreach (var role in note.Custom?.Roles ?? [])
                if (Same(role.Mod))
                    role.Mod = to;
            // No folder has a | in its name.
            var moved = string.Join('|', id.Split('|').Select(part => Same(part) ? to : part));
            if (moved == id)
                continue;
            notes.Animations.Remove(id);
            notes.Animations[moved] = note;
            if (note.Custom != null)
                note.Custom.Id = moved;
        }
        Changed();

        bool Same(string folder) => string.Equals(folder, from, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Takes a scan's result in place of the last one.</summary>
    public void SetFound(IEnumerable<PairAnimation> animations)
    {
        found.Clear();
        foreach (var animation in animations)
            found[animation.Id] = animation;
        Changed();
    }

    /// <summary>Every animation, the user's version where they have one.</summary>
    public IReadOnlyList<PairAnimation> All => all ??=
    [
        .. found.Values.Select(animation => notes.Animations.GetValueOrDefault(animation.Id)?.Custom ?? animation)
            .Concat(notes.Animations.Where(pair => pair.Value.Custom != null && !found.ContainsKey(pair.Key)).Select(pair => pair.Value.Custom!))
            .OrderBy(animation => animation.Name, StringComparer.CurrentCultureIgnoreCase),
    ];

    public PairAnimation? Find(string id) => notes.Animations.GetValueOrDefault(id)?.Custom ?? found.GetValueOrDefault(id);

    public AnimationNote? Note(string id) => notes.Animations.GetValueOrDefault(id);

    /// <summary>Changes the user's part of an animation; the caller saves.</summary>
    public void Edit(string id, Action<AnimationNote> change)
    {
        if (!notes.Animations.TryGetValue(id, out var note))
            notes.Animations[id] = note = new AnimationNote();
        change(note);
        Changed();
    }

    /// <summary>Keeps <paramref name="animation"/> as the user's own version (or a new animation of theirs).</summary>
    public void Keep(PairAnimation animation)
    {
        if (animation.Id.Length == 0)
            animation.Id = Own + Guid.NewGuid().ToString("N");
        animation.Paired = animation.Roles.Count > 1;
        Edit(animation.Id, note => note.Custom = animation);
    }

    /// <summary>Whether dropping the user's version leaves one found in the mod.</summary>
    public bool WasFound(string id) => found.ContainsKey(id);

    public Category AddCategory(string name)
    {
        var category = new Category { Id = Guid.NewGuid().ToString("N")[..8], Name = name.Trim() };
        notes.Categories.Add(category);
        Changed();
        return category;
    }

    public void RenameCategory(string id, string name)
    {
        if (notes.Categories.Find(category => category.Id == id) is { } category)
            category.Name = name.Trim();
        Changed();
    }

    public void RemoveCategory(string id)
    {
        notes.Categories.RemoveAll(category => category.Id == id);
        foreach (var note in notes.Animations.Values)
            note.Categories.Remove(id);
        Changed();
    }

    public void MoveCategory(string id, int by)
    {
        var from = notes.Categories.FindIndex(category => category.Id == id);
        var to = from + by;
        if (from < 0 || to < 0 || to >= notes.Categories.Count)
            return;
        (notes.Categories[from], notes.Categories[to]) = (notes.Categories[to], notes.Categories[from]);
        Changed();
    }

    /// <summary>The animations a view shows, narrowed to those holding every word of <paramref name="search"/>.</summary>
    public List<PairAnimation> View(LibraryView view, string? category, string search, int people = 0)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. All.Where(animation => In(animation, view, category) && (people == 0 || Math.Min(animation.Roles.Count, 4) == people) && words.All(word => Holds(animation, word)))];
    }

    private bool In(PairAnimation animation, LibraryView view, string? category)
    {
        var note = Note(animation.Id);
        if (note?.Hidden == true)
            return view == LibraryView.Hidden;
        var pair = animation.Paired || note?.Custom != null;
        return view switch
        {
            LibraryView.Pairs => pair,
            LibraryView.Favourites => note?.Favourite == true,
            LibraryView.Category => category != null && note?.Categories.Contains(category) == true,
            LibraryView.Uncategorized => pair && note is not { Categories.Count: > 0 },
            LibraryView.Others => !pair,
            _ => false,
        };
    }

    private static bool Holds(PairAnimation animation, string word)
    {
        return Has(animation.Name) || Has(animation.Source) || Has(animation.Author) || animation.Roles.Any(role => Has(role.Name) || Has(AnimPaths.Label(role.Key)));

        bool Has(string text) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
    }

    private void Changed()
    {
        all = null;
        Revision++;
    }
}
