using System.Numerics;
using Plappy.Library;
using Plappy.Sync;
using static Plappy.Tests.Support;

namespace Plappy.Tests;

internal static class SyncScenarios
{
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF01234567";

    private static HostPacket Packet(int people = 2) => new(PairPacket.NewSession(), "Hug", "Hug mod", 0,
        [.. Enumerable.Range(0, people).Select(i => new PacketRole($"uid{i}", $"Role {i}", "emote/hug", Hash, 1000 + i, string.Empty, new Placement(0, 0, i, 0), 0))]);

    public static void Packets()
    {
        var sent = Packet(3) with { Start = 1_800_000_000_123, Dps = [new DpsLink(1, 0, 2), new DpsLink(2, 1, 4)] };
        var read = PairPacket.Read(PairPacket.Write(sent)) as HostPacket;
        Check(read != null && read with { Roles = sent.Roles, Dps = sent.Dps } == sent && read.Roles.SequenceEqual(sent.Roles) && read.Dps.SequenceEqual(sent.Dps), "a host packet comes back whole");
        Check(PairPacket.Read(PairPacket.Write(sent with { Dps = [] })) is HostPacket { Dps.Count: 0, Round: 0 }, "one without a DPS");
        Check(PairPacket.Read(PairPacket.Write(sent with { Round = 4200 })) is HostPacket { Round: 4200 }, "one that repeats");
        Check(read is { Height: null } && PairPacket.Read(PairPacket.Write(sent with { Height = .0954f })) is HostPacket { Height: .0954f }, "the height of the host's shoes, when it is told");
        foreach (var stage in Enum.GetValues<JoinStage>())
        {
            var join = new JoinPacket(sent.Session, stage, "No file");
            Same(join, PairPacket.Read(PairPacket.Write(join)) as JoinPacket, $"an answer comes back whole: {stage}");
        }
        foreach (var letter in new[] { "n", "愛", "é", "🐈" })
        {
            string Long(int length) => string.Concat(Enumerable.Repeat(letter, length));
            var longest = PairPacket.Write(new HostPacket(sent.Session, Long(200), Long(200), sent.Start, [.. Enumerable.Range(0, PairPacket.MaxRoles).Select(i =>
                new PacketRole(new string((char)('a' + i), 36), "x" + Long(60), "emote/some_long_emote_name_loop", Hash, PairPacket.MaxFile,
                    "chara/human/c1801/animation/a0001/bt_common/emote/some_long_emote_name.pap", new Placement(1.2345f, 1.2345f, 1.2345f, 123.4567f), 1.2345f))])
                { Dps = [.. Enumerable.Repeat(new DpsLink(0, 1, 2), DpsLink.Most)], Round = PairPacket.MaxRound, Height = -.1234f });
            Check(longest.Length <= PairPacket.MaxLength && PairPacket.Read(longest) is HostPacket { Roles.Count: PairPacket.MaxRoles }, $"the longest packet fits and is read, named {letter}: {longest.Length}");
        }

        var good = PairPacket.Write(sent);
        foreach (var (bad, name) in new[]
        {
            ("", "nothing"), ("[]", "an array"), ("{}", "an empty object"), ("{\"v\":1", "half a packet"), (new string('x', PairPacket.MaxLength + 1), "too long"),
            (good.Replace("\"v\":2", "\"v\":1"), "an older version"), (good.Replace("emote/hug", "../../x"), "a path for a key"), (good.Replace(Hash, "zz"), "no hash"),
            (good.Replace("uid1", "uid0"), "the same person twice"), (good.Replace("1000", "-5"), "a negative size"), (good.Replace(",2,0,0]", ",9000,0,0]"), "a partner 9 km away"),
            (PairPacket.Write(sent with { Roles = [.. sent.Roles.Take(1)], Dps = [] }), "one person"),
            (PairPacket.Write(sent with { Dps = [new DpsLink(0, 3, 0)] }), "a DPS with nobody"), (PairPacket.Write(sent with { Dps = [new DpsLink(1, 1, 3)] }), "a DPS with oneself"),
            (PairPacket.Write(sent with { Dps = [new DpsLink(0, 1, 6)] }), "a DPS nowhere"), (good.Replace("[2,1,4]", "[2,1]"), "half a DPS"), (good.Replace("[2,1,4]", "7"), "no DPS at all"),
            (PairPacket.Write(sent with { Dps = [.. Enumerable.Repeat(new DpsLink(0, 1, 0), DpsLink.Most + 1)] }), "too many of them"),
            (PairPacket.Write(sent with { Round = 5 }), "a round of nothing"), (PairPacket.Write(sent with { Round = PairPacket.MaxRound + 1 }), "one without end"),
            (PairPacket.Write(sent with { Height = 9 }), "shoes 9 m high"),
        })
            Check(PairPacket.Read(bad) == null, $"refused: {name}");
        Check(PairPacket.Read(PairPacket.Write(sent with { Name = "a\nb##c" })) is HostPacket { Name: "ab# #c" }, "names are made safe to show");
    }

    public static void Session()
    {
        var packet = Packet(3);
        var host = PairSession.Invite(packet, 1000);
        var second = PairSession.Join(packet, "uid0", "uid1", 50_000)!;
        Check(PairSession.Join(packet, "uid2", "uid1", 0) == null, "only the host invites");
        Check(PairSession.Join(packet, "uid0", "stranger", 0) == null, "not without a role");

        host.Receive("uid1", new JoinPacket(packet.Session, JoinStage.Ready, ""), 0, 2000);
        host.Tick(true, 2000);
        Same(SessionStage.Preparing, host.Stage, "waits for the third");
        Check(!host.Settled, "nothing goes on before everyone said yes");
        host.Receive("uid2", new JoinPacket(packet.Session, JoinStage.Looking, ""), 0, 2100);
        Check(!host.Settled && !host.SomeoneMissing, "nor while someone still looks in their mods");
        host.Receive("uid2", new JoinPacket(packet.Session, JoinStage.Preparing, ""), 0, 2100);
        Check(host.Settled && !host.SomeoneMissing, "someone who has the file only gets ready: nothing to carry");
        host.Receive("uid2", new JoinPacket(packet.Session, JoinStage.Missing, ""), 0, 2100);
        Check(host.Settled && host.SomeoneMissing, "someone needs the file");
        host.Receive("stranger", new JoinPacket(packet.Session, JoinStage.Failed, ""), 0, 2100);
        host.Receive("uid2", new JoinPacket("ffffffff", JoinStage.Failed, ""), 0, 2100);
        Same(SessionStage.Preparing, host.Stage, "strangers and other sessions change nothing");
        host.Tick(true, 100_000);
        Same(SessionStage.Preparing, host.Stage, "a file has longer than an answer");
        host.Receive("uid2", new JoinPacket(packet.Session, JoinStage.Ready, ""), 0, 100_000);
        host.Tick(false, 100_000);
        Same(SessionStage.Preparing, host.Stage, "waits for the host's own files");
        host.Tick(true, 100_000);
        Same(100_000L + PairSession.StartDelay, host.StartAt, "starts a moment later");

        // The partner's clock is 49 s ahead; the first packet took 200 ms and the one with the start 900.
        second.Receive("uid0", packet, 49_200, 50_200);
        second.Receive("uid0", host.Packet, 49_900, 149_900);
        Same(SessionStage.Playing, second.Stage, "the partner plays");
        Same(host.StartAt + 49_200, second.StartAt, "from the same moment, by the fastest packet");
        second.Gone("uid0");
        Same(SessionStage.Ended, second.Stage, "ends with the host");
    }

    public static void Refusals()
    {
        var packet = Packet();
        var host = PairSession.Invite(packet, 0);
        host.Declined("uid1");
        Check(host is { Stage: SessionStage.Ended, Ending.Length: > 0 }, "declined");
        host = PairSession.Invite(packet, 0);
        host.Tick(true, PairSession.AnswerTime + 1);
        Same(SessionStage.Ended, host.Stage, "no answer");
        host = PairSession.Invite(packet, 0);
        host.Receive("uid1", new JoinPacket(packet.Session, JoinStage.Looking, ""), 0, 40_000);
        host.Receive("uid1", new JoinPacket(packet.Session, JoinStage.Missing, ""), 0, 41_000);
        host.Tick(true, 40_000 + PairSession.FileTime + 1);
        Same(SessionStage.Ended, host.Stage, "the file never came");
        host = PairSession.Invite(packet, 0);
        host.Gone("uid1");
        Same(SessionStage.Preparing, host.Stage, "someone who hasn't answered can't leave");
        var joiner = PairSession.Join(packet, "uid0", "uid1", 0)!;
        joiner.Receive("uid0", packet with { Start = 5, Roles = [packet.Roles[0], packet.Roles[1] with { Hash = new string('A', 40) }] }, 0, 10);
        Same(Hash, joiner.MyRole.Hash, "the file can't be changed after the invitation");
        joiner = PairSession.Join(packet, "uid0", "uid1", 0)!;
        joiner.Receive("uid0", packet with { Start = 5, Dps = [new DpsLink(0, 1, 0)] }, 0, 10);
        Check(joiner is { Stage: SessionStage.Playing, Packet.Dps.Count: 0 }, "nor can a DPS be added");
    }

    public static void Consent()
    {
        var hug = Packet() with { Session = "00000010" };
        var other = Packet() with { Session = "00000020" };
        var invitations = new Invitations();
        Check(invitations.Takes(hug, "uid0", 0x10, null), "the animation that was agreed to");
        Check(!invitations.Takes(other, "uid0", 0x10, null), "no other one under the same yes");
        var running = PairSession.Join(hug, "uid0", "uid1", 0);
        Check(!invitations.Takes(hug, "uid0", 0x10, running), "not twice");
        invitations.Over(hug.Session);
        Check(!invitations.Takes(hug, "uid0", 0x10, null) && !invitations.Takes(hug with { Start = 5 }, "uid0", 0x10, null), "not again once it was stopped");

        // uid0 and uid1 invited each other; "uid1" sent the second one.
        HostPacket From(string host, string guest, string id) => new(id, "Hug", "", 0, [hug.Roles[0] with { Uid = host }, hug.Roles[1] with { Uid = guest }]);
        var (mine, theirs) = (From("uid0", "uid1", "00000030"), From("uid1", "uid0", "00000040"));
        Check(!new Invitations().Takes(theirs, "uid1", 0x40, PairSession.Invite(mine, 0)) && new Invitations().Takes(mine, "uid0", 0x30, PairSession.Invite(theirs, 0)),
            "two invitations at once: both sides keep the same one");
        Check(new Invitations().Takes(theirs, "uid1", 0x40, PairSession.Invite(From("uid0", "uid2", "00000030"), 0)), "someone else's takes over");
    }

    public static void Phases()
    {
        Near(.5f, Phase.Target(2.5, 0, 2, true), 1e-5f, "round the loop");
        Near(1.5f, Phase.Target(-.5, 0, 2, true), 1e-5f, "before the start");
        Near(2, Phase.Target(9, 0, 2, false), 1e-5f, "a one-shot stays on its end");
        Near(.75f, Phase.Target(2.5, .25f, 2, true), 1e-5f, "a role's lead");
        Near(.1f, Phase.Error(1.95f, .05f, 2, true), 1e-5f, "the short way round");
        Near(-.1f, Phase.Error(.05f, 1.95f, 2, true), 1e-5f, "and back");
        Check(!Phase.Off(1.99f, .005f, 2, true) && Phase.Off(1, .9f, 2, true), "tolerance");
        Same(0f, Phase.Target(1, 0, 0, true), "no clip");
        Same((0, 1.5), Phase.Round(1.5, 2), "the first round");
        Same((3, .5), Phase.Round(6.5, 2), "a later one");
        Same((0, -1.0), Phase.Round(-1, 2), "before the start there is none");
        Same((0, 9.0), Phase.Round(9, 0), "a loop has none");
    }

    /// <summary>
    /// A game that draws you turned by a part of the asked degrees and moves you along a forward of its own, <paramref name="late"/> ms after it was
    /// asked. For the first half second you both turn, by <paramref name="turning"/> and <paramref name="hostTurning"/>, as an emote does it. Run
    /// for six seconds, or until it fails.
    /// </summary>
    private static (int Sent, float Off, float TurnOff, LineUpStep End) Simulate(float gain, float forward, Vector3 start, float yaw, Vector3 target, float targetYaw, int late = 0,
        float turning = 0, float hostTurning = 0, bool takes = true)
    {
        var solver = new LineUp();
        var asked = new List<(long When, float Turn, Vector3 Offset)> { (long.MinValue, 0, Vector3.Zero) };
        for (long now = 0; ; now += 16)
        {
            var turned = Math.Min(now / 500f, 1);
            var (faces, hostFaces) = (yaw + turning * turned, targetYaw + hostTurning * turned);
            var shown = asked.Last(ask => ask.When == long.MinValue || takes && ask.When + late <= now);
            var drawnYaw = faces + shown.Turn * gain * MathF.PI / 180;
            var at = start + Vector3.Transform(shown.Offset, Quaternion.CreateFromAxisAngle(Vector3.UnitY, forward + faces - yaw));
            var step = solver.Next(at, drawnYaw, faces, target, hostFaces, now);
            if (step == LineUpStep.Send)
                asked.Add((now, solver.Turn, solver.Offset));
            if (step == LineUpStep.Failed || now > 6000)
                return (asked.Count - 1, Vector3.Distance(at, target), Math.Abs(LineUp.Wrap(hostFaces - drawnYaw)) * 180 / MathF.PI, step);
        }
    }

    public static void LinesUp()
    {
        foreach (var (gain, forward, name) in new[] { (1f, .7f, "as documented"), (-1f, .7f, "turning the other way"), (1f, 2.9f, "another forward") })
        {
            var (passes, off, turnOff, end) = Simulate(gain, forward, new Vector3(3, 0, 1), .7f, new Vector3(1.5f, .2f, 2), -2.8f);
            Check(end == LineUpStep.Done && off <= LineUp.Tolerance && turnOff <= LineUp.TurnTolerance, $"{name}: {end} after {passes}, {off} m and {turnOff} degrees off");
        }
        // Face to face, so half a turn is needed: sent twice, it would cancel out.
        foreach (var late in new[] { 0, 50, 120, 200, 300, 500 })
            foreach (var (turning, hostTurning) in new[] { (0f, 0f), (.5f, 0f), (0f, .7f), (-.6f, .7f) })
            {
                var (sent, off, turnOff, end) = Simulate(1, .7f, new Vector3(.6f, 0, .6f), .7f, Vector3.Zero, .7f + MathF.PI, late, turning, hostTurning);
                Check(end == LineUpStep.Done && off <= .01f && turnOff <= 1, $"{late} ms late, turning {turning} and {hostTurning}: {end} after {sent}, {off} m and {turnOff} degrees off");
            }
        Check(Simulate(1, .7f, new Vector3(.6f, 0, .6f), .7f, Vector3.Zero, .7f + MathF.PI, takes: false) is (<= 3, _, _, LineUpStep.Failed), "nothing it sends does anything");
        Same(LineUpStep.Failed, Simulate(1, 0, new Vector3(10, 0, 0), 0, Vector3.Zero, 0).End, "too far to move");
        var (at, yaw) = LineUp.Spot(new Vector3(1, 0, 1), MathF.PI / 2, new Placement(0, 0, 1, 180));
        Check(Vector3.Distance(at, new Vector3(2, 0, 1)) < 1e-5f && Math.Abs(LineUp.Wrap(yaw + MathF.PI / 2)) < 1e-5f, "a role in front of the host, facing back");
        var (first, second) = (new Placement(.3f, .1f, -.5f, 40), new Placement(-1, 0, .7f, 170));
        var spot = LineUp.Spot(new Vector3(4, 1, -2), .6f, first);
        var other = LineUp.Spot(spot.At, spot.Yaw, second.From(first));
        var direct = LineUp.Spot(new Vector3(4, 1, -2), .6f, second);
        Check(Vector3.Distance(other.At, direct.At) < 1e-4f && Math.Abs(LineUp.Wrap(other.Yaw - direct.Yaw)) < 1e-4f, "the same spots whoever starts");
    }

    public static void Places()
    {
        var (host, hostYaw) = (new Vector3(4, 1, -2), 2.6f);
        var place = new Placement(.3f, .1f, -.5f, -140);
        var (at, yaw) = LineUp.Spot(host, hostYaw, place);
        Close(place, Placement.Between(host, hostYaw, at, yaw), "a spot in the world and back");
        var role = new Placement(-1, .2f, .7f, 170);
        Close(place, place.On(role).From(role), "from the host's role and back");

        // As Simple Heels draws it: the offset goes along with the way the body is drawn.
        var (offset, turn) = LineUp.Shift(host, .4f, at, yaw);
        var drawn = .4f + turn * MathF.PI / 180;
        Check(Vector3.Distance(at, host + Vector3.Transform(offset, Quaternion.CreateFromAxisAngle(Vector3.UnitY, drawn))) < 1e-4f && Math.Abs(LineUp.Wrap(drawn - yaw)) < 1e-4f, "an offset that puts you there");

        var packet = Packet(3);
        var join = new JoinPacket(packet.Session, JoinStage.Ready, "") { Place = place };
        Close(place, (PairPacket.Read(PairPacket.Write(join)) as JoinPacket)?.Place ?? default, "someone who joined tells where they stand");
        Check(!PairPacket.Write(join with { Place = null }).Contains("\"o\""), "and nothing while it is the host's spot");
        var told = PairPacket.Write(join);
        foreach (var (bad, name) in new[]
        {
            (PairPacket.Write(join with { Place = new Placement(9, 0, 0, 0) }), "9 m away"), (PairPacket.Write(join with { Place = new Placement(0, 0, 0, 999) }), "turned too far"),
            (told.Replace("-140]", "-140,1]"), "five numbers"), (told.Replace("[0.3,", "[\"x\","), "a word"), (told[..told.IndexOf("\"o\"", StringComparison.Ordinal)] + "\"o\":7}", "no list"),
        })
            Check(PairPacket.Read(bad) == null, $"refused: {name}");

        var hosting = PairSession.Invite(packet, 0);
        var other = PairSession.Join(packet, "uid0", "uid2", 0)!;
        hosting.Receive("uid1", join, 0, 10);
        hosting.Receive("uid2", join with { Place = null }, 0, 10);
        Same(place, hosting.Packet.Roles[1].Place, "the host takes it");
        hosting.Tick(true, 20);
        other.Receive("uid0", hosting.Packet, 0, 30);
        Same(place, other.Packet.Roles[1].Place, "and tells the third");
        var later = place with { Up = .4f };
        hosting.Receive("uid1", join with { Place = later }, 0, 5000);
        var start = other.StartAt;
        other.Receive("uid0", hosting.Packet, 0, 5010);
        Check(other.Packet.Roles[1].Place == later && other.StartAt == start && other.Stage == SessionStage.Playing, "also while it plays, and nothing else changes");
        hosting.Stands(.0954f);
        other.Receive("uid0", hosting.Packet, 0, 5020);
        Check(other.Packet.Height == .0954f && other.StartAt == start, "the host's shoes too");
        var told2 = hosting.Packet;
        hosting.Stands(.0955f);
        Check(ReferenceEquals(told2, hosting.Packet), "the same height isn't told again");
        other.Stands(1);
        Same(.0954f, other.Packet.Height, "only the host says how high");

        void Close(Placement expected, Placement actual, string name) =>
            Check(Vector3.Distance(new Vector3(expected.Left, expected.Up, expected.Forward), new Vector3(actual.Left, actual.Up, actual.Forward)) < 2e-4f &&
                Math.Abs(LineUp.Wrap((expected.Turn - actual.Turn) * MathF.PI / 180)) < 1e-3f, $"{name}: expected {expected}, got {actual}");
    }

    public static void Shoes()
    {
        // As Simple Heels 0.11.1.14 tells it: moved by hand 30 cm up and a metre aside.
        const string report = """
            {"TempOffset":{"X":1.0,"Y":0.3,"Z":0.0,"R":0.5},"DefaultOffset":0.0954,"EmoteConfigs":[
            {"Emote":{"e":1,"c":0},"LinkedEmotes":[{"e":1,"c":1},{"e":1,"c":2}],"Offset":{"X":0.0,"Y":0.02,"Z":0.0},"Rotation":0.0,"RelativeOffset":false},
            {"Emote":{"e":7,"c":0},"Offset":{"X":0.0,"Y":0.02,"Z":0.0},"Rotation":0.0,"RelativeOffset":true}]}
            """;
        Same(.0954f, HeelsReport.Height(report, null), "standing: the shoes, not the offset set by hand");
        Same(.0954f, HeelsReport.Height(report, (9, 0)), "in an emote without an offset of its own");
        Same(0f, HeelsReport.Height(report, (1, 0)), "in a pose with one, which takes the shoes' place");
        Same(0f, HeelsReport.Height(report, (1, 2)), "and one linked to it");
        Same(.0954f, HeelsReport.Height(report, (1, 3)), "but not another pose");
        Same(.0954f, HeelsReport.Height(report, (7, 0)), "one that goes on top of the shoes'");
        foreach (var bad in new[] { "", "[]", "{}", "{\"DefaultOffset\":\"x\"}" })
            Same(0f, HeelsReport.Height(bad, (1, 0)), $"nothing to read: {bad}");
    }

    public static void Wires()
    {
        var clip = new WireClip
        {
            Duration = 2, Race = 1401, Posed = true, Rigged = true,
            Marks = [.. Enumerable.Range(0, 4).Select(frame => Enumerable.Range(0, (int)Mark.Count).Select(mark => new Vector3(mark * .1f, frame, 0)).ToArray())],
            Frames = [.. Enumerable.Range(0, 4).Select(frame => Enumerable.Range(0, WireClip.Joints.Length).Select(joint => new Vector3(frame, joint * .1f, 0)).ToArray())],
        };
        Near(.5f, clip.At(0, .25f).X, 1e-4f, "between two frames");
        Near(1.5f, clip.At(0, 1.75f).X, 1e-4f, "from the last back to the first");
        var stream = new MemoryStream();
        clip.Write(stream);
        stream.Position = 0;
        var read = WireClip.Read(stream)!;
        Near(clip.At(5, .6f).Y, read.At(5, .6f).Y, 1e-3f, "saved and read");
        Check(read is { Race: 1401, Posed: true, Rigged: true } && Vector3.Distance(clip.At(Mark.Mouth, .6f), read.At(Mark.Mouth, .6f)) < 1e-3f, "with its marks");
        var older = stream.ToArray();
        older[3] = (byte)'1';
        Check(WireClip.Read(new MemoryStream(older)) == null, "one kept by an older version is made again");
        Check(WireClip.Read(new MemoryStream([1, 2, 3])) == null && WireClip.Read(new MemoryStream(stream.ToArray()[..^4])) == null, "a damaged file");
        Check(WireClip.Lines.All(line => line.From < WireClip.Joints.Length && line.To < WireClip.Joints.Length), "every line has its joints");

        WireActor[] actors = [new(clip, default, 0), new(clip, new Placement(1, 0, .5f, 180), 0)];
        var fit = WireView.Fit(actors, .8f);
        var inside = actors.All(actor => Enumerable.Range(0, WireClip.Joints.Length).All(joint => Enumerable.Range(0, 20).All(step =>
        {
            var point = WireView.Point(actor, joint, step * .1f, .8f, fit);
            return point is { X: >= 0 and <= 1, Y: >= 0 and <= 1 };
        })));
        Check(inside, "both figures stay in the picture");
    }
}
