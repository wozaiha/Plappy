using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace Plappy.Game;

/// <summary>
/// The game's active camera, for a gizmo in the world: its view, and its projection with an ordinary depth range, since the game's runs
/// reversed toward an endless far plane. From Instant Pose, whose projection follows Brio's.
/// </summary>
internal static class GameCamera
{
    /// <summary>The view and the projection; null without a camera.</summary>
    public static unsafe (Matrix4x4 View, Matrix4x4 Projection)? Read()
    {
        var manager = CameraManager.Instance();
        var camera = manager == null ? null : manager->GetActiveCamera();
        var render = camera == null ? null : camera->CameraBase.SceneCamera.RenderCamera;
        if (render == null)
            return null;
        Matrix4x4 view = camera->CameraBase.SceneCamera.ViewMatrix;
        // The game keeps something else in the last element.
        view.M44 = 1;
        var (near, far) = (render->NearPlane, render->FarPlane);
        if (!float.IsFinite(near) || near <= 0)
            return null;
        if (!float.IsFinite(far) || far <= near)
            far = near * 100000;
        Matrix4x4 projection = render->ProjectionMatrix;
        projection.M33 = -(far + near) / (far - near);
        projection.M43 = -(2 * far * near) / (far - near);
        return (view, projection);
    }
}
