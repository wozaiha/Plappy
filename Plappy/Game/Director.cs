using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Plappy.Library;
using Plappy.Sync;

namespace Plappy.Game;

/// <summary>
/// Runs one animation at a time: on you alone, on you and partners spawned in GPose, or shared with people Slappy is connected to. Shared, it
/// invites them, waits until everyone has their files, starts everybody at once and stops with the first who moves. Framework thread only.
/// </summary>
internal sealed unsafe partial class Director(Configuration config, LibraryStore library, EmoteBook book, PenumbraLink penumbra, ModLibrary mods, SlappyLink slappy, HeelsLink heels, PartnerLook looks,
    ActorPlayer player, PartnerSpawner spawner, GroundSit ground, MoveKeys keys, IObjectTable objects, IClientState client, ICondition conditions, ITargetManager targets, IPluginLog log)
{
    private enum Kind
    {
        Solo,
        GPose,
        Shared,
    }

    // Moving farther than this from where it began ends it. An emote or Simple Heels never moves you.
    private const float MovedAway = .1f;
    private const long FailureShown = 4000, CarrierRepeat = 9000, FindRepeat = 1500, SendRetry = 6000, HeightRepeat = 500;
    // Emotes hardly anyone plays, whose files stand in for a partner's while the sync plugins carry them. Upper body ones: they play over a
    // pose without ending it.
    private static readonly string[] Carriers = ["emote/u_make_act", "emote/u_act_emot04", "emote/u_act_emot07", "emote/u_act_emot14", "emote/u_act_emot19"];

    // Names the game would allow a player (two letters at least in each): Glamourer knows nobody by another.
    private static readonly string[] SpawnNames = ["Plappy One", "Plappy Two", "Plappy Three", "Plappy Four", "Plappy Five"];

    private Stage? stage;
    private Kind kind;
    private PairSession? session;
    private OwnEmote? own;
    private bool ownFailed;
    private Vector3 began;
    private bool startedOn;
    private long begunAt;
    private long startAt;
    // Seconds until an emote that plays once is over (0 for a loop), and whether it then starts over.
    private double length;
    private bool repeats;
    private int round;
    private LineUp? lineUp;
    private bool linedUp;
    private bool lineUpFailed;
    private string sent = string.Empty;
    private (int Token, string[] Uids)? relay;
    private long relayUntil;
    private long unsentSince;
    private readonly Invitations invitations = new();
    private long nextCarrier;
    private long nextHeight;
    private readonly Dictionary<string, Task<(string, IReadOnlyDictionary<string, string>)?>> finding = [];
    private readonly HashSet<string> carriersOn = [];
    // By the places in the stage's people; each leaves the list as it starts.
    private readonly List<DpsLink> dps = [];
    private bool dpsGuessed;
    private (Guid Collection, string Tag)? carrierMod;

    /// <summary>What plays, or is about to.</summary>
    public string? Title { get; private set; }

    /// <summary>The library's entry, when it was started from here.</summary>
    public string? PlayingId { get; private set; }

    public bool Active => stage != null;

    public bool Started => startedOn;

    public bool Shared => session != null;

    /// <summary>What it is waiting for, or how the last one ended.</summary>
    public string Status { get; private set; } = string.Empty;

    public bool StatusIsProblem { get; private set; }

    /// <summary>Something about a shared animation to know also with the window closed, and whether it is a problem.</summary>
    public event Action<string, bool>? Notice;

    public IReadOnlyList<Participant> People => stage?.People ?? [];

    /// <summary>Seconds into the animation; for the picture job.</summary>
    public double Elapsed => startedOn ? (Now - startAt) / 1000.0 : 0;

    /// <summary>Moves everyone to <paramref name="seconds"/> into the animation; for the picture job.</summary>
    public void SkipTo(double seconds)
    {
        if (startedOn && session == null)
            startAt = Now - (long)(seconds * 1000);
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Your own object index: in GPose, your copy there.</summary>
    public int YourIndex()
    {
        if (!client.IsGPosing)
            return objects.LocalPlayer == null ? -1 : 0;
        var name = objects.LocalPlayer?.Name.TextValue;
        var byName = -1;
        for (var index = 200; index < 240; index++)
        {
            if (player.At(index) == null || spawner.At(index) != null)
                continue;
            if (penumbra.ParentOf(index) == 0)
                return index;
            if (byName < 0 && name != null && objects[index]?.Name.TextValue == name)
                byName = index;
        }
        return byName;
    }

    /// <summary>The files a role needs on someone's body, or why there are none.</summary>
    public (RoleFiles? Files, string Problem) FilesFor(AnimRole role, Race race, Race? partner)
    {
        if (mods.Root is not { } root || mods.Mod(role.Mod) is not { } mod)
            return (null, $"The mod for {role.Name} isn't installed any more.");
        var current = penumbra.CollectionOf(0) is { } collection ? penumbra.Options(collection, role.Mod) : null;
        try
        {
            var files = OptionPick.Files(mod, Path.Combine(root, role.Mod), role, race, partner, current);
            return files == null ? (null, $"{mod.Name} has no animation for {role.Name}.")
                : !File.Exists(files.Main) ? (null, $"{mod.Name} is missing a file.")
                : book.Timeline(files.Key) == null ? (null, $"The game has no animation called {files.Key}.")
                : (files, string.Empty);
        }
        catch (ArgumentException e)
        {
            log.Warning(e, $"A path of {role.Mod} isn't one.");
            return (null, $"{mod.Name} has a broken file path.");
        }
    }

    /// <summary>Plays one role on you alone; why not, or null.</summary>
    public string? PlaySolo(PairAnimation animation, int role) => Begin(animation, Kind.Solo, role, [], null);

    /// <summary>Plays it on your GPose copy and spawned partners, with these DPS or without; why not, or null.</summary>
    public string? PlayInGPose(PairAnimation animation, int role, DpsPlan? plan) => spawner.Problem ?? Begin(animation, Kind.GPose, role, [], plan);

    /// <summary>Invites people to it: <paramref name="partners"/> holds who takes each role, null for yours.</summary>
    public string? Invite(PairAnimation animation, int role, IReadOnlyList<Peer?> partners, DpsPlan? plan)
    {
        if (client.IsGPosing)
            return "Leave GPose first, then invite your partner.";
        if (slappy.Self == null)
            return "Slappy & Grabby isn't connected.";
        if (partners.Count != animation.Roles.Count || partners.Where((peer, i) => i != role).Any(peer => peer == null))
            return "Pick someone for every role.";
        if (partners.Where((_, i) => i != role).Select(peer => peer!.Uid).Distinct().Count() != partners.Count - 1)
            return "Everyone can take one role only.";
        return Begin(animation, Kind.Shared, role, partners, plan);
    }

    private string? Begin(PairAnimation animation, Kind how, int role, IReadOnlyList<Peer?> partners, DpsPlan? plan)
    {
        if (!penumbra.Ready)
            return "Penumbra isn't running.";
        if (animation.Roles.Count == 0 || role < 0 || role >= animation.Roles.Count)
            return "This animation has no roles.";
        if (how != Kind.GPose && Blocked() is { } busy)
            return busy;
        Stop();
        var you = YourIndex();
        if (ActorPlayer.Body(player.At(you)) is not { } race)
            return you < 0 ? "Your character isn't here yet." : "Only adult player characters can take part.";
        var mine = Placement.Of(animation.Roles[role]);
        // You first: whoever starts is the one the others line up with.
        var order = Enumerable.Range(0, animation.Roles.Count).OrderBy(i => i != role).ToList();
        if (how == Kind.Solo)
            order.RemoveRange(1, order.Count - 1);
        var races = order.Select(i => i == role ? race : how == Kind.Shared ? ActorPlayer.Body(player.At(partners[i]!.Index)) : null).ToList();
        if (how == Kind.Shared && races.IndexOf(null) is >= 0 and var missing)
            return $"{partners[order[missing]]!.Name} isn't near you, or can't take part (adult player characters only).";
        var source = how == Kind.GPose ? Source(you) : -1;
        if (how == Kind.GPose && ActorPlayer.Body(player.At(source)) is var body)
        {
            if (body == null)
                return "The partner can only be copied from an adult player character.";
            for (var i = 1; i < races.Count; i++)
                races[i] = body;
        }

        var making = new Stage(book, penumbra, looks, player, objects, log);
        var packets = new List<PacketRole>();
        for (var i = 0; i < order.Count; i++)
        {
            var part = animation.Roles[order[i]];
            var (files, problem) = FilesFor(part, races[i]!, order.Count > 1 ? races[i == 0 ? 1 : 0] : null);
            if (files == null)
                return problem;
            var peer = how == Kind.Shared && i > 0 ? partners[order[i]] : null;
            var person = new Participant
            {
                Uid = how != Kind.Shared ? string.Empty : i == 0 ? slappy.Self! : peer!.Uid,
                Name = i == 0 ? "You" : peer?.Name ?? part.Name,
                Key = files.Key,
                Place = Placement.Of(part).From(mine),
                Lead = part.Lead - animation.Roles[role].Lead,
                You = i == 0,
                Spawn = how == Kind.GPose && i > 0 ? SpawnNames[i - 1] : null,
                Index = i == 0 ? you : peer?.Index ?? -1,
                Files = files,
            };
            making.Add(person);
            if (how != Kind.Shared)
                continue;
            if (peer != null && Stage.Anchor(player.At(you), 0, out var yaw) is { } at && Stage.Place(player.At(peer.Index), out _) is { } there &&
                Vector3.Distance(there, LineUp.Spot(at, yaw, person.Place).At) > LineUp.Reach)
                return $"{peer.Name} is too far away. Stand closer together first.";
            if (ModLibrary.Hash(files.Main) is not { } hash)
                return "An animation file couldn't be read.";
            packets.Add(new PacketRole(person.Uid, part.Name, files.Key, hash, new FileInfo(files.Main).Length, string.Empty, person.Place, person.Lead));
        }

        stage = making;
        Start(how, animation.Name);
        PlayingId = animation.Id;
        if (how != Kind.GPose)
            Enter(animation, role);
        length = Length(making);
        repeats = length > 0 && (how == Kind.GPose || config.Repeat);
        if (plan is { Guessed: false } || plan != null && making.People.All(person => ForAdults(person.Files!.Main)))
        {
            var links = plan.Links.Where(link => link.Fits(order.Count)).Take(DpsLink.Most)
                .Select(link => link with { Giver = order.IndexOf(link.Giver), Receiver = order.IndexOf(link.Receiver) });
            dps.AddRange(plan.Guessed ? DpsGuess.OnBodies(links, person => races[person]!.Female) : links);
            dpsGuessed = plan.Guessed;
        }
        if (how == Kind.GPose)
        {
            looks.Begin();
            foreach (var partner in making.People.Skip(1))
            {
                partner.Index = spawner.Make(player.At(source), partner.Spawn!);
                if (partner.Index < 0)
                    return Fail("A partner couldn't be spawned: there is no room for another actor.");
                penumbra.SetParent(partner.Index, client.IsGPosing && penumbra.ParentOf(source) is >= 0 and var parent ? parent : source);
            }
        }
        if (how != Kind.Shared)
            return null;
        session = PairSession.Invite(new HostPacket(PairPacket.NewSession(), animation.Name, animation.Source, 0, packets) { Dps = [.. dps], Round = repeats ? (int)(length * 1000) : 0, Height = ShoeHeight() }, Now);
        return Tell() is { } why ? Fail(why) : null;
    }

    /// <summary>
    /// Whether a clip was made on a body Plappy plays on. The guess has seen the clips for your body; someone else's may get another version.
    /// </summary>
    private static bool ForAdults(string pap)
    {
        try { return Race.Of(Havok.PapRace(File.ReadAllBytes(pap))) != null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    /// <summary>The body that will play a role, when it is known: yours, your partner's, or in GPose the one they are copied from.</summary>
    public Race? BodyFor(bool you, Peer? partner) => ActorPlayer.Body(player.At(you ? YourIndex() : client.IsGPosing ? Source(YourIndex()) : partner?.Index ?? -1));

    private void Start(Kind how, string title)
    {
        kind = how;
        Title = title;
        PlayingId = null;
        ForgetEntry();
        BeginOwn();
        (length, repeats, round) = (0, false, 0);
        startedOn = false;
        begunAt = Now;
        lineUp = null;
        linedUp = false;
        lineUpFailed = false;
        unsentSince = 0;
        // Someone who joins is lined up from no offset, not from one they moved themselves by before.
        if (Joined)
            heels.Reset();
        began = player.At(0) is var character && character != null ? character->GameObject.Position : default;
        Say("Getting ready…");
    }

    private void BeginOwn() => (own, ownFailed) = (new OwnEmote(book), !config.RealEmotes || kind == Kind.GPose);

    /// <summary>Why your character can't take part now, or null. Not for GPose, where only copies play.</summary>
    private string? Blocked() => client.IsPvPExcludingDen ? "Animations don't play in PvP."
        : conditions[ConditionFlag.InCombat] ? "Animations don't play in combat."
        : conditions.Any(ConditionFlag.Unconscious, ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene,
            ConditionFlag.WatchingCutscene78, ConditionFlag.Crafting, ConditionFlag.PreparingToCraft, ConditionFlag.Gathering, ConditionFlag.Fishing, ConditionFlag.Performing)
            ? "Your character is busy." : null;

    /// <summary>Seconds until everyone's emote is over; 0 when one of them loops, is a still, or isn't known here.</summary>
    private double Length(Stage on)
    {
        var longest = 0.0;
        foreach (var person in on.People)
        {
            if (person.Files is not { } files || AnimPaths.PoseOf(person.Key).Posture != Posture.Emote || book.Timeline(person.Key) is not { Loops: false } || player.Length(files.Main) is not (> 0 and var clip))
                return 0;
            longest = Math.Max(longest, clip - person.Lead);
        }
        // In whole milliseconds, as the others are told.
        return (int)(longest * 1000) is >= PairPacket.MinRound and <= PairPacket.MaxRound and var whole ? whole / 1000.0 : 0;
    }

    /// <summary>The actor a spawned partner is copied from: your target (its GPose copy), else you.</summary>
    private int Source(int you)
    {
        if (config.Partner != PartnerSource.Target)
            return you;
        return (targets.GPoseTarget ?? targets.Target)?.ObjectIndex is { } index && index != you ? index : you;
    }

    public void Tick()
    {
        var now = Now;
        slappy.Tick(now);
        if (slappy.Peers.Any(peer => peer.Ready))
            mods.Index();
        if (relayUntil != 0 && now > relayUntil && session == null)
            EndRelay();
        if (stage == null)
            return;
        try { Advance(stage, now); }
        catch (Exception e)
        {
            log.Error(e, "The animation stopped.");
            Fail("Something went wrong; see the log.");
        }
    }

    private void Advance(Stage on, long now)
    {
        if (kind == Kind.GPose && !client.IsGPosing || player.At(kind == Kind.GPose ? on.People[0].Index : 0) == null)
        {
            Finish(string.Empty);
            return;
        }
        // It goes on by itself while GPose is open: its copies there are the player's to pose. Nothing can begin there, though.
        if (kind != Kind.GPose && client.IsGPosing)
        {
            if (startedOn)
                Hold(on);
            else
                Finish("Stopped: you opened GPose.", true, "Your partner is in GPose.");
            return;
        }
        if (kind != Kind.GPose && Blocked() is { } busy)
        {
            Finish(busy, true, "Your partner is busy.");
            return;
        }
        if (kind != Kind.GPose && (Vector3.Distance(player.At(0)->GameObject.Position, began) > MovedAway || player.Holds(0) && keys.Pressed))
        {
            Finish("Stopped: you moved.", tell: "Your partner moved.");
            return;
        }
        if (kind == Kind.Shared && !Follow(on, now))
            return;
        if (kind == Kind.GPose && !Spawned(on))
            return;
        // From here on Slappy leaves these alone; while an invitation is open, nothing is Plappy's yet.
        if (session is not { Host: true } || session.Invited.All(person => person.Answer != null))
            Hold(on);
        // Shared, nothing goes on anyone before everyone said yes and looked in their own mods: what they find decides whether the host has
        // to carry a file.
        var go = session == null || (session.Host ? session.Settled : LookedUp(on));
        if (go)
        {
            SitDown(on);
            on.Prepare(now);
        }
        if (on.People.FirstOrDefault(person => person.State == Readiness.Failed) is { } failed && (failed.You || kind != Kind.Shared))
        {
            Fail(failed.You ? failed.Problem : $"{failed.Name}: {failed.Problem}");
            return;
        }
        var you = on.You!;
        if (go)
            PutSaved(you);
        // Once started, the line-up goes on in Position: the host needn't hear of it.
        var ready = go && you.State == Readiness.Ready && Posed(you, now) && (startedOn || Placed(on, now));
        if (session != null)
        {
            Carry(you, now);
            if (!session.Host)
                Answer(ready ? JoinStage.Ready : !go ? JoinStage.Looking : you.Files == null ? JoinStage.Missing : JoinStage.Preparing, string.Empty);
            session.Tick(ready, now);
            if (session.Host && now >= nextHeight)
            {
                nextHeight = now + HeightRepeat;
                session.Stands(ShoeHeight());
            }
            // A sync plugin putting someone on anew has Slappy lose them for a moment.
            if (Tell() is not { } unsent)
                unsentSince = 0;
            else if (unsentSince == 0)
                unsentSince = now;
            else if (now - unsentSince > SendRetry)
            {
                Fail(unsent);
                return;
            }
            if (session.Stage == SessionStage.Ended)
            {
                Finish(session.Ending, session.Ending.Length > 0);
                return;
            }
            if (session.Stage == SessionStage.Preparing)
            {
                Say(session.Host
                    ? session.Invited.FirstOrDefault(person => person.Answer != JoinStage.Ready) is { } waiting
                        ? waiting.Answer switch
                        {
                            null => $"Waiting for {NameOf(waiting.Uid)} to accept…",
                            JoinStage.Looking => $"{NameOf(waiting.Uid)} is looking for the animation in their mods…",
                            JoinStage.Missing => $"{NameOf(waiting.Uid)} is getting the animation from you…",
                            _ => $"{NameOf(waiting.Uid)} is getting ready…",
                        }
                        : "Getting ready…"
                    : !go ? "Looking for the animation in your mods…"
                    : you.Files == null ? "Getting the animation from your partner…" : "Waiting for everyone…");
                return;
            }
            startAt = session.StartAt;
        }
        else if (!startedOn)
        {
            if (!ready || !on.Ready)
                return;
            startAt = now;
        }
        if (now < startAt)
            return;
        if (!startedOn)
        {
            startedOn = true;
            Say(string.Empty);
        }
        var (rounds, elapsed) = Phase.Round((now - startAt) / 1000.0, length);
        if (rounds != round)
        {
            if (!repeats)
            {
                Finish(string.Empty);
                return;
            }
            round = rounds;
            BeginOwn();
        }
        var key = OwnKey(you);
        if (!ownFailed && AnimPaths.PoseOf(key).Posture == Posture.Emote && !Wanted(you))
            ownFailed = !own!.Step(player.At(0), key, now);
        on.Play(elapsed, now, kind == Kind.GPose);
        Position(on, now);
        StartDps(on);
    }

    private void Hold(Stage on) => slappy.Hold([.. on.People.Where(person => person.Index >= 0).Select(person => person.Index)]);

    /// <summary>
    /// Has Slappy start the DPS that goes with the animation, one a tick, once the two are drawn. Between live players one of them starts it and
    /// their Slappy asks the other: the host when they are in it, else the one giving, who is asked first since it was the host's idea.
    /// </summary>
    private void StartDps(Stage on)
    {
        if (dps.Find(link => Drawn(on.People[link.Giver]) && Drawn(on.People[link.Receiver])) is not { } link)
            return;
        dps.Remove(link);
        var (giver, receiver) = (on.People[link.Giver], on.People[link.Receiver]);
        string? why = null;
        if (kind == Kind.GPose)
            why = slappy.PoseDps(giver.Index, receiver.Index, link.Spot);
        else if ((link.Receiver == 0 ? receiver : giver).You)
            why = slappy.StartDps((giver.You ? receiver : giver).Index, link.Spot, receiver.You, !session!.Host);
        if (why != null)
        {
            // One nobody asked for is no problem of theirs when it doesn't start: said, but no warning.
            Say($"DPS: {why}", !dpsGuessed);
            if (kind == Kind.Shared && !dpsGuessed)
                Notice?.Invoke(Status, true);
        }

        bool Drawn(Participant person) => person.Index >= 0 && ActorPlayer.Skeleton(player.At(person.Index)) != null;
    }

    /// <summary>Whether your body plays the role's clip, or the one leading into it.</summary>
    private bool Wanted(Participant you) => stage!.Shows(you);

    /// <summary>What you really do for the role: its own emote or pose, or the ground sit that stands in for it.</summary>
    private static string OwnKey(Participant you) => you.Ground != null ? GroundSit.Key : you.Key;

    /// <summary>Settles who takes the ground sit, before their files go on. Not in GPose, where nobody else looks.</summary>
    private void SitDown(Stage on)
    {
        if (kind == Kind.GPose)
            return;
        foreach (var person in on.People)
        {
            if (person.GroundAsked || person.Files is not { } files || person.Index < 0 || ActorPlayer.Skeleton(player.At(person.Index)) == null)
                continue;
            person.GroundAsked = true;
            if ((!person.You || config.RealEmotes) && ground.Needed(player.At(person.Index), person.Key, person.You))
                person.Ground = ground.Copy(files.Main);
        }
    }

    /// <summary>A numbered pose takes a moment to reach, so it is done before the start; whether you are in it, or never will be.</summary>
    private bool Posed(Participant you, long now)
    {
        if (ownFailed || AnimPaths.PoseOf(OwnKey(you)).Posture == Posture.Emote || Wanted(you))
            return true;
        ownFailed = !own!.Step(player.At(0), OwnKey(you), now);
        return ownFailed;
    }

    /// <summary>
    /// Someone who joined moves onto their spot with Simple Heels; whether that is done, or can't be. It moves nobody who only stands, and
    /// forgets the offset with another emote, so a pose is lined up before the start and an emote once it plays: there everyone also turns to
    /// their target as it begins, so this goes on watching.
    /// </summary>
    private bool Placed(Stage on, long now)
    {
        if (moving || lineUpFailed || session is not { Host: false } || !config.LineUp || lineUp == null && !heels.Ready)
            return true;
        var you = on.You!;
        if (!startedOn && (linedUp || AnimPaths.PoseOf(OwnKey(you)).Posture == Posture.Emote))
            return true;
        if (startedOn && !Wanted(you))
            return false;
        var character = player.At(you.Index);
        if (character->Mode is not (CharacterModes.EmoteLoop or CharacterModes.InPositionLoop))
            return true;
        if (Stage.Place(character, out var yaw) is not { } at || Host(out var hostYaw) is not { } hostAt)
            return false;
        lineUp ??= new LineUp();
        var (spot, turn) = LineUp.Spot(hostAt, hostYaw, you.Place);
        switch (lineUp.Next(at, yaw, character->GameObject.Rotation, spot, turn, now))
        {
            case LineUpStep.Send:
                heels.Put(lineUp.Offset, lineUp.Turn);
                return linedUp = false;
            case LineUpStep.Wait:
                return linedUp = false;
            case LineUpStep.Failed:
                log.Information("The line-up with Simple Heels didn't work out; you are only placed on the screens of those taking part.");
                lineUpFailed = true;
                heels.Reset();
                return true;
        }
        return linedUp = true;
    }

    private void Position(Stage on, long now)
    {
        if (kind == Kind.Solo)
            return;
        var host = kind == Kind.GPose ? on.People[0] : on.People.First(person => person.Uid == session!.HostUid);
        if (kind == Kind.Shared)
        {
            var placed = Placed(on, now);
            on.PlaceAll(host, session!.Packet.Height, !placed || heels.Set || config.LineUp && session.Host, config.LineUp, now);
            return;
        }
        if (Stage.Place(player.At(host.Index), out var yaw) is not { } at)
            return;
        foreach (var person in on.People.Skip(1))
            if (Stage.Place(player.At(person.Index), out var theirs) is { } here && LineUp.Spot(at, yaw, person.Place) is var (spot, turn) &&
                (Vector3.Distance(here, spot) > .002f || Math.Abs(LineUp.Wrap(turn - theirs)) > .002f))
                PartnerSpawner.Move(player.At(person.Index), spot, turn);
    }

    /// <summary>Waits for the spawned partners to be drawn, and for what they will wear to be read; whether they are all there.</summary>
    private bool Spawned(Stage on)
    {
        var drawn = true;
        foreach (var person in on.People.Skip(1))
            drawn &= spawner.Draw(person.Index);
        if (!drawn && Now - begunAt > 10_000)
            Fail("The partner never appeared.");
        return drawn && looks.Ready;
    }

    /// <summary>Keeps up with who is where, and looks for the files that aren't here; false once it ended.</summary>
    private bool Follow(Stage on, long now)
    {
        if (slappy.Self == null)
        {
            Finish("Slappy & Grabby lost its connection.", true);
            return false;
        }
        foreach (var person in on.People)
        {
            // Someone else only once they said yes themselves: the host's word isn't enough to change how they look here.
            if (!person.You)
                person.Index = slappy.Peers.FirstOrDefault(peer => peer.Uid == person.Uid && session != null && peer.Token == Invitations.Token(session.Id))?.Index ?? -1;
            // They may have moved themselves; where you stand is yours to say.
            if (!person.You && session != null)
                person.Place = session.Packet.Roles.First(role => role.Uid == person.Uid).Place;
            if (person.Files != null || session == null)
                continue;
            var role = session.Packet.Roles.First(role => role.Uid == person.Uid);
            if (!finding.TryGetValue(person.Uid, out var search))
                finding[person.Uid] = search = mods.Find(role.Hash, role.Size);
            if (!search.IsCompleted)
                continue;
            if (search is { IsCompletedSuccessfully: true, Result: var (file, extra) })
                person.Files = new RoleFiles(role.Key, new Dictionary<string, string> { [role.Key] = file }, extra, string.Empty);
            else if (now >= person.NextFind && on.People.First(other => other.Uid == session.HostUid).Index is >= 0 and var host && ActorPlayer.Body(player.At(host)) is { } race &&
                (person.Uid == session.HostUid ? book.PapPath(race, role.Key) : role.Carrier) is { Length: > 0 } path)
            {
                // What the sync plugins gave the host's character on this screen: their own file where it belongs, a partner's under its carrier.
                person.NextFind = now + FindRepeat;
                var arrived = penumbra.Resolve(path, host);
                if (Path.IsPathRooted(arrived) && File.Exists(arrived) && new FileInfo(arrived).Length == role.Size && ModLibrary.Hash(arrived) == role.Hash)
                    person.Files = new RoleFiles(role.Key, new Dictionary<string, string> { [role.Key] = arrived }, new Dictionary<string, string>(), string.Empty);
            }
        }
        return true;
    }

    /// <summary>Whether this client has looked for every role's file in its own mods, found or not.</summary>
    private bool LookedUp(Stage on) => on.People.All(person => person.Files != null || finding.GetValueOrDefault(person.Uid) is { IsCompleted: true });

    /// <summary>
    /// While a partner is without their file: it goes on your own character in place of an emote nobody uses, and is loaded there over your pose.
    /// The sync plugins send every file your character loads, so theirs gets it like any other of your mods.
    /// </summary>
    private void Carry(Participant you, long now)
    {
        if (session is not { SomeoneMissing: true } || you.State != Readiness.Ready || now < nextCarrier || ActorPlayer.Body(player.At(you.Index)) is not { } race)
            return;
        var looking = session.Invited.Where(person => person.Answer == JoinStage.Missing).Select(person => person.Uid).ToList();
        var files = new Dictionary<string, string>();
        var paths = new Dictionary<string, (string Path, ushort Timeline)>();
        var free = Carriers.Where(key => key != AnimPaths.BaseKey(you.Key) && book.Timeline(key) != null).ToList();
        foreach (var (person, i) in stage!.People.Where(person => !person.You).Select((person, i) => (person, i)))
        {
            if (i >= free.Count)
                break;
            var path = book.PapPath(race, free[i]);
            files[path] = person.Files!.Main;
            paths[person.Uid] = (path, book.Timeline(free[i])!.Id);
        }
        if (penumbra.CollectionOf(you.Index) is not { } collection)
            return;
        if (carrierMod is { } old && old.Collection != collection)
            penumbra.Take(old.Collection, old.Tag);
        if (!penumbra.Put(collection, "carrier", files))
            return;
        carrierMod = (collection, "carrier");
        nextCarrier = now + CarrierRepeat;
        // One a round, whoever hasn't had a turn first: the game loads a file when its timeline starts.
        var next = looking.Where(paths.ContainsKey).OrderBy(carriersOn.Contains).FirstOrDefault();
        if (next == null)
            return;
        if (!carriersOn.Add(next))
            carriersOn.Remove(next);
        if (looking.Count > 1)
            nextCarrier = now + 1000;
        if (player.Problem(you.Index, stage.People.First(person => person.Uid == next).Files!.Main) == null)
            player.PlayOver(you.Index, paths[next].Timeline);
        session.Update(packet => packet with { Roles = [.. packet.Roles.Select(role => paths.TryGetValue(role.Uid, out var carrier) ? role with { Carrier = carrier.Path } : role)] });
    }

    private void EndCarrier()
    {
        if (carrierMod is { } mod)
            penumbra.Take(mod.Collection, mod.Tag);
        carrierMod = null;
        carriersOn.Clear();
        nextCarrier = 0;
    }

    /// <summary>Something from someone Slappy let through.</summary>
    public void Receive(string uid, int token, string what, string data, long sentAt)
    {
        var now = Now;
        if (what != "data")
        {
            if (session == null || Invitations.Token(session.Id) != token)
                return;
            if (what == "declined")
                session.Declined(uid);
            else
                session.Gone(uid);
            if (session.Stage == SessionStage.Ended)
                Finish(session.Ending, session.Ending.Length > 0);
            return;
        }
        var packet = PairPacket.Read(data);
        if (session != null && packet != null && Invitations.Token(session.Id) == token)
            session.Receive(uid, packet, now - sentAt, now);
        if (packet is not HostPacket host || !invitations.Takes(host, uid, token, session) || slappy.Self is not { } self || PairSession.Join(host, uid, self, now) is not { } joined)
            return;
        if (Refusal() is var (here, there))
        {
            invitations.Over(host.Session);
            // Said only while nothing else is: Slappy tells one thing at a time.
            if (session == null && Send(PairPacket.Write(new JoinPacket(host.Session, JoinStage.Failed, there)), [uid], host.Session, host.Name) == null)
                relayUntil = now + FailureShown;
            Notice?.Invoke($"\"{host.Name}\" didn't start: {here}", true);
            return;
        }
        // A new invitation while something plays: the user said yes to it at Slappy's prompt, so it takes over.
        Stop();
        var making = new Stage(book, penumbra, looks, player, objects, log);
        foreach (var role in host.Roles)
            making.Add(new Participant
            {
                Uid = role.Uid, Name = role.Uid == self ? "You" : NameOf(role.Uid), Key = role.Key, Place = role.Place, Lead = role.Lead, You = role.Uid == self,
                Index = role.Uid == self ? 0 : -1,
            });
        stage = making;
        session = joined;
        session.Receive(uid, host, now - sentAt, now);
        Start(Kind.Shared, host.Name);
        (length, repeats) = (host.Round / 1000.0, host.Round > 0);
        Enter(host, making.You!);
        dps.AddRange(host.Dps);
        Notice?.Invoke($"\"{host.Name}\" is getting ready. Moving ends it.", false);
        if (book.Timeline(joined.MyRole.Key) == null)
            Fail("Your game has no such animation.", "Their game doesn't know this animation.");
    }

    /// <summary>Why an animation someone invites you to can't begin, for you and for them; null when it can.</summary>
    private (string Here, string There)? Refusal() => client.IsGPosing ? ("you are in GPose.", "Your partner is in GPose.")
        : !penumbra.Ready ? ("Penumbra isn't running.", "Your partner's Penumbra isn't running.")
        : Blocked() is { } busy ? (busy, "Your partner is busy.") : null;

    private string NameOf(string uid) => slappy.Peers.FirstOrDefault(peer => peer.Uid == uid)?.Name ?? "your partner";

    /// <summary>The host's packet goes out when it changed; why it couldn't, or null.</summary>
    private string? Tell() => session is { Host: true } ? Send(PairPacket.Write(session.Packet), [.. session.Invited.Select(person => person.Uid)], session.Id, Title) : null;

    private void Answer(JoinStage at, string why)
    {
        if (session is { Host: false })
            Send(PairPacket.Write(new JoinPacket(session.Id, at, why) { Place = ownSpot }), [session.HostUid], session.Id, Title);
    }

    private string? Send(string packet, string[] uids, string id, string? title)
    {
        if (packet == sent)
            return null;
        if (slappy.Send(uids, Invitations.Token(id), title ?? string.Empty, packet) is { } why)
            return why;
        sent = packet;
        relay = (Invitations.Token(id), uids);
        return null;
    }

    private void EndRelay()
    {
        relayUntil = 0;
        if (relay is { } last)
            slappy.Send(last.Uids, last.Token, string.Empty, string.Empty);
        relay = null;
        sent = string.Empty;
    }

    private void Say(string status, bool problem = false) => (Status, StatusIsProblem) = (status, problem);

    /// <param name="tell">What the host reads instead, when that is about someone else than here.</param>
    private string Fail(string why, string? tell = null)
    {
        Finish(why, true, tell);
        return why;
    }

    /// <summary>Stops what plays; the others stop too.</summary>
    public void Stop() => Finish(string.Empty);

    private void Finish(string status, bool problem = false, string? tell = null)
    {
        if (stage == null)
            return;
        var ending = stage;
        var shared = session != null;
        // Someone who joined and leaves before the start says why, or the host would wait for them; that must still reach the host. Everyone
        // else hears at once that it is over.
        var leaves = session is { Host: false, Stage: SessionStage.Preparing };
        if (leaves)
            Answer(JoinStage.Failed, tell ?? (problem ? status : "Your partner stopped it."));
        if (session != null)
            invitations.Over(session.Id);
        stage = null;
        session = null;
        startedOn = false;
        Title = null;
        PlayingId = null;
        ForgetEntry();
        finding.Clear();
        dps.Clear();
        dpsGuessed = false;
        slappy.StopDps();
        EndCarrier();
        heels.Reset();
        ending.End();
        player.ReleaseAll();
        looks.Drop();
        spawner.Clear();
        slappy.Hold([]);
        if (leaves)
            relayUntil = Now + FailureShown;
        else
            EndRelay();
        Say(status, problem);
        if (shared && problem && status.Length > 0)
            Notice?.Invoke(status, true);
    }
}
