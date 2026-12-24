namespace Plappy.Sync;

internal enum SessionStage
{
    /// <summary>Getting this client's own files and actors ready, or waiting for the others.</summary>
    Preparing,

    /// <summary>Everyone is ready: it starts at <see cref="PairSession.StartAt"/>.</summary>
    Playing,

    Ended,
}

/// <summary>Someone the host invited.</summary>
internal sealed class Invited(string uid)
{
    public string Uid { get; } = uid;
    public JoinStage? Answer { get; set; }

    /// <summary>When they were asked, then when they began to look for the file.</summary>
    public long Since { get; set; }
}

/// <summary>
/// One shared animation, from the invitation to its end, as each client keeps it. The host asks, everyone answers when they have their files
/// on, then the host sets the start. Slappy has already checked who is asking and that they may: a packet that arrives here is allowed. The
/// clocks of two machines differ, so a start is read through the smallest difference seen between when a packet was sent and when it came.
/// No game access: the offline tests compile this file.
/// </summary>
internal sealed class PairSession
{
    /// <summary>How long an invitation waits for an answer. Slappy's own prompt is open that long at most.</summary>
    public const int AnswerTime = 45_000;

    /// <summary>How long someone may look for the file: a sync plugin's delay, its upload and their download.</summary>
    public const int FileTime = 120_000;

    /// <summary>From everyone ready to the start, so the start reaches them before it happens.</summary>
    public const int StartDelay = 1500;

    private readonly List<Invited> invited = [];
    private long? offset;

    private PairSession(string id, bool host, string self, HostPacket packet, long now)
    {
        Id = id;
        Host = host;
        Self = self;
        Packet = packet;
        Begun = now;
    }

    public string Id { get; }

    /// <summary>Whether this client started it.</summary>
    public bool Host { get; }

    /// <summary>This client's uid.</summary>
    public string Self { get; }

    public HostPacket Packet { get; private set; }

    public long Begun { get; }

    public SessionStage Stage { get; private set; }

    /// <summary>The start on this machine's clock (Unix ms) once playing.</summary>
    public long StartAt { get; private set; }

    /// <summary>Why it ended, for the window; empty when it just stopped.</summary>
    public string Ending { get; private set; } = string.Empty;

    public string HostUid => Packet.Roles[0].Uid;

    public IReadOnlyList<Invited> Invited => invited;

    public PacketRole MyRole => Packet.Roles.First(role => role.Uid == Self);

    /// <summary>Someone looked in their mods and their file isn't there: the host has the sync plugins carry it.</summary>
    public bool SomeoneMissing => Host && Stage == SessionStage.Preparing && invited.Any(person => person.Answer == JoinStage.Missing);

    /// <summary>
    /// Everyone said yes and looked in their own mods; until then the host puts nothing on anyone, since what they found decides whether a
    /// file has to be carried. Always true for someone who joined.
    /// </summary>
    public bool Settled => !Host || invited.TrueForAll(person => person.Answer is JoinStage.Missing or JoinStage.Preparing or JoinStage.Ready);

    /// <summary>A new session with this client as the host; the first role is theirs.</summary>
    public static PairSession Invite(HostPacket packet, long now)
    {
        var session = new PairSession(packet.Session, true, packet.Roles[0].Uid, packet with { Start = 0 }, now);
        foreach (var role in packet.Roles.Skip(1))
            session.invited.Add(new Invited(role.Uid) { Since = now });
        return session;
    }

    /// <summary>A session someone invited this client to; null when the packet has no role for them or isn't from its host.</summary>
    public static PairSession? Join(HostPacket packet, string from, string self, long now) =>
        packet.Roles[0].Uid != from || from == self || packet.Roles.All(role => role.Uid != self)
            ? null
            : new PairSession(packet.Session, false, self, packet with { Start = 0 }, now);

    /// <summary>The host changes what it tells the others before the start (a carrier path).</summary>
    public void Update(Func<HostPacket, HostPacket> change)
    {
        if (Host && Stage == SessionStage.Preparing)
            Packet = change(Packet);
    }

    /// <summary>The height the host's shoes give them now; it changes with what they play and wear.</summary>
    public void Stands(float height)
    {
        if (Host && Stage != SessionStage.Ended && !(Math.Abs(height - (Packet.Height ?? float.NaN)) < .0005f))
            Packet = Packet with { Height = height };
    }

    /// <summary>A packet from <paramref name="uid"/>, <paramref name="age"/> being this clock at its arrival less theirs at its sending.</summary>
    public void Receive(string uid, object packet, long age, long now)
    {
        if (Stage == SessionStage.Ended)
            return;
        if (!Host && uid == HostUid && packet is HostPacket host && host.Session == Id)
        {
            offset = offset is { } known ? Math.Min(known, age) : age;
            // The roles, the DPS and the rounds don't change once it is agreed; only the carriers and the start do, and where people stand and how high.
            if (host.Roles.Select(role => (role.Uid, role.Key, role.Hash)).SequenceEqual(Packet.Roles.Select(role => (role.Uid, role.Key, role.Hash))))
                Packet = Stage == SessionStage.Preparing
                    ? host with { Dps = Packet.Dps, Round = Packet.Round }
                    : Packet with { Height = host.Height, Roles = [.. Packet.Roles.Zip(host.Roles, (role, now) => role with { Place = now.Place })] };
            if (host.Start != 0 && Stage == SessionStage.Preparing)
                Start(Math.Clamp(host.Start + offset.Value, now - 60_000, now + 10_000));
        }
        else if (Host && packet is JoinPacket join && join.Session == Id && invited.Find(person => person.Uid == uid) is { } person)
        {
            // Told on to everyone with the roles.
            if (join.Place is { } place)
                Packet = Packet with { Roles = [.. Packet.Roles.Select(role => role.Uid == uid ? role with { Place = place } : role)] };
            if (join.Stage == JoinStage.Failed)
                End(join.Why.Length > 0 ? join.Why : "Your partner couldn't load the animation.");
            else if (person.Answer != join.Stage)
            {
                if (person.Answer == null)
                    person.Since = now;
                person.Answer = join.Stage;
            }
        }
    }

    /// <summary>Slappy says <paramref name="uid"/> refused (their permission, or their answer to the prompt).</summary>
    public void Declined(string uid)
    {
        if (Host && invited.Any(person => person.Uid == uid))
            End("Your invitation was declined.");
    }

    /// <summary><paramref name="uid"/> stopped it, went out of reach or offline.</summary>
    public void Gone(string uid)
    {
        if (Stage == SessionStage.Ended)
            return;
        if (Host ? invited.Any(person => person.Uid == uid && person.Answer != null) : uid == HostUid)
            End(Stage == SessionStage.Playing ? string.Empty : "Your partner left.");
    }

    /// <summary>Each tick: the timeouts, and the host's start once everyone, itself included, is ready.</summary>
    public void Tick(bool selfReady, long now)
    {
        if (Stage != SessionStage.Preparing)
            return;
        if (!Host)
        {
            if (now - Begun > AnswerTime + FileTime)
                End("It never started.");
            return;
        }
        if (invited.Any(person => person.Answer == null && now - person.Since > AnswerTime))
            End("No answer. Your partner needs the same version of Plappy, with Slappy running.");
        else if (invited.Any(person => person.Answer is not (null or JoinStage.Ready) && now - person.Since > FileTime))
            End("Your partner didn't get the animation. Without a sync plugin between you, they need the same mod.");
        else if (selfReady && invited.All(person => person.Answer == JoinStage.Ready))
        {
            Packet = Packet with { Start = now + StartDelay };
            Start(Packet.Start);
        }
    }

    public void End(string why)
    {
        if (Stage == SessionStage.Ended)
            return;
        Stage = SessionStage.Ended;
        Ending = why;
    }

    private void Start(long at)
    {
        StartAt = at;
        Stage = SessionStage.Playing;
    }
}
