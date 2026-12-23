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

    public PositionWindow(Director director) : base("Your position###plappy-position")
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
        Ui.HintWrapped("Drag the arrows on your character to move, the ring to turn. Everyone sees it through Simple Heels.");
        ImGui.Spacing();
        if (Ui.PrimaryButton("Save with this animation", FontAwesomeIcon.Save, director.CanSave, -1))
            director.SavePosition();
        Ui.Tooltip(director.CanSave ? "Every time you play this role, you are put there again."
            : director.Active ? "It hasn't started yet, or isn't in your library." : "Play an animation from the library first.");
        if (Ui.IconTextButton(FontAwesomeIcon.Undo, "Move back"))
            director.MoveBack();
        Ui.Tooltip("To where you were before you moved yourself. A saved position is kept.");
        if (!director.HasSaved)
            return;
        ImGui.SameLine();
        if (Ui.IconTextButton(FontAwesomeIcon.Trash, "Forget saved"))
            director.ForgetPosition();
        Ui.Tooltip("The next time, you are not moved.");
    }
}
