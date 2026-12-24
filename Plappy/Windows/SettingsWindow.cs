using System.Numerics;
using Dalamud.Bindings.ImGui;
using LinkUi;
using Plappy.Game;

namespace Plappy.Windows;

internal sealed class SettingsWindow : ToolWindow
{
    private readonly Configuration config;
    private readonly Action save, rescan;
    private readonly GlamourerLink glamourer;
    private readonly SlappyLink slappy;
    private readonly HeelsLink heels;
    private List<(Guid Id, string Name)> designs = [];
    private string search = string.Empty;

    public SettingsWindow(Configuration config, Action save, Action rescan, GlamourerLink glamourer, SlappyLink slappy, HeelsLink heels) : base("Plappy settings###plappy-settings")
    {
        (this.config, this.save, this.rescan, this.glamourer, this.slappy, this.heels) = (config, save, rescan, glamourer, slappy, heels);
        Size = new Vector2(440, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen() => designs = glamourer.Designs();

    protected override void DrawContent()
    {
        Ui.SectionHeader("Playing");
        Check("Use your real emotes and poses", config.RealEmotes, on => config.RealEmotes = on,
            "Your character does the emote or pose for real when you have it, so everyone around sees it. Off, it only plays for people with Plappy.");
        Check("Repeat emotes that play once", config.Repeat, on => config.Repeat = on,
            "An animation on an emote that doesn't loop ends with it. On, it starts over until somebody stops it. Whoever starts an animation decides for everyone. In GPose it always starts over.");
        Check("Line up with Simple Heels", config.LineUp, on => config.LineUp = on,
            "When you join someone, your Simple Heels temporary offset moves you onto their spot, and your sync plugin shows it to everyone. Off, only those taking part see you there.");
        if (config.LineUp && !heels.Ready)
            Ui.Hint("Simple Heels isn't running.");
        Check("Pick the DPS automatically", config.AutoDps, on => config.AutoDps = on,
            "Plappy sees in an animation who gives, who receives and where, and has Slappy & Grabby start that DPS with it. Slappy asks your partner by its own DPS permission. Off, only what you set with Edit roles starts.");
        Ui.HintWrapped(slappy.Ready
            ? "Who may play animations with you is set in Slappy & Grabby: Animation sync, for everyone and for each pair."
            : "Playing with others needs Slappy & Grabby with animation sync. Its permissions decide who may ask you.");

        ImGui.Spacing();
        Ui.SectionHeader("Finding animations");
        var folders = config.PartnerFolders;
        if (Ui.LabeledInput("Partner folders", "##partner-folders", ref folders, 200, "Go by the mods' names",
                "Mods in these folders of Penumbra's mod list are partner animations, whatever they are called. # is the number of people: #P is 2P, 3P and so on, and 1P is for one. Commas go between several. Mods anywhere else go by their names."))
            config.PartnerFolders = folders;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            save();
            rescan();
        }

        ImGui.Spacing();
        Ui.SectionHeader("Previews");
        Check("Always move the wireframes", config.MoveWires, on => config.MoveWires = on, "Off, a wireframe moves while the mouse is on it.");
        var at = config.PictureAt * 100;
        Ui.Label("Picture taken at", "How far into the animation a GPose picture is taken.");
        if (Ui.Slider("##picture-at", ref at, 0, 100, "0 %"))
            config.PictureAt = at / 100;
        SaveAfterEdit();
        var wait = config.PictureWait;
        Ui.Label("Settle time", "Seconds hair and clothes get to settle before a picture.");
        if (Ui.Slider("##picture-wait", ref wait, .2f, 5, "0.0 s"))
            config.PictureWait = wait;
        SaveAfterEdit();

        ImGui.Spacing();
        Ui.SectionHeader("Partner in GPose");
        var source = (int)config.Partner;
        if (Ui.LabeledCombo("Copied from", "##partner", ref source, ["You", "Your target"], "Whose body and mods the added partner has. Only adult player characters."))
        {
            config.Partner = (PartnerSource)source;
            save();
        }
        Ui.Label("Glamourer design", "A design the added partner wears over that.");
        ImGui.SetNextItemWidth(-1);
        var design = designs.Find(each => each.Id == config.Design).Name;
        if (ImGui.BeginCombo("##design", config.Design == Guid.Empty ? "None" : design ?? "A design that is gone"))
        {
            Ui.SearchBox("##design-search", ref search, "Search designs");
            if (ImGui.Selectable("None", config.Design == Guid.Empty))
                SetDesign(Guid.Empty);
            foreach (var each in designs)
                if (each.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) && ImGui.Selectable($"{each.Name}##{each.Id}", each.Id == config.Design))
                    SetDesign(each.Id);
            ImGui.EndCombo();
        }
    }

    private void SetDesign(Guid design)
    {
        config.Design = design;
        save();
    }

    private void Check(string label, bool value, Action<bool> set, string help)
    {
        if (Ui.Checkbox(label, ref value))
        {
            set(value);
            save();
        }
        Ui.Tooltip(help);
    }

    private void SaveAfterEdit()
    {
        if (ImGui.IsItemDeactivatedAfterEdit())
            save();
    }

    public override void OnClose() => save();
}
