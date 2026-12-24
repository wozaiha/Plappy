using System.Numerics;
using System.Text.Json;
using Plappy.Library;
using Plappy.Sync;
using static Plappy.Tests.DpsScenarios;
using static Plappy.Tests.Support;

namespace Plappy.Tests;

/// <summary>Which roles are turned round, over the same made-up bodies as the DPS.</summary>
internal static class FacingScenarios
{
    // A folder with kept wireframes of real mods, for the one scenario that needs them.
    private const string Wireframes = "PLAPPY_WIREFRAMES";

    // On all fours, the crotch to the back.
    private static readonly Quaternion Kneeling = Facing(-Vector3.UnitZ, Vector3.UnitY);

    private static readonly Vector3 Deep = new(0, 0, .05f), Long = new(0, 0, .1f);

    // On their back with the crotch to the front, as an author has it who makes them facing each other.
    private static readonly WireActor Away = Body(new Vector3(0, 0, .1f), Lying);

    /// <summary>Someone kneeling behind, facing the front, whose shaft goes through a place.</summary>
    private static WireActor Into(Vector3 at) => Body(new Vector3(0, .1f, -.4f), Upright, shaft: Line(at - Long, at + Deep), travel: .02f);

    /// <summary>Where a mark is once its actor is turned round about the shared spot.</summary>
    private static Vector3 Round(WireActor actor, Mark mark) => Of(actor, mark) * new Vector3(-1, 1, -1);

    // What a user may nudge a role by: each is enough to put a shaft beside the spot.
    private static readonly Placement[] Nudges = [new(0, -.04f, 0, 0), new(-.05f, 0, 0, 0), new(.07f, 0, 0, 0), new(0, 0, -.07f, 0), new(.1f, .1f, .1f, 0)];

    private static string Guess(params WireActor[] actors) => string.Join(' ', FacingGuess.Find(actors, _ => false));

    public static void Pairs()
    {
        var giver = Into(Round(Away, Mark.Pussy));
        Same("0 180", Guess(giver, Away), "made facing each other");
        Same("0 180", Guess(Away, giver), "whichever role gives");
        Same("0 180", Guess(Body(new Vector3(0, 0, -.35f), Upright, travel: .02f), Body(new Vector3(0, -.119f, .062f), Lying)), "also with no shaft posed");

        var kneeling = Body(new Vector3(0, 0, .1f), Kneeling);
        Same("0 0", Guess(Into(Of(kneeling, Mark.Pussy)), kneeling), "from behind, both face the same way");
        Same("0 0", Guess(kneeling, Into(Of(kneeling, Mark.Butthole))), "whichever role gives");
        var under = Body(new Vector3(0, -.1f, 0), Lying, shaft: Line(default, new Vector3(0, .15f, 0)));
        Same("0 0", Guess(under, Body(new Vector3(0, .238f, .033f), Upright, travel: .02f)), "sitting on it, facing the same way");
        Same("0 0", Guess(Body(new Vector3(0, 0, -.1f), Upright), Body(new Vector3(0, 0, .103f), Upright)), "spooning, no shaft posed");

        Same("0 0", Guess(Body(new Vector3(0, 0, -.2f), Upright), Body(new Vector3(0, 0, .2f), Facing(-Vector3.UnitY, Vector3.UnitZ))), "a hug");
        Same("0 0", Guess(Body(new Vector3(.4f, 0, 0), Upright), Body(new Vector3(-.4f, 0, 0), Upright)), "a dance side by side");
        Same("0 0", Guess(Into(new Vector3(0, 1, 0)), Away), "a shaft that goes nowhere either way");

        // The spot is 7 cm beside the shaft as made, and 5 once turned.
        var beside = Body(new Vector3(0, -.1f, 0), Lying, shaft: Line(new Vector3(0, 0, .06f), new Vector3(0, .15f, .06f)));
        Same("0 0", Guess(beside, Body(new Vector3(0, .238f, .023f), Upright)), "about as near both ways");
        Same("0", Guess(giver), "alone");
        Same("0 0", Guess(giver, Body(new Vector3(0, 0, .1f), Lying, race: 1201)), "never for a clip made for a body Plappy doesn't play on");
    }

    public static void Several()
    {
        var spot = Round(Away, Mark.Pussy);
        var (first, second) = (Into(spot), Into(spot + new Vector3(0, .015f, 0)));
        Same("0 0 180", Guess(first, second, Away), "only the one who is wrong");
        Same("0 180 0", Guess(first, Away, second), "in any order");
        Same("0 180 180", Guess(Away, first, second), "both, when the first is the odd one");
        Same("0 180 0", Guess(first, Away, Body(new Vector3(1.5f, 0, 0), Upright)), "someone who watches stays");
    }

    public static void Places()
    {
        var giver = Into(Round(Away, Mark.Pussy));
        var kneeling = Body(new Vector3(0, 0, .1f), Kneeling);
        var behind = Into(Of(kneeling, Mark.Pussy));
        foreach (var nudge in Nudges)
        {
            Same("0 180", Guess(giver, Away with { Place = nudge }), $"nudged by {nudge} it is still turned");
            Same("0 180", Guess(giver with { Place = nudge }, Away), $"also with the first role nudged by {nudge}");
            Same("0 0", Guess(behind, kneeling with { Place = nudge }), $"nudged by {nudge} it still isn't");
        }

        var animation = new PairAnimation { Roles = [new AnimRole { Up = .2f }, new AnimRole { Left = .05f, Up = -.04f, Forward = .1f, Lead = .5f }] };
        var placed = FacingGuess.Put(animation, [0, 180]);
        Check(placed.Roles[1] is { Left: .05f, Up: -.04f, Forward: .1f, Turn: 180, Lead: .5f }, "it is played turned, and nudged the way the user said");
        Check(animation.Roles[1] is { Left: .05f, Turn: 0, FacingByHand: false }, "the library's own stays as it is");
        Check(Placement.Of(placed.Roles[0]) == new Placement(0, .2f, 0, 0), "and so does the first role");
        var (still, moved) = (Away with { Place = new Placement(0, 0, 0, 180) }, Away with { Place = Placement.Of(placed.Roles[1]) });
        Check(Vector3.Distance(Of(moved, Mark.Pussy) - Of(still, Mark.Pussy), new Vector3(.05f, -.04f, .1f)) < 1e-5f, "so the body goes that way too");
    }

    /// <summary>A joiner's saved spot, when whoever starts it has a role that was turned round.</summary>
    public static void Hosted()
    {
        var library = Three();
        var saved = new Placement(.05f, 0, .1f, 10);
        // They start it as the third role, which is turned and nudged there.
        var theirs = Three();
        theirs.Roles[2].Left = .2f;
        var placed = FacingGuess.Put(theirs, [0, 0, 180]);
        foreach (var hosting in new[] { 0, 2 })
        {
            var (packet, host) = (Told(placed, hosting), Placement.Of(placed.Roles[hosting]));
            var played = PlayedAs.Find([library], packet, "uid1")!;
            Close(host, played.HostPlace(packet), $"where the host is, as role {hosting}");
            // From the host, then seen from the first role's spot in what really plays.
            Close(saved, saved.From(played.HostPlace(packet)).On(host), $"the saved spot is the same one, with role {hosting} hosting");
        }

        var pair = new PairAnimation { Name = "Pair", Source = "Mod", Roles = [.. Three().Roles.Take(2)] };
        var told = Told(FacingGuess.Put(pair, [0, 180]), 1);
        Close(default, PlayedAs.Find([pair], told, "uid0")!.HostPlace(told), "between two a spot is from the host, as those saved before");

        static PairAnimation Three() => new()
        {
            Name = "Three", Source = "Mod",
            Roles = [new AnimRole { Name = "A", Key = "emote/hug" }, new AnimRole { Name = "B", Key = "emote/dance" }, new AnimRole { Name = "C", Key = "emote/kiss" }],
        };

        // As the host sends it: themselves first, and everyone from their own spot.
        static HostPacket Told(PairAnimation placed, int host) => new("0123abcd", placed.Name, placed.Source, 0,
        [
            .. Enumerable.Range(0, placed.Roles.Count).OrderBy(role => role != host).Select(role => new PacketRole($"uid{role}", placed.Roles[role].Name, placed.Roles[role].Key, "", 1, "",
                Placement.Of(placed.Roles[role]).From(Placement.Of(placed.Roles[host])), 0)),
        ]);

        static void Close(Placement expected, Placement actual, string name) =>
            Check(Vector3.Distance(expected.Put(default), actual.Put(default)) < 1e-5f && Math.Abs(LineUp.Wrap((expected.Turn - actual.Turn) * MathF.PI / 180)) < 1e-5f,
                $"{name}: expected {expected}, got {actual}");
    }

    public static void ByHand()
    {
        AnimRole Saved(string json) => JsonSerializer.Deserialize<AnimRole>(json)!;
        string Held(AnimRole first, AnimRole second) => string.Join(' ', FacingGuess.Find([Into(Round(Away, Mark.Pussy)), Away with { Place = Placement.Of(second) }],
            new PairAnimation { Roles = [first, second] }.FacingHeld));

        Same("0 180", Held(new AnimRole(), Saved("{\"Turn\":0}")), "one saved before without a turn is looked at");
        var before = Saved("{\"Turn\":180}");
        Check(before.FacingByHand, "one saved turned is by hand");
        Same("0 0", Held(new AnimRole(), before), "and isn't turned again");
        Same("0 0", Held(new AnimRole(), Saved("{\"Turn\":15}")), "whatever the turn");
        Same("0 0", Held(new AnimRole(), new AnimRole { FacingByHand = true }), "as authored, by hand");
        Same("0 0", Held(new AnimRole { Turn = 180 }, new AnimRole()), "the first one turned holds the others");
        Same("0 180", Held(new AnimRole { FacingByHand = true }, new AnimRole()), "but only turned");
        Check(Saved(JsonSerializer.Serialize(new AnimRole { FacingByHand = true })) is { FacingByHand: true, Turn: 0 }, "as authored is kept");
        Check(!Saved(JsonSerializer.Serialize(new AnimRole())).FacingByHand, "automatic too");
        Check(new AnimRole { FacingByHand = true }.Clone().FacingByHand, "and copied");
    }

    public static void After()
    {
        WireActor[] made = [Into(Round(Away, Mark.Pussy)), Figure(Away, new Vector3(0, 0, 2))];
        Same(0, DpsGuess.Find(made, "Test").Count, "no DPS as made");
        var placed = FacingGuess.Put(new PairAnimation { Roles = [new AnimRole(), new AnimRole()] }, FacingGuess.Find(made, _ => false));
        var turned = made.Zip(placed.Roles, (actor, role) => actor with { Place = Placement.Of(role) }).ToList();
        Check(DpsGuess.Find(turned, "Test").SequenceEqual([new DpsLink(0, 1, 0)]), "one is seen once turned");

        const float yaw = -.7f;
        var fit = WireView.Fit(turned, yaw);
        Check(Inside(WireView.Point(turned[1], 0, 0, yaw, fit)), "the picture is framed around the turned figure");
        Check(!Inside(WireView.Point(turned[1], 0, 0, yaw, WireView.Fit(made, yaw))), "which the one as made would miss");

        static bool Inside(Vector2 at) => at is { X: >= 0 and <= 1, Y: >= 0 and <= 1 };
        // With its joints at one place, to see where the picture has them.
        static WireActor Figure(WireActor of, Vector3 joints) => of with
        {
            Clip = new WireClip
            {
                Duration = of.Clip.Duration, Race = of.Clip.Race, Posed = of.Clip.Posed, Rigged = of.Clip.Rigged, Marks = of.Clip.Marks,
                Frames = [[.. WireClip.Joints.Select(_ => joints)]],
            },
        };
    }

    /// <summary>Two real mods, by their files' hashes; left out without the folder.</summary>
    public static void Real()
    {
        if (Environment.GetEnvironmentVariable(Wireframes) is not { Length: > 0 } folder)
        {
            Console.WriteLine($"Real wireframes left out: {Wireframes} isn't set.");
            return;
        }
        Pair("0 180", "7058CCD0A4A7EF2DDD7765EA07848F3E510E53AA", "E72E55D9BD7A9DFAECF9A81EA0013072FE46A1AB", "Archback Missionary");
        Pair("0 0", "EA9DC4581A3C9626608A6DBB2CA22520BE19E9F2", "E9D7ED95FFE559AA2AF3119426858C8DA9BE070A", "Bent and Upright Doggy");

        void Pair(string expected, string one, string other, string name)
        {
            if (Read(one) is not { } first || Read(other) is not { } second)
            {
                Console.WriteLine($"{name} left out: no wireframes of it.");
                return;
            }
            Same(expected, Guess(first, second), name);
            Same(expected, Guess(second, first), $"{name}, the other way round");
            foreach (var nudge in Nudges)
                Same(expected, Guess(first, second with { Place = nudge }), $"{name}, nudged by {nudge}");
        }

        WireActor? Read(string hash)
        {
            var path = Path.Combine(folder, hash + ".plw");
            if (!File.Exists(path))
                return null;
            using var stream = File.OpenRead(path);
            return WireClip.Read(stream) is { } clip ? new WireActor(clip, default, 0) : null;
        }
    }
}
