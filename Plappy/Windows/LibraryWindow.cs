using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using LinkUi;
using Plappy.Game;
using Plappy.Library;

namespace Plappy.Windows;

/// <summary>
/// The library: categories on the left, the animations as tiles, and the picked one's roles, partners and play buttons on the right.
/// </summary>
internal sealed partial class LibraryWindow : ToolWindow
{
    private const string KofiUrl = "https://ko-fi.com/luci_xiv", DiscordUrl = "https://discord.gg/w5vzsPXsE7";

    private readonly Configuration config;
    private readonly Action saveConfig;
    private readonly LibraryStore library;
    private readonly ModLibrary mods;
    private readonly Director director;
    private readonly SlappyLink slappy;
    private readonly PenumbraLink penumbra;
    private readonly WireMaker wires;
    private readonly Pictures pictures;
    private readonly PictureJob job;
    private readonly Func<bool> inGPose;
    private readonly Action openPosition;
    private readonly FileDialogManager dialogs = new();

    private LibraryView view = LibraryView.Pairs;
    private string? category;
    private string search = string.Empty;
    private int people;
    private List<PairAnimation> shown = [];
    private (int, LibraryView, string?, string, int) shownFor = (-1, default, null, string.Empty, 0);
    private string? picked;
    private string newCategory = string.Empty;
    private string? renaming;
    private string renameTo = string.Empty;
    private string note = string.Empty;

    public LibraryWindow(Configuration config, Action saveConfig, SettingsWindow settings, PositionWindow position, ChangelogWindow changelog, LibraryStore library, ModLibrary mods, Director director,
        SlappyLink slappy, PenumbraLink penumbra, WireMaker wires, Pictures pictures, PictureJob job, Func<bool> inGPose, IPluginLog log) : base("Plappy###plappy-library")
    {
        (this.config, this.saveConfig, this.library, this.mods, this.director, this.slappy, this.penumbra) = (config, saveConfig, library, mods, director, slappy, penumbra);
        (this.wires, this.pictures, this.job, this.inGPose, openPosition) = (wires, pictures, job, inGPose, position.Toggle);
        Size = new Vector2(980, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
        // The same four in the same order as in the author's other plugins.
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.Heart, "♥ Support me on Ko-fi", () => OpenPage(KofiUrl)));
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.Comments, "Join the Discord", () => OpenPage(DiscordUrl)));
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.BookBookmark, "View changelog", changelog.Toggle, () => changelog.IsOpen));
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.Cog, "Settings", settings.Toggle, () => settings.IsOpen));

        void OpenPage(string url)
        {
            try { Util.OpenLink(url); }
            catch (Exception e) { log.Error(e, $"Could not open {url}."); }
        }
    }

    public override void OnOpen() => mods.Recheck();

    protected override void DrawContent()
    {
        dialogs.Draw();
        if (library.Problem is { } broken)
            Ui.Banner("library-problem", Severity.Warning, broken);
        if (!penumbra.Ready)
        {
            Ui.EmptyState(FontAwesomeIcon.Plug, "Penumbra isn't running", "Plappy finds and plays the animations of your Penumbra mods.");
            return;
        }
        DrawPlaying();
        var scale = Theme.Current.Metrics.Scale;
        var height = ImGui.GetContentRegionAvail().Y;
        var sidebar = config.Sidebar * scale;
        if (ImGui.BeginChild("##plappy-sidebar", new Vector2(sidebar, height)))
            DrawSidebar();
        ImGui.EndChild();
        ImGui.SameLine(0, 0);
        if (Ui.Splitter("##plappy-split", ref sidebar, 130 * scale, 320 * scale, height))
        {
            config.Sidebar = sidebar / scale;
            saveConfig();
        }
        else
            config.Sidebar = sidebar / scale;
        ImGui.SameLine(0, 0);

        var animation = draft ?? (picked == null ? null : library.Find(picked));
        var wide = config.Details * scale;
        var panel = animation == null ? 0 : wide + Theme.Current.Metrics.SplitterHit;
        if (ImGui.BeginChild("##plappy-middle", new Vector2(Math.Max(120 * scale, ImGui.GetContentRegionAvail().X - panel), height)))
            DrawMiddle();
        ImGui.EndChild();
        if (animation == null)
            return;
        ImGui.SameLine(0, 0);
        var resized = Ui.Splitter("##plappy-details-split", ref wide, 240 * scale, 520 * scale, height, invert: true);
        config.Details = wide / scale;
        if (resized)
            saveConfig();
        ImGui.SameLine(0, 0);
        if (ImGui.BeginChild("##plappy-details", new Vector2(0, height)))
            DrawDetails(animation);
        ImGui.EndChild();
    }

    /// <summary>What plays now, with Stop, or how the last one ended.</summary>
    private void DrawPlaying()
    {
        if (job.Running)
        {
            Ui.Spinner();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"Taking pictures: {job.Done} of {job.Total}");
            ImGui.SameLine();
            if (ImGui.Button("Stop##job"))
                job.Stop();
            ImGui.Separator();
            return;
        }
        if (director.Active)
        {
            if (Ui.DangerButton("Stop##playing"))
            {
                director.Stop();
                return;
            }
            ImGui.SameLine();
            if (!inGPose())
            {
                if (Ui.IconTextButton(FontAwesomeIcon.ArrowsAlt, "Move"))
                    openPosition();
                Ui.Tooltip("Move and turn your character, and keep it with this animation.");
                ImGui.SameLine();
            }
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(director.Title ?? string.Empty);
            if (director.Status.Length > 0)
            {
                ImGui.SameLine();
                Ui.Muted(director.Status);
            }
            ImGui.Separator();
        }
        else if (director is { Status.Length: > 0, StatusIsProblem: true })
            Ui.Banner("play-problem", Severity.Warning, director.Status);
    }

    private void DrawSidebar()
    {
        Entry("Partner animations", FontAwesomeIcon.UserFriends, LibraryView.Pairs);
        Entry("Favorites", FontAwesomeIcon.Star, LibraryView.Favourites);
        Entry("No category", FontAwesomeIcon.Inbox, LibraryView.Uncategorized);
        Entry("Other animations", FontAwesomeIcon.User, LibraryView.Others);
        Ui.Tooltip("Idles and emotes that don't look like partner animations. Pair two of them yourself with New.");
        if (view == LibraryView.Hidden || library.View(LibraryView.Hidden, null, string.Empty).Count > 0)
            Entry("Hidden", FontAwesomeIcon.EyeSlash, LibraryView.Hidden);
        ImGui.Spacing();
        Ui.SectionHeader("Categories");
        foreach (var each in library.Categories.ToList())
        {
            if (renaming == each.Id)
            {
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputText("##rename", ref renameTo, 60, ImGuiInputTextFlags.EnterReturnsTrue) || ImGui.IsItemDeactivated())
                {
                    if (renameTo.Trim().Length > 0)
                        library.RenameCategory(each.Id, renameTo);
                    library.Save();
                    renaming = null;
                }
                continue;
            }
            Entry($"{each.Name}##{each.Id}", FontAwesomeIcon.Folder, LibraryView.Category, each.Id);
            if (!ImGui.BeginPopupContextItem($"##category-{each.Id}"))
                continue;
            if (ImGui.MenuItem("Rename"))
                (renaming, renameTo) = (each.Id, each.Name);
            if (ImGui.MenuItem("Move up"))
                Save(() => library.MoveCategory(each.Id, -1));
            if (ImGui.MenuItem("Move down"))
                Save(() => library.MoveCategory(each.Id, 1));
            if (ImGui.MenuItem("Delete"))
            {
                Save(() => library.RemoveCategory(each.Id));
                if (category == each.Id)
                    (view, category) = (LibraryView.Pairs, null);
            }
            Ui.Tooltip("Its animations stay in the library.");
            ImGui.EndPopup();
        }
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##new-category", "New category", ref newCategory, 60, ImGuiInputTextFlags.EnterReturnsTrue) && newCategory.Trim().Length > 0)
        {
            Save(() => library.AddCategory(newCategory));
            newCategory = string.Empty;
        }
    }

    private void Entry(string label, FontAwesomeIcon icon, LibraryView to, string? of = null)
    {
        var on = view == to && category == of;
        var start = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        if (ImGui.Selectable($"##{label}", on, ImGuiSelectableFlags.None, new Vector2(0, height)))
            (view, category) = (to, of);
        var draw = ImGui.GetWindowDrawList();
        var palette = Theme.Current.Palette;
        var pad = 6 * Theme.Current.Metrics.Scale;
        using (Fonts.Icons())
            draw.AddText(start + new Vector2(pad, (height - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(on ? palette.SelectionText : palette.Muted), icon.ToIconString());
        draw.AddText(start + new Vector2(pad * 2 + ImGui.GetFontSize() * 1.3f, (height - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(on ? palette.SelectionText : palette.Text),
            label.Split("##")[0]);
    }

    private void DrawMiddle()
    {
        var scale = Theme.Current.Metrics.Scale;
        if (shownFor != (library.Revision, view, category, search, people))
        {
            shown = library.View(view, category, search, people);
            shownFor = (library.Revision, view, category, search, people);
        }
        for (var count = 2; count <= 4; count++)
        {
            var on = people == count;
            if (Ui.ToggleButton(count == 4 ? "4+##people" : $"{count}##people", ref on))
                people = on ? count : 0;
            Ui.Tooltip(count == 4 ? "Only animations for four or more" : $"Only animations for {count} people");
            ImGui.SameLine(0, 2 * scale);
        }
        ImGui.SameLine();
        if (Ui.IconButton("new", FontAwesomeIcon.Plus, "New: put together an animation from any two mods"))
            StartNew();
        ImGui.SameLine();
        if (Ui.IconButton("pictures", FontAwesomeIcon.Camera, inGPose()
                ? "Take a picture of every animation shown that has none"
                : "Take preview pictures: enter GPose first and point the camera at your character", inGPose() && !job.Running && !director.Active))
            note = job.Start(shown.Where(each => each.Roles.Count > 1 && library.Note(each.Id)?.Picture == null).Select(each => each.Id)) ?? string.Empty;
        ImGui.SameLine();
        if (Ui.IconButton("move", FontAwesomeIcon.ArrowsAlt, "Move your character"))
            openPosition();
        ImGui.SameLine();
        if (Ui.IconButton("refresh", FontAwesomeIcon.Sync, "Look through your mods again"))
            mods.Changed();
        ImGui.SameLine();
        Ui.SearchBox("##plappy-search", ref search, $"Search {shown.Count} animations");
        if (note.Length > 0)
            Ui.HintWrapped(note);
        else if (!job.Running && job.Message.Length > 0)
        {
            Ui.Hint(job.Message);
            if (job.Skipped.Count > 0)
                Ui.Tooltip(string.Join('\n', job.Skipped.Take(20).Select(skip => $"{skip.Name}: {skip.Why}")));
        }

        if (ImGui.BeginChild("##plappy-grid", Vector2.Zero))
        {
            if (shown.Count == 0)
                DrawEmpty();
            else
                DrawGrid();
        }
        ImGui.EndChild();
    }

    private void DrawEmpty()
    {
        if (mods.Scanning)
            Ui.EmptyState(FontAwesomeIcon.Search, "Looking through your mods");
        else if (search.Length > 0 || people > 0)
            Ui.EmptyState(FontAwesomeIcon.Search, "Nothing matches");
        else
            switch (view)
            {
                case LibraryView.Favourites:
                    Ui.EmptyState(FontAwesomeIcon.Star, "No favorites yet", "Click the star on a tile.");
                    break;
                case LibraryView.Category:
                    Ui.EmptyState(FontAwesomeIcon.Folder, "Nothing in this category yet", "Right-click a tile to add it here.");
                    break;
                default:
                    Ui.EmptyState(FontAwesomeIcon.UserFriends, "No partner animations found", mods.Problem ?? "Install an animation mod in Penumbra, then look again with the button at the top.");
                    break;
            }
    }

    private void Save(Action change)
    {
        change();
        library.Save();
    }
}
