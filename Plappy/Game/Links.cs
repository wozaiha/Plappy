using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;

namespace Plappy.Game;

/// <summary>
/// Someone Slappy is connected to: whether its permissions let them be asked, whether they run Plappy, and the token of the animation they
/// take part in by their own account (0 for none).
/// </summary>
internal sealed record Peer(string Uid, string Name, int Index, string Policy, bool Ready, int Token)
{
    public bool Denied => Policy == "deny";
}

/// <summary>
/// Slappy's side of a shared animation: who is there, its permission for them, and the relay. Slappy checks who sends what, asks the user
/// where their permission says so, and hands on only what they allowed. Framework thread only.
/// </summary>
internal sealed class SlappyLink : IDisposable
{
    /// <summary>The first published Slappy with animation sync. An older one can't tell anyone that Plappy runs.</summary>
    public const string Needs = "0.1.1874";

    private const int Version = 1;

    private readonly IPluginLog log;
    private readonly ICallGateSubscriber<int> version;
    private readonly ICallGateSubscriber<string> peers;
    private readonly ICallGateSubscriber<string[], int, string, string, string> send;
    private readonly ICallGateSubscriber<int[], object> hold;
    private readonly ICallGateSubscriber<string, int, string, string, long, object> received;
    private readonly ICallGateSubscriber<bool> dpsOn;
    private readonly ICallGateSubscriber<int, int, bool, bool, string> dpsStart;
    private readonly ICallGateSubscriber<object> dpsStop;
    private readonly ICallGateSubscriber<List<(int, int, int)>> posed;
    private readonly ICallGateSubscriber<int, int, int, bool> pose;
    private readonly ICallGateSubscriber<int, int, int, bool> unpose;
    private readonly List<(int Giver, int Receiver, int Spot)> own = [];
    private bool startedDps;
    private long next;
    private bool warned;

    public SlappyLink(IDalamudPluginInterface pi, IPluginLog log)
    {
        this.log = log;
        version = pi.GetIpcSubscriber<int>("GrabbySlappy.Anim.Version");
        peers = pi.GetIpcSubscriber<string>("GrabbySlappy.Anim.Peers");
        send = pi.GetIpcSubscriber<string[], int, string, string, string>("GrabbySlappy.Anim.Send");
        hold = pi.GetIpcSubscriber<int[], object>("GrabbySlappy.Anim.Hold");
        dpsOn = pi.GetIpcSubscriber<bool>("GrabbySlappy.Dps.IsOn");
        dpsStart = pi.GetIpcSubscriber<int, int, bool, bool, string>("GrabbySlappy.Dps.Live.Start");
        dpsStop = pi.GetIpcSubscriber<object>("GrabbySlappy.Dps.Live.Stop");
        posed = pi.GetIpcSubscriber<List<(int, int, int)>>("GrabbySlappy.Dps.Pose.Pairs");
        pose = pi.GetIpcSubscriber<int, int, int, bool>("GrabbySlappy.Dps.Pose.Add");
        unpose = pi.GetIpcSubscriber<int, int, int, bool>("GrabbySlappy.Dps.Pose.Remove");
        received = pi.GetIpcSubscriber<string, int, string, string, long, object>("GrabbySlappy.Anim.Received");
        received.Subscribe(OnReceived);
    }

    /// <summary>Whether a Slappy with animation sync is loaded.</summary>
    public bool Ready { get; private set; }

    /// <summary>Whether DPS is switched on in Slappy: enough for one in GPose.</summary>
    public bool DpsOn { get; private set; }

    /// <summary>Whether that Slappy can also start one between live players.</summary>
    public bool DpsLive { get; private set; }

    /// <summary>The user's own id at Slappy's relay; null while it isn't connected.</summary>
    public string? Self { get; private set; }

    public IReadOnlyList<Peer> Peers { get; private set; } = [];

    /// <summary>From whom, the token, what (<c>data</c>, <c>declined</c> or <c>gone</c>), the packet, and their clock when it was sent (Unix ms).</summary>
    public event Action<string, int, string, string, long>? Received;

    /// <summary>Asks Slappy again every second; it also tells Slappy that Plappy is here.</summary>
    public void Tick(long now)
    {
        if (now < next)
            return;
        next = now + 1000;
        Ready = Call(version.InvokeFunc, 0) == Version;
        DpsOn = Call(dpsOn.InvokeFunc, false);
        DpsLive = DpsOn && dpsStart.HasFunction;
        Self = null;
        Peers = [];
        if (!Ready)
            return;
        try
        {
            using var document = JsonDocument.Parse(Call(peers.InvokeFunc, "{}"));
            Self = document.RootElement.TryGetProperty("self", out var self) && self.GetString() is { Length: > 0 } uid ? uid : null;
            if (document.RootElement.TryGetProperty("peers", out var list))
                Peers = [.. list.EnumerateArray().Select(peer => new Peer(peer.GetProperty("uid").GetString()!, peer.GetProperty("name").GetString()!, peer.GetProperty("index").GetInt32(),
                    peer.GetProperty("policy").GetString()!, peer.GetProperty("ready").GetBoolean(), peer.GetProperty("token").GetInt32()))];
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            log.Warning(e, "Slappy's list of people couldn't be read.");
        }
    }

    /// <summary>Tells <paramref name="uids"/> a packet until the next one under the same token; an empty one ends it. Why not, or null.</summary>
    public string? Send(string[] uids, int token, string title, string packet) =>
        Call(() => send.InvokeFunc(uids, token, title, packet), "Slappy & Grabby isn't running.") is { Length: > 0 } why ? why : null;

    /// <summary>The actors Plappy times and places, so Slappy leaves them alone; asked again while it lasts.</summary>
    public void Hold(int[] indexes) => Call(() => { hold.InvokeAction(indexes); return true; }, false);

    /// <summary>
    /// Starts a DPS between you and <paramref name="partner"/>, theirs into you when you <paramref name="receive"/>. Their Slappy asks them by its
    /// own DPS permission; yours asks you as well when <paramref name="ask"/> says it wasn't your idea. Why not, or null.
    /// </summary>
    public string? StartDps(int partner, int spot, bool receive, bool ask)
    {
        startedDps = true;
        return Call(() => dpsStart.InvokeFunc(partner, spot, receive, ask), "Slappy & Grabby is missing or too old.") is { Length: > 0 } why ? why : null;
    }

    /// <summary>Poses a DPS between two GPose actors; why not, or null. One the user already posed stays theirs.</summary>
    public string? PoseDps(int giver, int receiver, int spot)
    {
        if (!Call(dpsOn.InvokeFunc, false))
            return "it's switched off in Slappy & Grabby.";
        if (Call(posed.InvokeFunc, []).Contains((giver, receiver, spot)))
            return null;
        if (!Call(() => pose.InvokeFunc(giver, receiver, spot), false))
            return "Slappy & Grabby didn't take it.";
        own.Add((giver, receiver, spot));
        var now = Call(posed.InvokeFunc, []);
        return own.RemoveAll(pair => !now.Contains(pair)) > 0 ? "one of them ended another. In GPose, Slappy & Grabby has whoever gives in one place at a time." : null;
    }

    /// <summary>Ends every DPS started from here.</summary>
    public void StopDps()
    {
        if (startedDps)
            Call(() => { dpsStop.InvokeAction(); return true; }, false);
        startedDps = false;
        foreach (var (giver, receiver, spot) in own)
            Call(() => unpose.InvokeFunc(giver, receiver, spot), false);
        own.Clear();
    }

    private void OnReceived(string uid, int token, string kind, string data, long sentAt) => Received?.Invoke(uid, token, kind, data, sentAt);

    private T Call<T>(Func<T> call, T without)
    {
        try { return call(); }
        catch (IpcNotReadyError) { return without; }
        catch (Exception e)
        {
            if (!warned)
                log.Warning(e, "A call to Slappy failed.");
            warned = true;
            return without;
        }
    }

    public void Dispose() => received.Unsubscribe(OnReceived);
}

/// <summary>Your own temporary offset in Simple Heels, which its sync carries to everyone who sees you.</summary>
internal sealed class HeelsLink(IDalamudPluginInterface pi, ICommandManager commands)
{
    private readonly ICallGateSubscriber<string> you = pi.GetIpcSubscriber<string>("SimpleHeels.GetLocalPlayer");

    public bool Ready => pi.InstalledPlugins.Any(plugin => plugin is { InternalName: "SimpleHeels", IsLoaded: true });

    /// <summary>Whether an offset of Plappy's is on.</summary>
    public bool Set { get; private set; }

    /// <summary>The height your shoes give you there, which an offset takes the place of.</summary>
    public float OwnHeight
    {
        get
        {
            try
            {
                using var document = JsonDocument.Parse(you.InvokeFunc());
                return document.RootElement.TryGetProperty("DefaultOffset", out var height) ? height.GetSingle() : 0;
            }
            catch (Exception e) when (e is IpcError or JsonException or InvalidOperationException or FormatException) { return 0; }
        }
    }

    public void Put(Vector3 offset, float turn)
    {
        Set = commands.ProcessCommand(string.Create(CultureInfo.InvariantCulture,
            $"/heels temp set height {offset.Y:0.#####} forward {offset.Z:0.#####} left {offset.X:0.#####} rotate {turn:0.###} silent"));
    }

    public void Reset()
    {
        if (Set)
            Clear();
    }

    /// <summary>Takes any temporary offset off, also one the user set there.</summary>
    public void Clear()
    {
        Set = false;
        commands.ProcessCommand("/heels temp reset");
    }
}

/// <summary>Glamourer's designs, for the partner Plappy spawns in GPose.</summary>
internal sealed class GlamourerLink(IDalamudPluginInterface pi, IPluginLog log)
{
    private const int ApiMajor = 1, Success = 0, NothingDone = 1;
    // Glamourer.Api's ApplyFlag: equipment and customization, kept on through a redraw.
    private const ulong Flags = 2 | 4;
    private const ushort AnyWorld = ushort.MaxValue;

    private readonly ICallGateSubscriber<(int, int)> version = pi.GetIpcSubscriber<(int, int)>("Glamourer.ApiVersion.V2");
    private readonly ICallGateSubscriber<Dictionary<Guid, string>> designs = pi.GetIpcSubscriber<Dictionary<Guid, string>>("Glamourer.GetDesignList.V2");
    private readonly ICallGateSubscriber<Guid, int, uint, ulong, int> apply = pi.GetIpcSubscriber<Guid, int, uint, ulong, int>("Glamourer.ApplyDesign");
    private readonly ICallGateSubscriber<int, uint, (int, string?)> state = pi.GetIpcSubscriber<int, uint, (int, string?)>("Glamourer.GetStateBase64");
    private readonly ICallGateSubscriber<object, int, uint, ulong, int> put = pi.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState");
    private readonly ICallGateSubscriber<string, ushort, uint, int> forget = pi.GetIpcSubscriber<string, ushort, uint, int>("Glamourer.DeletePlayerState");

    public bool Ready
    {
        get
        {
            try { return version.HasFunction && version.InvokeFunc().Item1 == ApiMajor; }
            catch (IpcError) { return false; }
        }
    }

    public List<(Guid Id, string Name)> Designs()
    {
        try { return Ready ? [.. designs.InvokeFunc().Select(pair => (pair.Key, pair.Value)).OrderBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase)] : []; }
        catch (IpcError e)
        {
            log.Warning(e, "Could not list Glamourer's designs.");
            return [];
        }
    }

    public bool Apply(int index, Guid design) => Try(() => apply.InvokeFunc(design, index, 0, Flags), "apply a Glamourer design") is Success or NothingDone;

    /// <summary>What Glamourer has an actor look like; null when it doesn't know them.</summary>
    public string? State(int index)
    {
        string? found = null;
        Try(() =>
        {
            (var code, found) = state.InvokeFunc(index, 0);
            return code;
        }, "read a Glamourer state");
        return found is { Length: > 0 } ? found : null;
    }

    public void Put(int index, string look) => Try(() => put.InvokeFunc(look, index, 0, Flags), "apply a Glamourer state");

    /// <summary>Drops what Glamourer keeps for a name, which it would put on the next actor called that.</summary>
    public void Forget(string name) => Try(() => forget.InvokeFunc(name, AnyWorld, 0), "drop a Glamourer state");

    private int Try(Func<int> call, string what)
    {
        try { return Ready ? call() : -1; }
        catch (IpcError e)
        {
            log.Warning(e, $"Could not {what}.");
            return -1;
        }
    }
}

/// <summary>Customize+'s profiles, for a spawned partner: read from whoever they are copied from, and put on them as one it never saves.</summary>
internal sealed class SizesLink(IDalamudPluginInterface pi, IPluginLog log)
{
    private readonly ICallGateSubscriber<ushort, (int, Guid?)> active = pi.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter");
    private readonly ICallGateSubscriber<Guid, (int, string?)> read = pi.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId");
    private readonly ICallGateSubscriber<ushort, string, (int, Guid?)> put = pi.GetIpcSubscriber<ushort, string, (int, Guid?)>("CustomizePlus.Profile.SetTemporaryProfileOnCharacter");
    private readonly ICallGateSubscriber<Guid, int> delete = pi.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId");

    /// <summary>The profile on an actor; null for none.</summary>
    public string? Read(int index) => Call(() => active.InvokeFunc((ushort)index) is (0, { } id) && read.InvokeFunc(id) is (0, { Length: > 0 } profile) ? profile : null, null);

    public Guid? Put(int index, string profile) => Call(() => put.InvokeFunc((ushort)index, profile) is (0, var id) ? id : null, null);

    public void Delete(Guid id) => Call(() => delete.InvokeFunc(id), 0);

    private T Call<T>(Func<T> call, T without)
    {
        try { return call(); }
        catch (IpcNotReadyError) { return without; }
        catch (IpcError e)
        {
            log.Warning(e, "A call to Customize+ failed.");
            return without;
        }
    }
}
