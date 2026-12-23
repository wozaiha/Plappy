using System.Numerics;

namespace Plappy.Sync;

internal enum LineUpStep
{
    /// <summary>Send <see cref="LineUp.Offset"/> and <see cref="LineUp.Turn"/>, then measure again.</summary>
    Send,
    Done,
    Failed,
}

/// <summary>
/// Finds the Simple Heels offset that puts your drawn body on a spot. What an offset does depends on which way you face and what you play, so
/// it measures: turned first, then moved, learning from each move where forward really goes (the way Slappy's own line-up does it). No game
/// access: the offline tests compile this file.
/// </summary>
internal sealed class LineUp
{
    /// <summary>The farthest you are moved: past it, walk there.</summary>
    public const float Reach = 4;

    public const float Tolerance = .002f, TurnTolerance = .15f;
    private const int MaxPasses = 12;

    private float gain = 1;
    private float? offsetYaw;
    private (float Turn, float Error)? turned;
    private (Vector3 Move, Vector3 At)? moved;
    private int passes;

    /// <summary>Metres to the left, up and forward.</summary>
    public Vector3 Offset { get; private set; }

    /// <summary>Degrees.</summary>
    public float Turn { get; private set; }

    /// <summary>The spot a role stands on and the way it faces (radians), from the host's.</summary>
    public static (Vector3 At, float Yaw) Spot(Vector3 host, float hostYaw, Placement place) =>
        (host + Vector3.Transform(new Vector3(place.Left, place.Up, place.Forward), Quaternion.CreateFromAxisAngle(Vector3.UnitY, hostYaw)), hostYaw + place.Turn * MathF.PI / 180);

    /// <summary>
    /// The next step from where you are drawn now. <paramref name="rotation"/> is the way the game has you facing, the first guess of what
    /// forward means.
    /// </summary>
    public LineUpStep Next(Vector3 at, float yaw, float rotation, Vector3 target, float targetYaw)
    {
        var away = target - at;
        if (!float.IsFinite(away.X + away.Y + away.Z + yaw + targetYaw) || away.Length() > Reach || ++passes > MaxPasses)
            return LineUpStep.Failed;
        var turnError = Wrap(targetYaw - yaw) * 180 / MathF.PI;
        if (turned is { } before && Math.Abs(Turn - before.Turn) > .05f)
        {
            var learned = (before.Error - turnError) / (Turn - before.Turn);
            if (float.IsFinite(learned) && Math.Abs(learned) is > .2f and < 5)
                gain = learned;
        }
        if (Math.Abs(turnError) > TurnTolerance)
        {
            turned = (Turn, turnError);
            Turn = WrapDegrees(Turn + turnError / gain);
            moved = null;
            return LineUpStep.Send;
        }
        if (moved is { } last)
        {
            var went = at - last.At;
            if (new Vector2(went.X, went.Z).Length() > .005f && new Vector2(last.Move.X, last.Move.Z).Length() > .005f)
                offsetYaw = MathF.Atan2(went.X, went.Z) - MathF.Atan2(last.Move.X, last.Move.Z);
        }
        if (away.Length() <= Tolerance)
            return LineUpStep.Done;
        var move = Vector3.Transform(away, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -(offsetYaw ?? rotation)));
        moved = (move, at);
        Offset += move;
        return LineUpStep.Send;
    }

    public static float Wrap(float angle)
    {
        angle %= MathF.Tau;
        return angle > MathF.PI ? angle - MathF.Tau : angle < -MathF.PI ? angle + MathF.Tau : angle;
    }

    private static float WrapDegrees(float angle) => Wrap(angle * MathF.PI / 180) * 180 / MathF.PI;
}
