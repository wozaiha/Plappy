using System.Numerics;

namespace Plappy.Sync;

/// <summary>A clip reduced to a stick figure: the main joints' places over one round of it.</summary>
internal sealed class WireClip
{
    private const uint Magic = 0x31574C50; // "PLW1"
    public const int MaxFrames = 48;

    /// <summary>The joints kept, in order. A clip always has all of them: they are in every human skeleton.</summary>
    public static readonly string[] Joints =
    [
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao",
        "j_ude_a_l", "j_ude_b_l", "j_te_l", "j_ude_a_r", "j_ude_b_r", "j_te_r",
        "j_asi_a_l", "j_asi_b_l", "j_asi_c_l", "j_asi_d_l", "j_asi_e_l",
        "j_asi_a_r", "j_asi_b_r", "j_asi_c_r", "j_asi_d_r", "j_asi_e_r",
    ];

    /// <summary>The lines drawn, as pairs of <see cref="Joints"/>. The last is the neck: the head is drawn as a circle on its end.</summary>
    public static readonly (int From, int To)[] Lines =
    [
        (0, 1), (1, 2), (2, 3), (3, 4), (4, 5),
        (3, 6), (6, 7), (7, 8), (3, 9), (9, 10), (10, 11),
        (0, 12), (12, 13), (13, 15), (15, 16), (0, 17), (17, 18), (18, 20), (20, 21),
    ];

    public const int Head = 5;

    public required float Duration { get; init; }

    /// <summary>Per frame, per joint: metres from the actor's spot, Y up, Z forward.</summary>
    public required Vector3[][] Frames { get; init; }

    /// <summary>A joint's place at <paramref name="time"/> seconds, between the two frames around it, looping.</summary>
    public Vector3 At(int joint, float time)
    {
        if (Frames.Length == 1 || !(Duration > 0))
            return Frames[0][joint];
        var at = Phase.Target(time, 0, Duration, true) / Duration * Frames.Length;
        var from = (int)at % Frames.Length;
        return Vector3.Lerp(Frames[from][joint], Frames[(from + 1) % Frames.Length][joint], at - (int)at);
    }

    public void Write(Stream stream)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        writer.Write(Magic);
        writer.Write(Duration);
        writer.Write((ushort)Frames.Length);
        writer.Write((ushort)Joints.Length);
        foreach (var frame in Frames)
            foreach (var joint in frame)
            {
                writer.Write((Half)joint.X);
                writer.Write((Half)joint.Y);
                writer.Write((Half)joint.Z);
            }
    }

    /// <summary>A clip saved by <see cref="Write"/>; null for a file that isn't one (it is then made again).</summary>
    public static WireClip? Read(Stream stream)
    {
        try
        {
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
            if (reader.ReadUInt32() != Magic)
                return null;
            var duration = reader.ReadSingle();
            var frames = new Vector3[reader.ReadUInt16()][];
            if (reader.ReadUInt16() != Joints.Length || frames.Length is 0 or > MaxFrames || !float.IsFinite(duration))
                return null;
            for (var i = 0; i < frames.Length; i++)
            {
                frames[i] = new Vector3[Joints.Length];
                for (var j = 0; j < Joints.Length; j++)
                    frames[i][j] = new Vector3((float)reader.ReadHalf(), (float)reader.ReadHalf(), (float)reader.ReadHalf());
            }
            return new WireClip { Duration = duration, Frames = frames };
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }
}

/// <summary>One figure of a wireframe picture: its clip, where it stands, and how far ahead it plays.</summary>
internal readonly record struct WireActor(WireClip Clip, Placement Place, float Lead);

/// <summary>
/// The figures of an animation seen from the side and a little above, fitted into a tile. No game access: the offline tests compile this file.
/// </summary>
internal static class WireView
{
    private const float Pitch = .22f, Margin = .08f;

    /// <summary>The picture's bounds over the whole clip, so the figures don't grow and shrink as they move.</summary>
    public static (Vector2 Centre, float Side) Fit(IReadOnlyList<WireActor> actors, float yaw)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var actor in actors)
            foreach (var frame in actor.Clip.Frames)
                foreach (var joint in frame)
                {
                    var at = Flat(joint, actor.Place, yaw);
                    min = Vector2.Min(min, at);
                    max = Vector2.Max(max, at);
                }
        if (min.X > max.X)
            return (Vector2.Zero, 1);
        // Room for the heads above the last joint, and never closer than a sitting figure.
        max.Y += .12f;
        return ((min + max) / 2, Math.Max(1.1f, Math.Max(max.X - min.X, max.Y - min.Y)) / (1 - 2 * Margin));
    }

    /// <summary>A joint's place in a square of 1 by 1, from its top left.</summary>
    public static Vector2 Point(WireActor actor, int joint, float time, float yaw, (Vector2 Centre, float Side) fit)
    {
        var at = (Flat(actor.Clip.At(joint, time + actor.Lead), actor.Place, yaw) - fit.Centre) / fit.Side;
        return new Vector2(.5f + at.X, .5f - at.Y);
    }

    private static Vector2 Flat(Vector3 joint, Placement place, float yaw)
    {
        var at = Vector3.Transform(joint, Quaternion.CreateFromAxisAngle(Vector3.UnitY, place.Turn * MathF.PI / 180)) + new Vector3(place.Left, place.Up, place.Forward);
        at = Vector3.Transform(at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));
        return new Vector2(at.X, at.Y * MathF.Cos(Pitch) - at.Z * MathF.Sin(Pitch));
    }
}
