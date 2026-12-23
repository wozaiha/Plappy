using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using LinkUi;
using Plappy.Game;
using Plappy.Library;
using Plappy.Sync;

namespace Plappy.Windows;

/// <summary>The tiles: a picture or a moving wireframe, the name, a star, and a menu on right-click.</summary>
internal sealed partial class LibraryWindow
{
    // One colour a role, in the wireframes and beside the roles.
    private static readonly Vector4[] RoleColours =
        [new(.98f, .55f, .66f, 1), new(.48f, .74f, .99f, 1), new(.62f, .87f, .55f, 1), new(.98f, .80f, .45f, 1), new(.78f, .62f, .98f, 1), new(.50f, .88f, .84f, 1)];

    private void DrawGrid()
    {
        var scale = Theme.Current.Metrics.Scale;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var wanted = config.Tile * scale;
        var width = ImGui.GetContentRegionAvail().X;
        var columns = Math.Max(1, (int)((width + gap) / (wanted + gap)));
        var side = MathF.Floor((width - gap * (columns - 1)) / columns);
        var size = new Vector2(side, side + ImGui.GetTextLineHeight() * 2 + 10 * scale);
        // Ctrl and the wheel size the tiles, as in the pose library.
        if (ImGui.IsWindowHovered() && ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0)
        {
            config.Tile = Math.Clamp(config.Tile + ImGui.GetIO().MouseWheel * 15, Configuration.MinTile, Configuration.MaxTile);
            saveConfig();
        }
        var rows = (shown.Count + columns - 1) / columns;
        var step = size.Y + ImGui.GetStyle().ItemSpacing.Y;
        var first = Math.Max(0, (int)(ImGui.GetScrollY() / step));
        var last = Math.Min(rows, first + (int)(ImGui.GetWindowHeight() / step) + 2);
        // Only the rows on screen are drawn, so only their previews are made.
        if (first > 0)
            ImGui.Dummy(new Vector2(1, first * step - ImGui.GetStyle().ItemSpacing.Y));
        for (var row = first; row < last; row++)
            for (var column = 0; column < columns && row * columns + column < shown.Count; column++)
            {
                if (column > 0)
                    ImGui.SameLine();
                DrawTile(shown[row * columns + column], size, side);
            }
        if (last < rows)
            ImGui.Dummy(new Vector2(1, (rows - last) * step - ImGui.GetStyle().ItemSpacing.Y));
    }

    private void DrawTile(PairAnimation animation, Vector2 size, float side)
    {
        var palette = Theme.Current.Palette;
        var scale = Theme.Current.Metrics.Scale;
        var rounding = Theme.Current.Metrics.FrameRounding;
        ImGui.PushID(animation.Id);
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##tile", size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var mine = library.Note(animation.Id);
        var selected = picked == animation.Id;
        draw.AddRectFilled(min, min + size, ImGui.GetColorU32(selected ? palette.Selection : hovered ? palette.ControlHovered : palette.Panel), rounding);
        if (director.PlayingId == animation.Id)
            draw.AddRect(min, min + size, ImGui.GetColorU32(palette.Accent), rounding, ImDrawFlags.None, 2 * scale);

        var pad = 4 * scale;
        DrawPreview(animation, min + new Vector2(pad), side - 2 * pad, hovered);

        draw.PushClipRect(min, min + size - new Vector2(pad, 0), true);
        var text = min + new Vector2(pad + 2 * scale, side + 2 * scale);
        draw.AddText(text, ImGui.GetColorU32(palette.Text), animation.Name);
        draw.AddText(text + new Vector2(0, ImGui.GetTextLineHeight()), ImGui.GetColorU32(palette.Muted), Keys(animation));
        draw.PopClipRect();

        // The star answers clicks itself, so it doesn't also pick the tile.
        var starSize = new Vector2(ImGui.GetFrameHeight());
        var starMin = min + new Vector2(size.X - starSize.X - pad, pad);
        var overStar = hovered && ImGui.IsMouseHoveringRect(starMin, starMin + starSize);
        if (hovered || mine?.Favourite == true)
            Glyph(draw, FontAwesomeIcon.Star, starMin, starSize, mine?.Favourite == true ? palette.Warning : palette.Text with { W = overStar ? 1 : .45f });
        if (animation.Roles.Count < 2)
            Glyph(draw, FontAwesomeIcon.UserPlus, min + new Vector2(pad), starSize, palette.Warning);

        if (clicked && overStar)
            Save(() => library.Edit(animation.Id, note => note.Favourite = !note.Favourite));
        else if (clicked)
            Pick(selected ? null : animation);
        if (hovered && !overStar)
            ImGui.SetTooltip(animation.Roles.Count < 2 && animation.Paired ? $"{animation.Name}\nOnly one side was found. Add the partner's under Edit." : animation.Name);
        if (ImGui.BeginPopupContextItem("##tile-menu"))
        {
            DrawMenu(animation, mine);
            ImGui.EndPopup();
        }
        ImGui.PopID();
    }

    private static string Keys(PairAnimation animation) => string.Join(" + ", animation.Roles.Select(role => AnimPaths.Label(role.Key)).Distinct());

    private void DrawMenu(PairAnimation animation, AnimationNote? mine)
    {
        if (ImGui.MenuItem(mine?.Favourite == true ? "Remove from favorites" : "Add to favorites"))
            Save(() => library.Edit(animation.Id, note => note.Favourite = !note.Favourite));
        if (ImGui.BeginMenu("Categories", library.Categories.Count > 0))
        {
            foreach (var each in library.Categories)
            {
                var on = mine?.Categories.Contains(each.Id) == true;
                if (ImGui.MenuItem($"{each.Name}##{each.Id}", string.Empty, on))
                    Save(() => library.Edit(animation.Id, note =>
                    {
                        if (!note.Categories.Remove(each.Id))
                            note.Categories.Add(each.Id);
                    }));
            }
            ImGui.EndMenu();
        }
        ImGui.Separator();
        DrawPictureMenu(animation, mine);
        ImGui.Separator();
        if (ImGui.MenuItem(mine?.Hidden == true ? "Show again" : "Hide"))
            Save(() => library.Edit(animation.Id, note => note.Hidden = !note.Hidden));
    }

    private void DrawPictureMenu(PairAnimation animation, AnimationNote? mine)
    {
        if (ImGui.MenuItem("Use a picture file"))
            dialogs.OpenFileDialog("Pick a preview picture", "Pictures{.png,.jpg,.jpeg}", (ok, file) =>
            {
                if (!ok)
                    return;
                var (name, problem) = pictures.Import(file);
                note = problem ?? string.Empty;
                if (name != null)
                    SetPicture(animation.Id, name);
            });
        if (ImGui.MenuItem("Take a picture in GPose", string.Empty, false, inGPose() && !job.Running && !director.Active && animation.Roles.Count > 1))
            note = job.Start([animation.Id]) ?? string.Empty;
        if (mine?.Picture != null && ImGui.MenuItem("Back to the wireframe"))
            SetPicture(animation.Id, null);
    }

    private void SetPicture(string id, string? name)
    {
        var old = library.Note(id)?.Picture;
        Save(() => library.Edit(id, note => note.Picture = name));
        if (old != null)
            pictures.Delete(old);
    }

    /// <summary>The user's picture, else the animation's wireframe.</summary>
    private void DrawPreview(PairAnimation animation, Vector2 at, float side, bool move)
    {
        var draw = ImGui.GetWindowDrawList();
        var palette = Theme.Current.Palette;
        var rounding = Theme.Current.Metrics.FrameRounding;
        draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(palette.Window), rounding);
        if (library.Note(animation.Id)?.Picture is { } name)
        {
            if (pictures.Get(name) is not { } wrap)
                return;
            var fit = side / Math.Max(wrap.Width, wrap.Height);
            var picture = new Vector2(wrap.Width, wrap.Height) * fit;
            var corner = at + (new Vector2(side) - picture) / 2;
            draw.AddImageRounded(wrap.Handle, corner, corner + picture, Vector2.Zero, Vector2.One, uint.MaxValue, rounding);
            return;
        }
        if (wires.Get(animation) is not { } wire)
        {
            Glyph(draw, FontAwesomeIcon.HourglassHalf, at, new Vector2(side), palette.Hint);
            return;
        }
        if (wire.Problem.Length > 0)
        {
            Glyph(draw, FontAwesomeIcon.QuestionCircle, at, new Vector2(side), palette.Hint);
            return;
        }
        var time = move || config.MoveWires ? (float)ImGui.GetTime() : wire.Actors.Max(actor => actor.Clip.Duration) * .35f;
        DrawWire(wire, at, side, time);
    }

    private static void DrawWire(Wire wire, Vector2 at, float side, float time)
    {
        var draw = ImGui.GetWindowDrawList();
        var thick = Math.Max(1.5f, side / 70);
        for (var i = 0; i < wire.Actors.Count; i++)
        {
            var actor = wire.Actors[i];
            var colour = ImGui.GetColorU32(RoleColours[i % RoleColours.Length]);
            foreach (var (from, to) in WireClip.Lines)
                draw.AddLine(at + WireView.Point(actor, from, time, WireMaker.Yaw, wire.Fit) * side, at + WireView.Point(actor, to, time, WireMaker.Yaw, wire.Fit) * side, colour, thick);
            var head = WireView.Point(actor, WireClip.Head, time, WireMaker.Yaw, wire.Fit) * side;
            draw.AddCircleFilled(at + head - new Vector2(0, .05f / wire.Fit.Side * side), .1f / wire.Fit.Side * side, colour);
        }
    }

    private static void Glyph(ImDrawListPtr draw, FontAwesomeIcon icon, Vector2 at, Vector2 size, Vector4 colour)
    {
        using (Fonts.Icons())
        {
            var text = icon.ToIconString();
            draw.AddText(at + (size - ImGui.CalcTextSize(text)) / 2, ImGui.GetColorU32(colour), text);
        }
    }
}
