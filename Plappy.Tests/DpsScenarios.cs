using System.Numerics;
using System.Text.Json;
using Plappy.Library;
using Plappy.Sync;
using static Plappy.Tests.Support;

namespace Plappy.Tests;

/// <summary>The DPS picked from an animation, over bodies made of a pelvis, a head and hands.</summary>
internal static class DpsScenarios
{
    private const int Pussy = 0, Butthole = 1, Mouth = 2, LeftHand = 3, RightHand = 4;

    // Standing, a pelvis bone's X is out of the crotch (down) and its Y to the back.
    internal static readonly Quaternion Upright = Facing(-Vector3.UnitY, -Vector3.UnitZ);
    // On their back, the crotch to the front.
    internal static readonly Quaternion Lying = Facing(Vector3.UnitZ, -Vector3.UnitY);

    /// <summary>The turn that takes X to <paramref name="x"/> and Y to <paramref name="y"/>.</summary>
    internal static Quaternion Facing(Vector3 x, Vector3 y)
    {
        var z = Vector3.Cross(x, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    /// <summary>Someone whose pelvis goes back and forth by <paramref name="travel"/> metres.</summary>
    internal static WireActor Body(Vector3 pelvis, Quaternion turn, Vector3? head = null, Vector3? left = null, Vector3? right = null, Func<int, Vector3>? shaft = null, float travel = 0, ushort race = 801) => new(new WireClip
        {
            Duration = 1, Race = race, Posed = shaft != null, Rigged = shaft != null, Frames = [new Vector3[WireClip.Joints.Length]],
            Marks = [.. Enumerable.Range(0, 8).Select(frame =>
            {
                var sway = new Vector3(0, 0, travel * (1 - MathF.Cos(frame * MathF.PI / 4)) / 2);
                return ClipMarks.From([.. ClipMarks.Bones.Select((name, i) => ((Vector3, Quaternion)?)(name switch
                {
                    "j_kosi" => (pelvis + sway, turn),
                    "j_kao" => (head ?? new Vector3(0, 9, 0), Quaternion.Identity),
                    "j_te_l" or "j_naka_a_l" => (left ?? new Vector3(5, 0, 0), Quaternion.Identity),
                    "j_te_r" or "j_naka_a_r" => (right ?? new Vector3(-5, 0, 0), Quaternion.Identity),
                    "j_mune_l" or "j_mune_r" => (new Vector3(0, 7, 0), Quaternion.Identity),
                    _ => i < ClipMarks.Shaft.Length && shaft != null ? (shaft(i) + sway, Quaternion.Identity) : null,
                }))], shaft != null);
            })],
        }, default, 0);

    /// <summary>A shaft from <paramref name="from"/> to <paramref name="to"/>.</summary>
    internal static Func<int, Vector3> Line(Vector3 from, Vector3 to) => bone => Vector3.Lerp(from, to, bone / 5f);

    private static string Guess(string name, params WireActor[] actors) => string.Join(' ', DpsGuess.Find(actors, name).Select(link => $"{link.Giver}>{link.Receiver}:{link.Spot}"));

    internal static Vector3 Of(WireActor actor, Mark mark) => actor.At(mark, 0);

    public static void Shaft()
    {
        var lying = Body(new Vector3(0, 0, 0), Lying);
        var (front, back) = (Of(lying, Mark.Pussy), Of(lying, Mark.Butthole));
        WireActor Into(Vector3 at, ushort race = 801) => Body(new Vector3(0, .1f, .4f), Upright, shaft: Line(at + new Vector3(0, 0, .1f), at - new Vector3(0, 0, .05f)), travel: .05f, race: race);
        Same($"0>1:{Pussy}", Guess("Test", Into(front), lying), "through the pussy");
        Same($"1>0:{Pussy}", Guess("Test", lying, Into(front)), "whichever role gives");
        Same($"0>1:{Butthole}", Guess("Test", Into(back - (front - back)), lying), "past the butthole");
        Same($"0>1:{Pussy}", Guess("Cuddles", Into(front), lying), "a posed shaft counts more than a soft name");
        Same($"0>1:{Butthole}", Guess("Reverse Cowgirl (anal)", Into(front), lying), "the name says which of the two");
        Same(string.Empty, Guess("Thigh job", Into(front), lying), "or that it is neither");
        Same(string.Empty, Guess("Test", Body(new Vector3(0, .1f, .4f), Upright, shaft: Line(new Vector3(0, .5f, 1), new Vector3(0, .5f, 1.2f))), lying), "through nothing");

        var moved = Into(front) with { Place = new Placement(0, 0, 1, 0) };
        Same(string.Empty, Guess("Test", moved, lying), "a role's place counts");
        Same($"0>1:{Pussy}", Guess("Test", moved, lying with { Place = new Placement(0, 0, 1, 0) }), "for both");

        var mouth = Body(new Vector3(0, -.8f, .6f), Upright, head: new Vector3(0, 0, .5f));
        Same($"0>1:{Mouth}", Guess("Test", Body(default, Upright, shaft: Line(Of(mouth, Mark.Mouth) - new Vector3(0, 0, .1f), Of(mouth, Mark.Mouth) + new Vector3(0, 0, .05f))), mouth), "in the mouth");
        Same(string.Empty, Guess("Test", Into(front, 1201), lying), "never for a clip made for a body Plappy doesn't play on");
    }

    public static void Posture()
    {
        var lying = Body(default, Lying);
        // The giver's default shaft begins 12 cm in front of the other's pussy, pointing at it.
        var standing = Body(default, Facing(-Vector3.UnitY, Vector3.UnitZ), travel: .06f);
        var by = Of(lying, Mark.Pussy) + new Vector3(0, 0, .08f) - Of(standing, Mark.Shaft);
        WireActor At(Vector3 off, float travel = .06f) => Body(by + off, Facing(-Vector3.UnitY, Vector3.UnitZ), travel: travel);
        Same($"0>1:{Pussy}", Guess("Test", At(default), lying), "close, facing and moving");
        Same($"0>1:{Butthole}", Guess("Anal", At(default), lying), "by name the other one");
        Same(string.Empty, Guess("Test", At(default, 0), lying), "not when nobody moves");
        Same(string.Empty, Guess("Test", At(new Vector3(0, 0, .2f)), lying), "nor from farther away");
        Same(string.Empty, Guess("Bench Cuddles", At(default), lying), "nor when the name says it's a cuddle");
        Same($"0>1:{Pussy}", Guess("Cuddle Fuck", At(default), lying), "unless it says more");
        Same(string.Empty, Guess("Test", Body(by, Facing(-Vector3.UnitY, -Vector3.UnitZ), travel: .06f), lying), "nor with the back to them");
        Same(string.Empty, Guess("Test", At(default)), "nor alone");

        var licking = Body(new Vector3(0, -.8f, .6f), Upright, head: Of(lying, Mark.Pussy) + new Vector3(0, 0, .02f));
        Same($"1>0:{Mouth}", Guess("Test", licking, lying), "a mouth on a pussy");
    }

    public static void Names()
    {
        var shaft = Line(default, new Vector3(0, 0, .15f));
        var middle = new Vector3(0, .02f, .08f);
        WireActor Giver(Func<int, Vector3>? posed) => Body(new Vector3(0, .1f, -.1f), Upright, shaft: posed);
        Same($"0>1:{RightHand}", Guess("Test", Giver(shaft), Body(new Vector3(2, 0, 0), Upright, right: middle)), "a hand round a posed shaft");
        Same($"0>1:{LeftHand} 0>1:{RightHand}", Guess("Test", Giver(shaft), Body(new Vector3(2, 0, 0), Upright, left: middle, right: middle + new Vector3(0, .01f, .02f))), "both hands");
        Same(string.Empty, Guess("Test", Giver(shaft), Body(new Vector3(2, 0, 0), Upright, right: middle + new Vector3(0, .05f, 0))), "a hand beside it");
        Same($"0>1:{RightHand}", Guess("Handjob", Giver(shaft), Body(new Vector3(2, 0, 0), Upright, right: middle + new Vector3(0, .05f, 0))), "with the name it is one");
        var her = Body(default, Lying);
        var reaching = Body(new Vector3(2, 0, 0), Upright, left: Of(her, Mark.Pussy) + new Vector3(0, 0, .04f));
        Same(string.Empty, Guess("Lap cuddles", her, reaching), "a hand near a crotch happens in cuddles");
        Same($"0>1:{LeftHand}", Guess("Bed Fingering", her, reaching), "unless the name says so");
        Check(DpsGuess.Words(new PairAnimation { Name = "Bench", Roles = [new AnimRole { Name = "Top", Options = { ["Kind"] = ["Hand_job"] } }] },
            [new RoleFiles("emote/hug", new Dictionary<string, string>(), new Dictionary<string, string>(), "Cuddle or anal: Cuddle")]) == "Bench Top Hand job Cuddle", "the words of an animation, without the options that are off");
    }

    public static void Groups()
    {
        var lying = Body(default, Lying);
        var (front, back) = (Of(lying, Mark.Pussy), Of(lying, Mark.Butthole));
        WireActor Into(Vector3 at) => Body(new Vector3(0, .1f, .4f), Upright, shaft: Line(at + new Vector3(0, 0, .1f), at - new Vector3(0, 0, .05f)), travel: .05f);
        Same($"0>2:{Pussy} 1>2:{Butthole}", Guess("Test", Into(front), Into(front + new Vector3(0, .015f, 0)), lying), "two at one person don't share a spot");
        List<DpsLink> both = [new(0, 2, Pussy), new(1, 2, Butthole), new(2, 1, Mouth)];
        Check(DpsGuess.OnBodies(both, _ => true).SequenceEqual(both), "as it is on a female body");
        Check(DpsGuess.OnBodies(both, _ => false).SequenceEqual([new DpsLink(0, 2, Butthole), new DpsLink(2, 1, Mouth)]), "a male one has one of the two");
    }

    public static void ByHand()
    {
        PairAnimation Saved(string json) => JsonSerializer.Deserialize<PairAnimation>(json)!;
        Check(!Saved("{\"Dps\":[]}").DpsByHand, "one saved before without a DPS is picked for");
        var before = Saved("{\"Dps\":[{\"Giver\":0,\"Receiver\":1,\"Spot\":2}]}");
        Check(before.DpsByHand, "one saved with a DPS keeps it");
        before.Roles = [new AnimRole(), new AnimRole(), new AnimRole()];
        var copy = before.Clone();
        copy.RemoveRole(1);
        Check(copy is { DpsByHand: true, Dps.Count: 0 }, "also when its role is taken out");
        Check(Saved(JsonSerializer.Serialize(new PairAnimation { DpsByHand = true })) is { DpsByHand: true, Dps.Count: 0 }, "none by hand is kept");
    }
}
