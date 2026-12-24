using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Plappy.Library;
using Plappy.Sync;

namespace Plappy.Game;

internal enum Readiness
{
    /// <summary>Their file isn't here yet.</summary>
    NoFile,

    /// <summary>Their files are going on, or they are being drawn again with them.</summary>
    Drawing,
    Ready,
    Failed,
}

/// <summary>One person of the animation as this screen shows them.</summary>
internal sealed class Participant
{
    /// <summary>Slappy's id, or empty for you alone and for GPose actors.</summary>
    public string Uid { get; init; } = string.Empty;

    public required string Name { get; init; }

    /// <summary>The role's clip that plays on, with its part.</summary>
    public required string Key { get; init; }

    public Placement Place { get; set; }

    public float Lead { get; init; }

    /// <summary>Whether this is you, rather than someone this screen only shows.</summary>
    public bool You { get; init; }

    /// <summary>The name of an actor Plappy spawned for them; null for a real person.</summary>
    public string? Spawn { get; init; }

    private int index = -1;

    /// <summary>The object index now; -1 while they aren't here.</summary>
    public int Index
    {
        get => index;
        set
        {
            index = value;
            if (value >= 0)
                Last = value;
        }
    }

    /// <summary>The index they had when last here: what was put on them comes off there.</summary>
    public int Last { get; private set; } = -1;

    public RoleFiles? Files { get; set; }

    /// <summary>Their clip as a ground pose, for when they sit on the ground instead (<see cref="GroundSit"/>); null when they don't.</summary>
    public string? Ground { get; set; }

    /// <summary>Whether <see cref="Ground"/> is settled: once, before their files go on.</summary>
    public bool GroundAsked { get; set; }

    public Readiness State { get; set; }

    public string Problem { get; set; } = string.Empty;

    // What was put where, to be taken off again.
    public nint Address { get; set; }
    public Guid? Collection { get; set; }
    public bool OwnCollection { get; set; }
    public long DrawnAt { get; set; }
    public bool Gone { get; set; }
    public bool Changed { get; set; }

    /// <summary>When the timeline was last seen on them (their own emote arriving, or Plappy's).</summary>
    public long OffSince { get; set; }

    public long MisplacedSince { get; set; }

    /// <summary>The way they faced before this screen turned them, and the way it did.</summary>
    public (float Before, float Now)? Turned { get; set; }

    /// <summary>When to look again for their file among what the sync plugins brought.</summary>
    public long NextFind { get; set; }
}

/// <summary>
/// The people of one animation on this screen: their files put on, drawn again and checked, then the clip kept playing, in time and in place
/// on each. It takes everything back at the end. Every client runs its own, so each screen is right whatever the network does.
/// Framework thread only.
/// </summary>
internal sealed unsafe class Stage(EmoteBook book, PenumbraLink penumbra, PartnerLook looks, ActorPlayer player, IObjectTable objects, IPluginLog log)
{
    // A redraw takes the body away within this; a body still there after it wasn't redrawn.
    private const long RedrawTime = 700, DrawLimit = 15_000;
    /// <summary>How long someone's own emote has to arrive before it is played for them here.</summary>
    public const long OwnTime = 1200;
    // Simple Heels needs a moment to reach the other screens before their place is corrected here.
    private const long PlaceTime = 3000;

    private readonly List<Participant> people = [];
    private long nextLook;

    public IReadOnlyList<Participant> People => people;

    public Participant? You => people.Find(person => person.You);

    public bool Ready => people.TrueForAll(person => person.State == Readiness.Ready);

    public void Add(Participant person) => people.Add(person);

    public static Vector3? Place(Character* character, out float yaw)
    {
        yaw = 0;
        if (character == null || character->GameObject.DrawObject == null)
            return null;
        yaw = Yaw(character->GameObject.DrawObject->Object.Rotation);
        return character->GameObject.DrawObject->Object.Position;
    }

    /// <summary>
    /// The spot the others are placed from: where the host stands, at the height their shoes give them. Where Simple Heels has them drawn
    /// doesn't count, so moving themselves moves nobody else. <paramref name="height"/> is what the host tells; an older Plappy tells none, and
    /// goes by where the host is drawn.
    /// </summary>
    public static Vector3? Anchor(Character* host, float? height, out float yaw)
    {
        if (Place(host, out yaw) is not { } drawn || height is not { } shoes)
            return Place(host, out yaw);
        yaw = host->GameObject.Rotation;
        // No offset at all: Simple Heels isn't at work on them here, so their shoes don't raise them either.
        Vector3 offset = host->GameObject.DrawOffset;
        return (Vector3)host->GameObject.Position + new Vector3(0, offset == default ? 0 : shoes, 0);
    }

    private static float Yaw(Quaternion rotation) => MathF.Atan2(2 * (rotation.W * rotation.Y + rotation.X * rotation.Z), 1 - 2 * (rotation.Y * rotation.Y + rotation.X * rotation.X));

    /// <summary>Gets everyone's files on, one step a tick; call until <see cref="Ready"/>.</summary>
    public void Prepare(long now)
    {
        foreach (var person in people)
        {
            if (person.Index < 0 || person.Files == null || person.State is Readiness.Ready or Readiness.Failed)
                continue;
            if (person.State == Readiness.NoFile)
            {
                if (ActorPlayer.Body(player.At(person.Index)) == null || ActorPlayer.Skeleton(player.At(person.Index)) == null)
                    continue;
                // Before the files go on: drawn again, the game goes on with what they were doing, and that may be one of these.
                if (Problem(person) is { } unsafeNow)
                {
                    (person.State, person.Problem) = (Readiness.Failed, unsafeNow);
                    continue;
                }
                if (Put(person) is not { } changed)
                {
                    (person.State, person.Problem) = (Readiness.Failed, $"Penumbra couldn't put the animation on {person.Name}.");
                    continue;
                }
                person.State = Readiness.Drawing;
                person.DrawnAt = now;
                person.Changed = changed;
                person.Gone = !changed;
                if (changed)
                {
                    person.Address = objects.GetObjectAddress(person.Index);
                    player.Release(person.Index);
                    penumbra.Redraw(person.Index);
                }
                continue;
            }
            var drawn = ActorPlayer.Skeleton(player.At(person.Index)) != null;
            person.Gone |= !drawn || now - person.DrawnAt > RedrawTime;
            if (person.Gone && drawn)
            {
                person.Problem = Problem(person) ?? string.Empty;
                person.State = person.Problem.Length == 0 ? Readiness.Ready : Readiness.Failed;
                // A design may have given them another body, which loads its clips from other places.
                if (person is { State: Readiness.Ready, OwnCollection: true, Collection: { } own } && Wanted(person, person.Files) is { } wanted)
                    penumbra.Put(own, Tag(person), wanted);
            }
            else if (now - person.DrawnAt > DrawLimit)
                (person.State, person.Problem) = (Readiness.Failed, $"{person.Name} never appeared again after the redraw.");
        }
    }

    /// <summary>Whether someone's body plays their clip, or the one leading into it: as itself, or on the ground sit.</summary>
    public bool Shows(Participant person) => player.Playing(person.Index) is var id && (book.Plays(id, person.Key) || person.Ground != null && book.Plays(id, GroundSit.Key));

    /// <summary>Why one of the person's clips isn't safe on their body as it is now, or null.</summary>
    private string? Problem(Participant person) => person.Files!.Paps.Values.Select(file => player.Problem(person.Index, file)).FirstOrDefault(why => why != null);

    /// <summary>
    /// Keeps the animation going on everyone, <paramref name="elapsed"/> seconds after its start. Whoever's own emote isn't playing it after a
    /// moment gets it from here, on this screen.
    /// </summary>
    public void Play(double elapsed, long now, bool force)
    {
        player.Tick();
        foreach (var person in people)
        {
            if (person.Index < 0 || person.State != Readiness.Ready || person.Files is not { } files || book.Timeline(person.Key) is not { } timeline)
                continue;
            var on = Shows(person);
            if (on)
                person.OffSince = 0;
            else if (person.OffSince == 0)
                person.OffSince = now;
            // Held from here already, there is no emote of their own to wait for: this one played once and starts over.
            if (!on && (force || player.Holds(person.Index) || now - person.OffSince > OwnTime))
            {
                // Checked again: they may have been redrawn into another body since.
                if (Problem(person) == null)
                {
                    player.Force(person.Index, timeline.Id);
                    person.OffSince = now;
                }
                continue;
            }
            player.Keep(person.Index, files.Main, elapsed, person.Lead, timeline.Loops);
        }
        if (now < nextLook)
            return;
        nextLook = now + 2000;
        // A sync plugin that got new data for someone may have made their collection anew: put the files back.
        foreach (var person in people)
            if (person is { Changed: true, OwnCollection: false, State: Readiness.Ready, Files: { } files } && person.Index >= 0 && penumbra.CollectionOf(person.Index) is { } collection &&
                Wanted(person, files) is { } wanted && wanted.Any(pair => !PenumbraLink.SameFile(penumbra.Resolve(pair.Key, person.Index), pair.Value)))
            {
                log.Debug($"Putting the files back on {person.Name}.");
                if (person.Collection is { } before && before != collection)
                    penumbra.Take(before, Tag(person));
                person.Collection = collection;
                if (Problem(person) == null && penumbra.Put(collection, Tag(person), wanted))
                    penumbra.Redraw(person.Index);
            }
    }

    /// <summary>
    /// Draws everyone but the host at their spot from the host's (<see cref="Anchor"/>). <paramref name="heels"/>: you are placed by Simple Heels, and the
    /// others usually are by their own, so theirs are only corrected when that hasn't happened after a while. <paramref name="turnYou"/>: you may
    /// be turned too, which everyone sees.
    /// </summary>
    public void PlaceAll(Participant host, float? height, bool heels, bool turnYou, long now)
    {
        if (Anchor(player.At(host.Index), height, out var hostYaw) is not { } at)
            return;
        foreach (var person in people)
        {
            if (person == host || person.Index < 0 || person.You && heels || Place(player.At(person.Index), out var yaw) is not { } here)
                continue;
            var (spot, turn) = LineUp.Spot(at, hostYaw, person.Place);
            var off = Vector3.Distance(here, spot);
            if (off < .01f && Math.Abs(LineUp.Wrap(turn - yaw)) < .01f || off > LineUp.Reach)
            {
                // Written every frame once it began: the game puts them back as it moves them.
                if (person.MisplacedSince != long.MinValue)
                    person.MisplacedSince = 0;
                continue;
            }
            if (person.MisplacedSince == 0)
                person.MisplacedSince = now;
            if (heels && person.MisplacedSince != long.MinValue && now - person.MisplacedSince < PlaceTime)
                continue;
            person.MisplacedSince = long.MinValue;
            var character = player.At(person.Index);
            // The game draws them the way they face, every frame, so a turn has to be a real one to last.
            if ((!person.You || turnYou) && Math.Abs(LineUp.Wrap(turn - yaw)) > .002f)
            {
                var faced = character->GameObject.Rotation;
                var facing = LineUp.Wrap(faced + turn - yaw);
                character->GameObject.SetRotation(facing);
                // Turned by themselves since: that is the way to give back.
                person.Turned = (person.Turned is { } turned && Math.Abs(LineUp.Wrap(faced - turned.Now)) < .01f ? turned.Before : faced, facing);
            }
            character->GameObject.DrawObject->Object.Position = spot;
            character->GameObject.DrawObject->Object.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn);
        }
    }

    /// <summary>Has someone face the way they did before, unless they have turned since.</summary>
    private void TurnBack(Participant person)
    {
        if (person.Turned is { } turned && player.At(person.Last) is var character && character != null && Math.Abs(LineUp.Wrap(character->GameObject.Rotation - turned.Now)) < .01f)
            character->GameObject.SetRotation(turned.Before);
        person.Turned = null;
    }

    /// <summary>Puts a role's own file where the person's body loads it; whether anything had to change, or null when that didn't work.</summary>
    private bool? Put(Participant person)
    {
        if (Wanted(person, person.Files!) is not { } wanted)
            return null;
        var alone = person.Spawn != null && looks.Always;
        var missing = wanted.Where(pair => !PenumbraLink.SameFile(penumbra.Resolve(pair.Key, person.Index), pair.Value)).Select(pair => pair.Value).ToList();
        if (!alone && missing.Count == 0)
            return false;
        if (penumbra.CollectionOf(person.Index) is not { } collection)
            return null;
        // Penumbra's empty collection takes no files, and two people on one collection may need different files in the same places: the later one
        // gets a collection of their own, with what they wear now.
        if (alone || collection == Guid.Empty || people.Any(other => other != person && other.Collection == collection && Wanted(other, other.Files!) is { } theirs && theirs.Keys.Any(wanted.ContainsKey)))
        {
            if ((person.Spawn is { } name ? looks.Make(person.Index, name) : penumbra.CopyOf(person.Index, $"Plappy {person.Name}", false)) is not { } copy)
                return null;
            collection = copy;
            person.OwnCollection = true;
        }
        person.Collection = collection;
        if (!penumbra.Put(collection, Tag(person), wanted))
            return null;
        // The ground pose is loaded as they sit down, so it alone is no reason to draw them again, unless they sit there already.
        return person.OwnCollection || missing.Any(file => file != person.Ground) || book.Plays(player.Playing(person.Index), GroundSit.Key);
    }

    /// <summary>Which files the person needs where; null while they aren't drawn as someone who can take part.</summary>
    private Dictionary<string, string>? Wanted(Participant person, RoleFiles files)
    {
        if (ActorPlayer.Body(player.At(person.Index)) is not { } race)
            return null;
        var wanted = new Dictionary<string, string>(files.Extra, StringComparer.Ordinal);
        foreach (var (key, file) in files.Paps)
            wanted[book.PapPath(race, key)] = file;
        if (person.Ground is { } ground)
            wanted[book.PapPath(race, GroundSit.Key)] = ground;
        return wanted;
    }

    private string Tag(Participant person) => $"role {people.IndexOf(person)}";

    /// <summary>Everything back as it was: the timelines let go, the files off, and everyone who had some drawn again.</summary>
    public void End()
    {
        foreach (var person in people)
        {
            player.Release(person.Last);
            TurnBack(person);
            if (person.Collection is { } collection)
            {
                if (person.OwnCollection)
                    penumbra.Delete(collection);
                else
                    penumbra.Take(collection, Tag(person));
            }
            if (person.Changed && person.Spawn == null && person.Address != 0 && objects.GetObjectAddress(person.Last) == person.Address)
                penumbra.Redraw(person.Last);
        }
        people.Clear();
    }
}
