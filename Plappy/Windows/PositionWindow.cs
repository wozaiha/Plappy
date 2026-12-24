using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using LinkUi;
using Plappy.Game;

namespace Plappy.Windows;

/// <summary>While it is open, a gizmo on your character moves and turns them; what it did can be kept with the animation that plays.</summary>
internal sealed class PositionWindow : ToolWindow
{
    private readonly Director director;
    private readonly PositionGizmo gizmo;

    public PositionWindow(Director director) : base("角色位置###plappy-position")
    {
        (this.director, gizmo) = (director, new PositionGizmo(director));
        Size = new Vector2(300, 210);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnClose() => gizmo.End();

    protected override void OnPostDraw() => gizmo.Draw();

    protected override void DrawContent()
    {
        if (director.MoveProblem is { } problem)
        {
            Ui.HintWrapped(problem);
            return;
        }
        Ui.HintWrapped("拖动角色身上的箭头移动，拖动圆环旋转。其他人可通过 Simple Heels 看到位置变化。");
        ImGui.Spacing();
        if (Ui.PrimaryButton("为此动画保存位置", FontAwesomeIcon.Save, director.CanSave, -1))
            director.SavePosition();
        Ui.Tooltip(director.CanSave ? "每次扮演此角色时，都会自动移动到这个位置。"
            : director.Active ? "动画尚未开始播放，或不在你的动画库中。" : "请先播放动画库中的动画。");
        if (Ui.IconTextButton(FontAwesomeIcon.Undo, "回到原位"))
            director.MoveBack();
        Ui.Tooltip("返回手动移动前的位置。已保存的位置会保留。");
        if (!director.HasSaved)
            return;
        ImGui.SameLine();
        if (Ui.IconTextButton(FontAwesomeIcon.Trash, "清除已存位置"))
            director.ForgetPosition();
        Ui.Tooltip("下次播放时不再自动移动。");
    }
}
