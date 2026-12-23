using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using LinkUi;
using Plappy.Game;
using Plappy.Library;

namespace Plappy.Windows;

/// <summary>The picked animation: who takes which role, the play buttons, and the editor for what the scan got wrong.</summary>
internal sealed partial class LibraryWindow
{
    private int myRole;
    private string?[] partners = [];
    private PairAnimation? edited;
    // A new animation, in the library only once it is saved.
    private PairAnimation? draft;
    // Where each role of the edited one was before.
    private List<int> rolesFrom = [];
    private string modSearch = string.Empty;

    private void Pick(PairAnimation? animation)
    {
        picked = animation?.Id;
        edited = null;
        draft = null;
        note = string.Empty;
        myRole = 0;
        partners = new string?[animation?.Roles.Count ?? 0];
    }

    private void StartNew()
    {
        Pick(null);
        rolesFrom = [-1, -1];
        edited = draft = new PairAnimation { Name = "New animation", Paired = true, Roles = [new AnimRole { Name = "Role 1" }, new AnimRole { Name = "Role 2" }] };
    }

    private void DrawDetails(PairAnimation animation)
    {
        ImGui.Indent(4 * Theme.Current.Metrics.Scale);
        if (edited != null)
            DrawEditor(animation);
        else
            DrawPlayer(animation);
        ImGui.Unindent(4 * Theme.Current.Metrics.Scale);
    }

    private void DrawPlayer(PairAnimation animation)
    {
        var side = Math.Min(ImGui.GetContentRegionAvail().X, 260 * Theme.Current.Metrics.Scale);
        DrawPreview(animation, ImGui.GetCursorScreenPos(), side, true);
        ImGui.Dummy(new Vector2(side));
        ImGui.TextWrapped(animation.Name);
        if (animation.Author.Length > 0)
            Ui.Muted($"by {animation.Author}");
        ImGui.Spacing();

        if (animation.Roles.Count != partners.Length)
            partners = new string?[animation.Roles.Count];
        myRole = Math.Clamp(myRole, 0, Math.Max(0, animation.Roles.Count - 1));
        // With one person who can take part there is nothing to choose, also when they come after the animation was picked.
        if (partners.Length == 2 && partners[1 - myRole] == null && slappy.Peers.Where(CanPlay).Take(2).ToList() is [var only])
            partners[1 - myRole] = only.Uid;
        Ui.SectionHeader("Roles");
        for (var i = 0; i < animation.Roles.Count; i++)
            DrawRole(animation, i);
        DrawDps(animation);
        DrawSaved(animation);
        ImGui.Spacing();
        DrawPlayButtons(animation);

        ImGui.Spacing();
        Ui.SectionHeader("More");
        if (Ui.IconTextButton(FontAwesomeIcon.Pen, "Edit roles"))
            (edited, rolesFrom) = (animation.Clone(), [.. Enumerable.Range(0, animation.Roles.Count)]);
        ImGui.SameLine();
        if (Ui.IconTextButton(FontAwesomeIcon.Image, "Picture"))
            ImGui.OpenPopup("##picture-menu");
        if (ImGui.BeginPopup("##picture-menu"))
        {
            DrawPictureMenu(animation, library.Note(animation.Id));
            ImGui.EndPopup();
        }
    }

    private void DrawRole(PairAnimation animation, int index)
    {
        var role = animation.Roles[index];
        var scale = Theme.Current.Metrics.Scale;
        ImGui.PushID(index);
        var dot = ImGui.GetCursorScreenPos() + new Vector2(6 * scale, ImGui.GetFrameHeight() / 2);
        ImGui.GetWindowDrawList().AddCircleFilled(dot, 4 * scale, ImGui.GetColorU32(RoleColours[index % RoleColours.Length]));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16 * scale);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(RoleName(role, index));
        ImGui.SameLine();
        Ui.Muted(AnimPaths.Label(role.Key));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16 * scale);
        ImGui.SetNextItemWidth(-1);
        var partner = index == myRole ? null : slappy.Peers.FirstOrDefault(peer => peer.Uid == partners[index]);
        if (ImGui.BeginCombo("##who", index == myRole ? "You" : partner?.Name ?? "Pick a partner"))
        {
            if (ImGui.Selectable("You", index == myRole))
            {
                // Whoever had this role takes the one you leave.
                partners[myRole] = partners[index];
                partners[index] = null;
                myRole = index;
            }
            foreach (var peer in slappy.Peers)
            {
                var why = peer.Denied ? "not allowed" : !peer.Ready ? "no Plappy" : peer.Index < 0 ? "not here" : null;
                using (Ui.Disabled(why != null || index == myRole))
                    if (ImGui.Selectable(why == null ? $"{peer.Name}##{peer.Uid}" : $"{peer.Name} ({why})##{peer.Uid}", partners[index] == peer.Uid))
                        partners[index] = peer.Uid;
            }
            if (slappy.Peers.Count == 0)
                Ui.Hint(slappy.Ready ? "Nobody is connected in Slappy & Grabby." : "Playing with others needs Slappy & Grabby.");
            ImGui.EndCombo();
        }
        ImGui.PopID();
    }

    private static bool CanPlay(Peer? peer) => peer is { Denied: false, Ready: true, Index: >= 0 };

    private static string RoleName(AnimRole role, int index) => role.Name.Length > 0 ? role.Name : $"Role {index + 1}";

    /// <summary>The DPS that will start with the animation, so nobody plays one without knowing.</summary>
    private void DrawDps(PairAnimation animation)
    {
        var links = animation.Dps.Where(link => link.Fits(animation.Roles.Count)).ToList();
        if (links.Count == 0)
            return;
        ImGui.Spacing();
        foreach (var link in links)
        {
            ImGui.TextWrapped($"DPS: {RoleName(animation.Roles[link.Giver], link.Giver)} gives, {RoleName(animation.Roles[link.Receiver], link.Receiver)} receives ({DpsLink.Spots[link.Spot].ToLowerInvariant()})");
            Ui.Tooltip("Starts and ends with the animation. Slappy & Grabby asks your partner by its own DPS permission. Change it with Edit roles.");
        }
        if (inGPose() ? !slappy.DpsOn : !slappy.DpsLive)
            Ui.HintWrapped("It plays without: DPS is off in Slappy & Grabby, or its version is too old.");
    }

    /// <summary>That your role has a saved position, so nobody wonders why they are moved.</summary>
    private void DrawSaved(PairAnimation animation)
    {
        if (library.Note(animation.Id) is not { } kept || !kept.Offsets.ContainsKey(myRole) && !kept.Spots.ContainsKey(myRole))
            return;
        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Your position is saved");
        Ui.Tooltip(kept.Offsets.ContainsKey(myRole)
            ? kept.Spots.ContainsKey(myRole) ? "For when you start it, and for when you join someone." : "For when you play it alone or start it."
            : "For when you join someone who starts it.");
        ImGui.SameLine();
        if (Ui.GhostIconButton("forget-position", FontAwesomeIcon.Trash, "Forget it"))
            Save(() => library.Edit(animation.Id, note =>
            {
                note.Offsets.Remove(myRole);
                note.Spots.Remove(myRole);
            }));
    }

    private void DrawPlayButtons(PairAnimation animation)
    {
        var busy = job.Running;
        var complete = animation.Roles.Count > 0 && animation.Roles.All(role => role.Key.Length > 0 && role.Mod.Length > 0);
        if (inGPose())
        {
            if (Ui.PrimaryButton("Play here##gpose", FontAwesomeIcon.Play, complete && !busy, -1))
                note = director.PlayInGPose(animation, myRole) ?? string.Empty;
            Ui.Tooltip("Plays on your character and a partner Plappy adds to GPose. The settings choose who the partner looks like.");
        }
        else
        {
            var chosen = animation.Roles.Select((_, i) => i == myRole ? null : slappy.Peers.FirstOrDefault(peer => peer.Uid == partners[i])).ToList();
            var ready = complete && animation.Roles.Count > 1 && chosen.Where((_, i) => i != myRole).All(CanPlay);
            if (Ui.PrimaryButton(animation.Roles.Count > 2 ? "Play with partners##shared" : "Play with partner##shared", FontAwesomeIcon.UserFriends, ready && !busy, -1))
                note = director.Invite(animation, myRole, chosen) ?? string.Empty;
            if (!ready)
                Ui.Tooltip(!slappy.Ready ? "Playing with others needs Slappy & Grabby with animation sync."
                    : animation.Roles.Count < 2 ? "Only one side was found. Add the partner's with Edit roles."
                    : "Pick a partner for every role: someone connected in Slappy & Grabby who is near you and has Plappy.");
            if (Ui.IconTextButton(FontAwesomeIcon.User, "Play only on me", width: ImGui.GetContentRegionAvail().X, enabled: complete && !busy))
                note = director.PlaySolo(animation, myRole) ?? string.Empty;
        }
        if (!complete)
            Ui.HintWrapped("A role has no animation yet. Set it with Edit roles.");
    }

    // ---- Editor ----

    private void DrawEditor(PairAnimation animation)
    {
        var edit = edited!;
        Ui.SectionHeader("Edit");
        var name = edit.Name;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputText("##name", ref name, 100))
            edit.Name = name;
        for (var i = 0; i < edit.Roles.Count; i++)
        {
            ImGui.PushID(i);
            if (!DrawRoleEditor(edit, i))
            {
                rolesFrom.RemoveAt(i);
                edit.RemoveRole(i--);
                ImGui.PopID();
                continue;
            }
            ImGui.PopID();
        }
        if (edit.Roles.Count < RoleGuess.MaxRoles && Ui.IconTextButton(FontAwesomeIcon.UserPlus, "Add a role"))
        {
            edit.Roles.Add(new AnimRole { Name = $"Role {edit.Roles.Count + 1}", Mod = edit.Roles.LastOrDefault()?.Mod ?? string.Empty });
            rolesFrom.Add(-1);
        }
        ImGui.Spacing();
        if (edit.Roles.Count > 1)
            DrawDpsEditor(edit);
        ImGui.Spacing();
        if (Ui.PrimaryButton("Save##edit", FontAwesomeIcon.Check, edit.Name.Trim().Length > 0 && edit.Roles.Count > 0))
        {
            Save(() =>
            {
                library.Keep(edit);
                library.Edit(edit.Id, note => note.MoveRoles(rolesFrom));
            });
            wires.Forget(edit.Id);
            Pick(library.Find(edit.Id));
            return;
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            if (draft != null)
                Pick(null);
            edited = null;
            return;
        }
        if (library.Note(animation.Id)?.Custom == null)
            return;
        ImGui.SameLine();
        var found = library.WasFound(animation.Id);
        if (!Ui.DangerButton(found ? "Reset" : "Delete"))
            return;
        if (!found && library.Note(animation.Id)?.Picture is { } picture)
            pictures.Delete(picture);
        Save(() =>
        {
            library.Edit(animation.Id, note => note.Custom = null);
            // The mod's own roles again: with another number of them, nobody knows which was which.
            if (library.Find(animation.Id)?.Roles.Count != animation.Roles.Count)
                library.Edit(animation.Id, note => note.MoveRoles([]));
        });
        wires.Forget(animation.Id);
        Pick(library.Find(animation.Id));
    }

    /// <summary>Who gives and who receives in the DPS that goes with it. The mod's files don't say, so it is always set here.</summary>
    private static void DrawDpsEditor(PairAnimation edit)
    {
        Ui.SectionHeader("DPS");
        var names = edit.Roles.Select(RoleName).ToArray();
        for (var i = 0; i < edit.Dps.Count; i++)
        {
            ImGui.PushID($"dps{i}");
            var (giver, receiver, spot) = edit.Dps[i];
            var (gave, received) = (giver, receiver);
            // Picking the other side's role swaps the two.
            if (Ui.LabeledCombo("Gives", "##giver", ref giver, names) && giver == receiver)
                receiver = gave;
            if (Ui.LabeledCombo("Receives", "##receiver", ref receiver, names) && receiver == giver)
                giver = received;
            Ui.LabeledCombo("Spot", "##spot", ref spot, DpsLink.Spots);
            edit.Dps[i] = new DpsLink(giver, receiver, spot);
            var removed = Ui.IconTextButton(FontAwesomeIcon.Trash, "Remove");
            ImGui.PopID();
            ImGui.Spacing();
            if (removed)
                edit.Dps.RemoveAt(i--);
        }
        if (edit.Dps.Count < DpsLink.Most && Ui.IconTextButton(FontAwesomeIcon.Plus, "Add a DPS"))
            edit.Dps.Add(new DpsLink(0, 1, 0));
        Ui.Tooltip("Slappy & Grabby's DPS starts and ends with this animation. It asks your partner by its own DPS permission.");
    }

    /// <summary>One role's fields; false when it was removed.</summary>
    private bool DrawRoleEditor(PairAnimation edit, int index)
    {
        var role = edit.Roles[index];
        ImGui.Separator();
        var name = role.Name;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeightWithSpacing());
        if (ImGui.InputTextWithHint("##role", "Role name", ref name, 40))
            role.Name = name;
        ImGui.SameLine();
        if (Ui.GhostIconButton("remove", FontAwesomeIcon.Trash, "Remove this role"))
            return false;

        ImGui.SetNextItemWidth(-1);
        var mod = mods.Mod(role.Mod);
        if (ImGui.BeginCombo("##mod", mod?.Name ?? (role.Mod.Length > 0 ? role.Mod : "Pick a mod"), ImGuiComboFlags.HeightLarge))
        {
            Ui.SearchBox("##mod-search", ref modSearch, "Search mods");
            foreach (var each in library.All.SelectMany(each => each.Roles).Select(part => part.Mod).Distinct().Select(mods.Mod).OfType<ModData>()
                         .Where(each => each.Name.Contains(modSearch, StringComparison.CurrentCultureIgnoreCase)).OrderBy(each => each.Name, StringComparer.CurrentCultureIgnoreCase).Take(60))
                if (ImGui.Selectable($"{each.Name}##{each.Folder}", each.Folder == role.Mod))
                {
                    (role.Mod, role.Key) = (each.Folder, string.Empty);
                    role.Options.Clear();
                }
            ImGui.EndCombo();
        }
        if (mod == null)
            return true;

        var keys = mod.Groups.SelectMany(group => group.Kind == GroupKind.Combining ? group.Containers : group.Options).Append(mod.Default).SelectMany(option => option.Files.Keys)
            .Select(AnimPaths.Parse).OfType<PapPath>().Select(pap => AnimPaths.Family(pap.Key)).Distinct().OrderBy(AnimPaths.Label).ToList();
        if (role.Key.Length == 0 && keys.Count > 0)
            role.Key = keys.Count > index ? keys[index] : keys[0];
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##key", AnimPaths.Label(role.Key)))
        {
            foreach (var key in keys)
                if (ImGui.Selectable($"{AnimPaths.Label(key)}##{key}", key == role.Key))
                    role.Key = key;
            ImGui.EndCombo();
        }
        foreach (var group in OptionPick.GroupsOf(mod, role.Key).Where(group => group.Kind != GroupKind.Combining))
        {
            var picks = role.Options.GetValueOrDefault(group.Name);
            // Several are versions of one role: the one whose name fits the body is taken.
            var fixedTo = picks is { Count: > 1 } ? $"{picks[0]} (+{picks.Count - 1})" : picks?.FirstOrDefault();
            ImGui.SetNextItemWidth(-1);
            if (!ImGui.BeginCombo($"##{group.Name}", $"{group.Name}: {(picks == null ? "Automatic" : fixedTo ?? "None")}"))
                continue;
            if (ImGui.Selectable("Automatic", picks == null))
                role.Options.Remove(group.Name);
            Ui.Tooltip("The option whose name fits whoever plays this role, else the one on in your collection.");
            if (ImGui.Selectable("None", picks is []))
                role.Options[group.Name] = [];
            Ui.Tooltip("Nothing from this group: it belongs to another role.");
            foreach (var option in group.Options)
                if (ImGui.Selectable(option.Name, picks?.Contains(option.Name) == true))
                    role.Options[group.Name] = [option.Name];
            ImGui.EndCombo();
        }

        var place = new Vector3(role.Left, role.Up, role.Forward);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.DragFloat3("##place", ref place, .005f, -3, 3, "%.3f"))
            (role.Left, role.Up, role.Forward) = (place.X, place.Y, place.Z);
        Ui.Tooltip("Metres to the left, up and forward of the first role's spot. Most animations need none.");
        var turn = role.Turn;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X / 2);
        if (ImGui.DragFloat("##turn", ref turn, .5f, -180, 180, "Turn %.1f"))
            role.Turn = turn;
        ImGui.SameLine();
        var lead = role.Lead;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.DragFloat("##lead", ref lead, .005f, -10, 10, "Ahead %.3f s"))
            role.Lead = lead;
        Ui.Tooltip("How far this role plays ahead of the first one.");
        return true;
    }
}
