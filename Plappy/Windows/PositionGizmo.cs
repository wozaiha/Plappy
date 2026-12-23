using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Plappy.Game;

namespace Plappy.Windows;

/// <summary>Arrows, planes and a ring on your own character, which move and turn them with Simple Heels.</summary>
internal sealed class PositionGizmo(Director director)
{
    private const int Id = 0x504C, NoId = -1;
    private const ImGuiWindowFlags Still = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav;

    // At the waist: the feet are often off the screen, or in the ground.
    private static readonly Vector3 Raised = new(0, .6f, 0);

    // Where the drag has it: ImGuizmo goes on from its own last matrix, not from the character, who follows a frame later.
    private Matrix4x4? held;

    public void Draw()
    {
        if (director.MoveProblem != null || director.Drawn() is not { } you || GameCamera.Read() is not { } camera)
        {
            End();
            return;
        }
        var matrix = held ?? Matrix4x4.CreateRotationY(you.Yaw) * Matrix4x4.CreateTranslation(you.At + Raised);
        if (held == null && Vector4.Transform(new Vector4(you.At + Raised, 1), camera.View * camera.Projection).W < .01f)
            return;
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        // While it is dragged the window takes the mouse, so the game's camera stays put.
        if (ImGui.Begin("##plappy-gizmo", held != null ? Still & ~ImGuiWindowFlags.NoInputs : Still))
        {
            ImGuiP.BringWindowToDisplayBack(ImGuiP.GetCurrentWindow());
            Manipulate(viewport, camera.View, camera.Projection, matrix);
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    private void Manipulate(ImGuiViewportPtr viewport, Matrix4x4 view, Matrix4x4 projection, Matrix4x4 matrix)
    {
        // A window over it gets the click.
        var free = held != null || !ImGui.IsAnyItemActive() && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        ImGuizmo.SetID(Id);
        ImGuizmo.BeginFrame();
        ImGuizmo.SetDrawlist();
        ImGuizmo.SetRect(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y);
        ImGuizmo.SetOrthographic(false);
        ImGuizmo.AllowAxisFlip(false);
        ImGuizmo.Enable(free);
        var moved = ImGuizmo.Manipulate(ref view, ref projection, ImGuizmoOperation.Translate | ImGuizmoOperation.RotateY, ImGuizmoMode.Local, ref matrix);
        var (dragging, over) = (ImGuizmo.IsUsing(), ImGuizmo.IsOver());
        ImGuizmo.Enable(true);
        ImGuizmo.AllowAxisFlip(true);
        ImGuizmo.SetID(NoId);
        if (dragging || over && free)
            ImGui.SetNextFrameWantCaptureMouse(true);
        if (!dragging)
        {
            held = null;
            director.MoveDone();
            return;
        }
        held = matrix;
        if (moved)
            director.MoveTo(matrix.Translation - Raised, MathF.Atan2(matrix.M31, matrix.M33));
    }

    /// <summary>Lets go when it is no longer drawn, also in the middle of a drag.</summary>
    public void End()
    {
        if (held == null)
            return;
        held = null;
        ImGuizmo.SetID(Id);
        ImGuizmo.Enable(false);
        ImGuizmo.Enable(true);
        ImGuizmo.SetID(NoId);
        director.MoveDone();
    }
}
