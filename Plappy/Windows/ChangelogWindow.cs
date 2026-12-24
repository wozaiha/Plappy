using System.Numerics;
using Dalamud.Bindings.ImGui;
using LinkUi;

namespace Plappy.Windows;

/// <summary>Every release in <see cref="Changelog"/>, newest first.</summary>
internal sealed class ChangelogWindow : ToolWindow
{
    public ChangelogWindow() : base("Plappy changelog###plappy-changelog")
    {
        Size = new Vector2(520, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    protected override void DrawContent()
    {
        var palette = Theme.Current.Palette;
        foreach (var release in Changelog.Releases)
        {
            Ui.SectionHeader($"Version {release.Version}");
            foreach (var entry in release.Entries)
            {
                ImGui.TextColored(entry.Highlight ? palette.Accent : palette.Text, "•");
                ImGui.SameLine(0, 6 * Theme.Current.Metrics.Scale);
                ImGui.TextWrapped(entry.Text);
            }
            ImGui.Spacing();
        }
    }
}
