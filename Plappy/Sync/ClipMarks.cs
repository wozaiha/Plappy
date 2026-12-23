using System.Numerics;

namespace Plappy.Sync;

/// <summary>The places on a body a DPS joins, kept beside a clip's joints. The six of the shaft come first, from its base to its tip.</summary>
internal enum Mark
{
    Shaft,
    ShaftEnd = Shaft + 5,
    Pussy,
    Butthole,
    Mouth,
    LeftHand,
    RightHand,
    Chest,

    /// <summary>Not on the body: 10 cm out of the two.</summary>
    PussyOut,
    ButtholeOut,
    Count,
}

/// <summary>
/// Works out a frame's <see cref="Mark"/>s from the bones. The bones of the IVCS skeleton are used where the clip moves them; everybody else gets
/// the places those bones usually have, measured over a few hundred clips. No game access: the offline tests compile this file.
/// </summary>
internal static class ClipMarks
{
    public static readonly string[] Shaft = ["iv_ochinko_a", "iv_ochinko_b", "iv_ochinko_c", "iv_ochinko_d", "iv_ochinko_e", "iv_ochinko_f"];

    /// <summary>The bones <see cref="From"/> asks for.</summary>
    public static readonly string[] Bones = [.. Shaft, "iv_omanko", "iv_koumon", "j_kosi", "j_kao", "j_te_l", "j_te_r", "j_naka_a_l", "j_naka_a_r", "j_mune_l", "j_mune_r"];

    // In the pelvis bone's frame: X out of the crotch, Y to the back.
    private static readonly Vector3 Base = new(.152f, -.057f, 0), Along = Vector3.Normalize(new Vector3(-.09f, -.95f, 0));
    private static readonly Vector3 Front = new(.138f, .033f, 0), FrontOut = Vector3.UnitX, Back = new(.13f, .053f, 0), BackOut = Vector3.Normalize(new Vector3(.64f, .75f, 0));
    // In the head's.
    private static readonly Vector3 Lips = new(.062f, .018f, 0);
    private const float Spacing = .03f, Out = .1f;

    /// <param name="bones">The place and turn of each of <see cref="Bones"/>; null for one the skeleton doesn't have.</param>
    /// <param name="posed">Whether the clip poses the shaft. One it leaves at rest hangs down, which says nothing: it is taken as standing.</param>
    public static Vector3[] From(IReadOnlyList<(Vector3 At, Quaternion Turn)?> bones, bool posed)
    {
        var marks = new Vector3[(int)Mark.Count];
        var (pelvis, head) = (Bone("j_kosi") ?? default, Bone("j_kao") ?? default);
        for (var i = 0; i < Shaft.Length; i++)
            marks[i] = posed && bones[i] is { } bone ? bone.At : On(pelvis, Base + Along * Spacing * i);
        marks[(int)Mark.Pussy] = Bone("iv_omanko")?.At ?? On(pelvis, Front);
        marks[(int)Mark.Butthole] = Bone("iv_koumon")?.At ?? On(pelvis, Back);
        marks[(int)Mark.PussyOut] = marks[(int)Mark.Pussy] + Vector3.Transform(FrontOut * Out, pelvis.Turn);
        marks[(int)Mark.ButtholeOut] = marks[(int)Mark.Butthole] + Vector3.Transform(BackOut * Out, pelvis.Turn);
        marks[(int)Mark.Mouth] = On(head, Lips);
        marks[(int)Mark.LeftHand] = Palm("j_te_l", "j_naka_a_l");
        marks[(int)Mark.RightHand] = Palm("j_te_r", "j_naka_a_r");
        marks[(int)Mark.Chest] = ((Bone("j_mune_l") ?? default).At + (Bone("j_mune_r") ?? default).At) / 2;
        return marks;

        (Vector3 At, Quaternion Turn)? Bone(string name) => bones[Array.IndexOf(Bones, name)];

        // Two thirds of the way from the wrist to the middle finger.
        Vector3 Palm(string wrist, string finger) => Bone(wrist) is not { } from ? default : Vector3.Lerp(from.At, (Bone(finger) ?? from).At, 2 / 3f);

        static Vector3 On((Vector3 At, Quaternion Turn) bone, Vector3 at) => bone.At + Vector3.Transform(at, bone.Turn);
    }
}
