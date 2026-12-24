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

    public SettingsWindow(Configuration config, Action save, Action rescan, GlamourerLink glamourer, SlappyLink slappy, HeelsLink heels) : base("Plappy 设置###plappy-settings")
    {
        (this.config, this.save, this.rescan, this.glamourer, this.slappy, this.heels) = (config, save, rescan, glamourer, slappy, heels);
        Size = new Vector2(440, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen() => designs = glamourer.Designs();

    protected override void DrawContent()
    {
        Ui.SectionHeader("播放");
        Check("使用游戏内情感动作和姿势", config.RealEmotes, on => config.RealEmotes = on,
            "已解锁对应动作或姿势时，让角色实际执行该动作，周围的玩家也能看到。关闭后，仅安装了 Plappy 的玩家可见。");
        Check("循环播放单次情感动作", config.Repeat, on => config.Repeat = on,
            "非循环情感动作结束时，动画也会结束。开启后会重复播放，直到有人停止。所有参与者均使用发起人的设置。集体动作模式下始终循环播放。");
        Check("使用 Simple Heels 对齐位置", config.LineUp, on => config.LineUp = on,
            "加入他人的动画时，Simple Heels 会通过临时偏移将你移到对方的位置，并由同步插件向其他人同步。关闭后，只有参与者能看到你移动到该位置。");
        if (config.LineUp && !heels.Ready)
            Ui.Hint("Simple Heels 未运行。");
        Check("自动识别 DPS", config.AutoDps, on => config.AutoDps = on,
            "Plappy 会根据动画识别主动方、被动方和部位，并在播放时启动 Slappy & Grabby 的 DPS。该插件会根据 DPS 权限向搭档发送请求。关闭后，仅启用在「编辑角色」中手动设置的 DPS。");
        Ui.HintWrapped(slappy.Ready
            ? "可在 Slappy & Grabby 的「动画同步」中设置谁能与你一起播放动画。支持全局设置，也可单独设置每位搭档的权限。"
            : "多人播放需要支持动画同步的 Slappy & Grabby。该插件的权限设置决定谁可以邀请你。");

        ImGui.Spacing();
        Ui.SectionHeader("动画识别");
        var folders = config.PartnerFolders;
        if (Ui.LabeledInput("多人动画文件夹", "##partner-folders", ref folders, 200, "按模组名称识别",
                "Penumbra 模组列表中，指定文件夹内的模组按文件夹识别人数，忽略模组名称。# 代表人数，例如 #P 匹配 2P、3P 等，1P 表示单人。多个文件夹用英文逗号分隔。其他模组仍按名称识别。"))
            config.PartnerFolders = folders;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            save();
            rescan();
        }

        ImGui.Spacing();
        Ui.SectionHeader("预览");
        Check("始终播放线框动画", config.MoveWires, on => config.MoveWires = on, "关闭后，仅在鼠标悬停时播放线框动画。");
        var at = config.PictureAt * 100;
        Ui.Label("拍摄进度", "在集体动作模式中，动画播放到此进度时拍摄预览图。");
        if (Ui.Slider("##picture-at", ref at, 0, 100, "0 %"))
            config.PictureAt = at / 100;
        SaveAfterEdit();
        var wait = config.PictureWait;
        Ui.Label("静置时间", "拍摄前等待头发和衣物自然垂落的时间（秒）。");
        if (Ui.Slider("##picture-wait", ref wait, .2f, 5, "0.0 s"))
            config.PictureWait = wait;
        SaveAfterEdit();

        ImGui.Spacing();
        Ui.SectionHeader("集体动作模式（GPose）中的搭档");
        var source = (int)config.Partner;
        if (Ui.LabeledCombo("复制来源", "##partner", ref source, ["自己", "当前目标"], "为生成的搭档复制所选角色的体型和模组。仅限成年玩家角色。"))
        {
            config.Partner = (PartnerSource)source;
            save();
        }
        Ui.Label("Glamourer 设计", "在复制的外观上为搭档应用此设计。");
        ImGui.SetNextItemWidth(-1);
        var design = designs.Find(each => each.Id == config.Design).Name;
        if (ImGui.BeginCombo("##design", config.Design == Guid.Empty ? "无" : design ?? "设计已不存在"))
        {
            Ui.SearchBox("##design-search", ref search, "搜索设计");
            if (ImGui.Selectable("无", config.Design == Guid.Empty))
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
