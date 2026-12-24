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
        new("1.0.1.1",
        [
            Highlight("界面、操作提示、运行通知和更新日志现已汉化。"),
        ]),

        new("1.0.1",
        [
            Highlight("现在还会根据 Penumbra 文件夹（如 2P、3P）识别多人动画，能找到更多模组。可在设置的「多人动画文件夹」中指定文件夹。"),
            Highlight("附近没有椅子或床，或尚未解锁对应情感动作时，角色会坐在地上播放动画，周围的玩家也能看到。"),
            Highlight("如果搭档原本背对彼此，Plappy 会自动调整朝向。可在「编辑角色」的「朝向」中修改。"),
            Entry("改进了角色识别，支持分属两个模组的双人动画，以及同一情感动作的男女版本。如果一个角色对应多个情感动作，可以选择要播放的动作。"),
            Entry("搭档列表会优先显示可参与的玩家，并说明其他人还缺少哪些条件。多人播放需要 Slappy & Grabby 0.1.1874 或更高版本。"),
            Entry("修复了使用 Simple Heels 移动自己时搭档也会移动的问题。"),
            Entry("修复了部分已解锁的情感动作无法识别的问题。"),
        ]),
        new("1.0.0",
        [
            Highlight("首次发布。集中管理 Penumbra 模组中的多人动画，支持动态预览、收藏、分类和搜索。"),
            Highlight("与搭档自动对齐位置并同步开始播放。双方都需要安装 Slappy & Grabby。"),
            Highlight("在集体动作模式（GPose）中，可以与 Plappy 生成的搭档一起播放动画。"),
            Entry("如果搭档未安装对应模组，双方使用的同步插件会将动画发送给搭档。"),
            Entry("Slappy & Grabby 的 DPS 可随动画一起开始和结束。Plappy 会自动判断主动方和被动方，也可在「编辑角色」中手动设置。"),
            Entry("拖动箭头和圆环可移动和旋转角色，并为动画保存位置。此功能需要 Simple Heels。"),
        ]),
    ];

    private static ChangelogEntry Entry(string text) => new(text, false);

    private static ChangelogEntry Highlight(string text) => new(text, true);
}
