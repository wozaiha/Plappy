using System.Globalization;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;
using Plappy.Game;
using Plappy.Library;
using Plappy.Sync;
// Records how a shared animation gets going, as this PC sees it, whoever asked. It only reads: run it with read_only through XIV Bridge, or with
// tools/record_start.py. It waits for one that you ask for and one that your partner asks for, or until the minutes are up. Every line is a
// change: seconds since the invitation, who, what, the new value. People are "you" and "partner 1", never their names.
// Args: minutes (default 9), solo (true: also record what you play alone, to try the script), done (the cases an earlier part has).
// A plugin built again while this runs is loaded anew, and this script only knows the old copy: it stops then with reloaded true, to be run again.
var minutes = Args["minutes"]?.GetValue<double>() ?? 9;
var solo = Args["solo"]?.GetValue<bool>() ?? false;
var plappy = (Plappy.Plugin)PluginInstance("Plappy");
var slappy = (GrabbySlappy.Plugin)PluginInstance("GrabbySlappy");
var director = plappy.director;
var player = plappy.player;
var penumbra = plappy.penumbra;
var book = (EmoteBook)Get(director, "<book>P");
var heels = (HeelsLink)Get(director, "<heels>P");
var config = (Plappy.Configuration)Get(director, "<config>P");

var finished = new List<string>();
var done = new HashSet<string>((Args["done"] as System.Text.Json.Nodes.JsonArray ?? []).Select(each => each.GetValue<string>()));
var reloaded = false;
var seenAsks = new HashSet<int>(slappy.remotes.Values.Select(r => slappy.AnimToMe(r)?.Token ?? 0));
var bodies = new Dictionary<string, (nint Body, int Count)>();
var collections = new List<Guid>();
var last = new Dictionary<string, string>();
var marks = new List<(string What, long At)>();
var lines = new StringBuilder();
string role = null;
string sessionId = null;
var token = 0;
long began = 0, before = 0;
var begun = false;
var heelsReady = heels.Ready;
var tick = 0;

long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
void Line(long now, string who, string what, string value) => lines.Append(FormattableString.Invariant($"{(now - began) / 1000.0,8:0.000}  {who,-10} {what,-14} {value}\n"));
// Writes a value when it is another than before; whether it was.
bool See(long now, string who, string what, string value)
{
    var key = $"{who}|{what}";
    if (last.TryGetValue(key, out var old) && old == value) return false;
    last[key] = value;
    Line(now, who, what, value);
    return true;
}
// The last time something became so: what came undone again counts from when it was so for good.
void Mark(string what, long now)
{
    marks.RemoveAll(mark => mark.What == what);
    marks.Add((what, now));
}
string Nameless(string text)
{
    foreach (var peer in plappy.slappy.Peers) if (peer.Name.Length > 0) text = text.Replace(peer.Name, "partner");
    return text;
}
string Told(string data) => PairPacket.Read(data) switch
{
    HostPacket host => $"host: {(host.Start == 0 ? "no start yet" : "start set")}, files offered through the sync plugin: {host.Roles.Count(r => r.Carrier.Length > 0)}",
    JoinPacket join => $"answer: {join.Stage}",
    _ => data.Length == 0 ? "nothing" : "unreadable",
};
void Open(string how, long now)
{
    role = how; began = now; begun = false; sessionId = null;
    last.Clear(); marks.Clear(); lines.Clear(); bodies.Clear(); collections.Clear();
    Line(now, "-", "recording", how);
    Line(now, "-", "settings", $"real emotes {config.RealEmotes}, line up {config.LineUp}, Simple Heels {heelsReady}, seen {DateTime.Now:HH:mm:ss.fff}");
}
void Close(long now, string how)
{
    Line(now, "-", "over", Nameless(how));
    var text = new StringBuilder($"=== {role} ===\n");
    long at = began;
    foreach (var (what, when) in marks.OrderBy(mark => mark.At))
    {
        text.Append(FormattableString.Invariant($"{(when - began) / 1000.0,8:0.0} s  (+{(when - at) / 1000.0:0.0})  {what}\n"));
        at = when;
    }
    foreach (var (who, body) in bodies) text.Append($"            {who}: drawn {body.Count} time(s)\n");
    finished.Add(text.Append("--- every change ---\n").Append(lines).ToString());
    State["plappy-start"] = string.Join("\n", finished);
    role = null;
}

unsafe void Person(long now, Participant person, string name, Participant host, bool playing)
{
    See(now, name, "here", person.Index >= 0 ? "yes" : "no");
    if (See(now, name, "state", person.State + (person.Problem.Length > 0 ? $": {Nameless(person.Problem)}" : "")) && person.State == Readiness.Ready) Mark($"{name}: files on, on this screen", now);
    var root = plappy.mods.Root;
    if (See(now, name, "file", person.Files == null ? "none" : root != null && person.Files.Main.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? "from your mods" : "from the sync plugin") && person.Files != null)
        Mark($"{name}: file found here", now);
    if (director.finding.TryGetValue(person.Uid, out var search))
        See(now, name, "mod search", !search.IsCompleted ? "running" : search is { IsCompletedSuccessfully: true, Result: not null } ? "found" : "not found");
    if (person.Index < 0) return;
    var body = player.At(person.Index);
    var draw = body == null ? 0 : (nint)body->GameObject.DrawObject;
    var skeleton = ActorPlayer.Skeleton(body);
    // A new body can get the old one's address: gone in between counts too.
    var known = bodies.GetValueOrDefault(name);
    if (known.Body != draw) bodies[name] = (draw, known.Count + (draw != 0 ? 1 : 0));
    See(now, name, "body", draw == 0 ? "away" : $"#{bodies[name].Count} {(skeleton == null ? "loading" : body->GameObject.DrawObject->IsVisible ? "drawn" : "hidden")}");
    if (body == null) return;
    var id = body->Timeline.TimelineSequencer.TimelineIds[0];
    See(now, name, "timeline", $"{id} {book.keys.GetValueOrDefault(id, "-")}{(book.Plays(id, person.Key) ? "  <- the animation" : "")}");
    See(now, name, "mode", $"{body->Mode} {body->ModeParam}, pose {body->EmoteController.CPoseState}");
    See(now, name, "played by", player.Holds(person.Index) ? "Plappy" : "the game");
    if (tick % 10 == 0 && penumbra.CollectionOf(person.Index) is { } collection)
    {
        if (!collections.Contains(collection)) collections.Add(collection);
        See(now, name, "collection", $"{(char)('A' + collections.IndexOf(collection) % 26)}");
        if (person.Files != null && ActorPlayer.Body(body) is { } race)
            See(now, name, "would load", PenumbraLink.SameFile(penumbra.Resolve(book.PapPath(race, person.Key), person.Index), person.Files.Main) ? "the right file" : "another file");
    }
    if (skeleton == null || person.Files == null) { See(now, name, "looks right", "no"); return; }

    var clips = player.Facts(person.Files.Main);
    float? off = null;
    for (var buffer = 0; buffer < 2; buffer++)
    {
        var animated = body->GetCharacterBase()->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(buffer);
        if (animated == null || animated->AnimationControls.Length is < 1 or > 64 || animated->AnimationControls.Data == null) continue;
        for (var i = 0; i < animated->AnimationControls.Length; i++)
        {
            var control = (hkaDefaultAnimationControl*)animated->AnimationControls[i].Value;
            if (control == null || control->Binding.ptr == null || control->Binding.ptr->Animation.ptr == null) continue;
            var length = control->Binding.ptr->Animation.ptr->Duration;
            if (!clips.Any(clip => Math.Abs(clip.Duration - length) < 1e-3f)) continue;
            var loops = book.Timeline(person.Key)?.Loops ?? true;
            var error = Math.Abs(Phase.Error(control->LocalTime, Phase.Target((now - director.startAt) / 1000.0, person.Lead, length, loops), length, loops));
            off = off is { } other ? Math.Min(other, error) : error;
        }
    }
    See(now, name, "clip", off == null ? "not the animation's" : !playing ? "the animation's" : off < .1f ? "the animation's, in time" : $"the animation's, {(Math.Floor(off.Value * 2) / 2 + .5).ToString("0.0", CultureInfo.InvariantCulture)} s off at most");
    var placed = true;
    if (session() != null && person != host && host.Index >= 0 && Stage.Anchor(player.At(host.Index), session().Packet.Height, out var hostYaw) is { } hostAt && Stage.Place(body, out var yaw) is { } at)
    {
        var (spot, turn) = LineUp.Spot(hostAt, hostYaw, person.Place);
        var away = Vector3.Distance(at, spot);
        var turned = Math.Abs(LineUp.Wrap(turn - yaw)) * 180 / MathF.PI;
        placed = away < .03f && turned < 3;
        See(now, name, "place", placed ? "on the spot" : $"{(away < .03f ? "on the spot" : away < .2f ? "under 20 cm off" : away < 1 ? "under 1 m off" : "over 1 m off")}, {(turned < 3 ? "facing right" : "turned wrong")}");
    }
    var right = playing && off < .1f && placed && body->GameObject.DrawObject->IsVisible;
    if (See(now, name, "looks right", right ? "yes" : "no") && right) Mark($"{name}: IN THE ANIMATION on this screen, in time and in place", now);
}
PairSession session() => director.session;
bool SameCopies()
{
    try { return ReferenceEquals(PluginInstance("Plappy"), plappy) && ReferenceEquals(PluginInstance("GrabbySlappy"), slappy); }
    catch (Exception) { return false; }
}

void Step()
{
    var now = Now();
    tick++;
    if (tick % 60 == 0) heelsReady = heels.Ready;
    var stage = director.stage;
    // Someone asks: known from Slappy before Plappy hears of it, so the time at the prompt counts too.
    foreach (var remote in slappy.remotes.Values)
        if (slappy.AnimToMe(remote) is { } told && !slappy.animTokens.Contains(told.Token) && seenAsks.Add(told.Token) && role == null)
        {
            Open("your partner asked", now);
            token = told.Token;
        }
    if (role == null && stage != null && (session() != null || solo && director.kind.ToString() == "Solo"))
        Open(session() is not { } fresh ? "alone" : fresh.Host ? "you asked" : "your partner asked", now);
    if (role == null) { before = now; return; }
    if (now - before > 150) Line(now, "-", "frame", $"took {now - before} ms");
    before = now;

    var asking = role == "your partner asked";
    if (!begun)
    {
        begun = stage != null && (!asking || session() is { Host: false });
        if (begun)
        {
            sessionId = session()?.Id;
            if (session() != null) token = Invitations.Token(sessionId);
            if (asking) Mark("you accepted", now);
        }
        else
        {
            See(now, "you", "Slappy prompt", slappy.consentHeard.TryGetValue("anim", out var heard) && slappy.clock.Elapsed.TotalSeconds - heard.At < .3 ? "open" : "closed");
            if (!slappy.remotes.Values.Any(remote => slappy.AnimToMe(remote)?.Token == token)) Close(now, "it ended before it began");
            return;
        }
    }
    if (stage == null || session()?.Id != sessionId) { Close(now, director.Status.Length > 0 ? director.Status : "stopped"); return; }

    var it = session();
    var you = stage.You!;
    var host = it == null ? you : stage.People.First(person => person.Uid == it.HostUid);
    var others = stage.People.Where(person => !person.You).ToList();
    See(now, "you", "status", Nameless(director.Status));
    var pose = AnimPaths.PoseOf(you.Key).Posture != Posture.Emote;
    var waits = you.State != Readiness.Ready ? "your files" : pose && !director.ownFailed && !book.Plays(player.Playing(you.Index), you.Key) ? "your pose"
        // A standing emote is lined up once it plays.
        : it is { Host: false } && config.LineUp && heelsReady && !director.linedUp && !director.lineUpFailed && (pose || director.startedOn) ? "your spot" : "nothing of yours";
    if (See(now, "you", "waits for", waits) && waits == "nothing of yours" && !director.startedOn) Mark("you: ready", now);
    See(now, "you", "pose steps", $"{director.own?.steps}{(director.ownFailed ? ", given up" : "")}");
    if (director.lineUp != null) See(now, "you", "heels steps", $"{director.lineUp.passes}");
    if (it != null)
    {
        See(now, "you", "sent", Told(director.sent));
        See(now, "you", "file loaded for the sync plugin", director.nextCarrier == 0 ? "no" : FormattableString.Invariant($"yes, again at {(director.nextCarrier - began) / 1000.0:0.0} s"));
        foreach (var asked in it.Invited)
        {
            var name = $"partner {others.FindIndex(person => person.Uid == asked.Uid) + 1}";
            if (!See(now, name, "answer", asked.Answer?.ToString() ?? "none yet")) continue;
            if (asked.Answer != null && !marks.Any(mark => mark.What == $"{name}: accepted")) Mark($"{name}: accepted", now);
            if (asked.Answer == JoinStage.Ready) Mark($"{name}: says ready", now);
        }
        for (var i = 0; i < others.Count; i++)
            if (slappy.remotes.TryGetValue(others[i].Uid, out var remote) && slappy.AnimToMe(remote) is { } told && told.Token == token &&
                See(now, $"partner {i + 1}", "tells", Told(told.Data)))
                Line(now, $"partner {i + 1}", "on the way", $"{remote.Anim.Came - remote.Anim.Sent} ms by the two clocks, which may differ");
        if (See(now, "-", "session", it.Stage.ToString()) && it.Stage == SessionStage.Playing)
        {
            Mark("start agreed", now);
            See(now, "-", "start", $"in {it.StartAt - now} ms");
        }
    }
    if (See(now, "-", "started", director.startedOn ? "yes" : "no") && director.startedOn)
    {
        Mark("started", now);
        if (it != null) done.Add(role);
    }
    Person(now, you, "you", host, director.startedOn);
    for (var i = 0; i < others.Count; i++) Person(now, others[i], $"partner {i + 1}", host, director.startedOn);
}

var until = Now() + (long)(minutes * 60_000);
before = Now();
var wanted = solo ? 1 : 2;
while (Now() < until && !(role == null && (solo ? finished.Count : done.Count) >= wanted))
{
    if (tick % 30 == 0 && !SameCopies())
    {
        reloaded = true;
        break;
    }
    Step();
    await NextFrame(1);
}
if (role != null) Close(Now(), reloaded ? "Plappy or Slappy was loaded anew" : "the recording's time was up");
return new { recorded = finished.Count, both = done.Count == 2, reloaded, done = done.ToList(), text = string.Join("\n", finished) };
