using System.Globalization;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Plappy.Library;

namespace Plappy.Sync;

/// <summary>Where a role stands from the host's spot: metres left, up and forward, and degrees turned.</summary>
internal readonly record struct Placement(float Left, float Up, float Forward, float Turn)
{
    public static Placement Of(AnimRole role) => new(role.Left, role.Up, role.Forward, role.Turn);

    /// <summary>A point on someone standing here, as seen from the host's spot.</summary>
    public Vector3 Put(Vector3 at) => Vector3.Transform(at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Turn * MathF.PI / 180)) + new Vector3(Left, Up, Forward);

    /// <summary>This spot as seen from <paramref name="host"/>'s: roles are set from the first one, but whoever starts stands still.</summary>
    public Placement From(Placement host)
    {
        var away = Vector3.Transform(new Vector3(Left - host.Left, Up - host.Up, Forward - host.Forward), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -host.Turn * MathF.PI / 180));
        return new Placement(away.X, away.Y, away.Z, (Turn - host.Turn) % 360);
    }

    /// <summary><see cref="From"/> undone: a spot seen from <paramref name="host"/>'s, as seen from where theirs is.</summary>
    public Placement On(Placement host)
    {
        var away = Vector3.Transform(new Vector3(Left, Up, Forward), Quaternion.CreateFromAxisAngle(Vector3.UnitY, host.Turn * MathF.PI / 180));
        return new Placement(host.Left + away.X, host.Up + away.Y, host.Forward + away.Z, (Turn + host.Turn) % 360);
    }

    /// <summary>Where someone is from the host, both by their place in the world and the way they face (radians): <see cref="LineUp.Spot"/> undone.</summary>
    public static Placement Between(Vector3 host, float hostYaw, Vector3 at, float yaw)
    {
        var away = Vector3.Transform(at - host, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -hostYaw));
        return new Placement(away.X, away.Y, away.Z, LineUp.Wrap(yaw - hostYaw) * 180 / MathF.PI);
    }
}

/// <summary>
/// One person of a shared animation as the host describes them: who, which timeline, and the file by its SHA1 and size, so each client finds
/// its own copy. <paramref name="Carrier"/> is the game path the host has the file loaded under for the sync plugins, or empty.
/// </summary>
internal sealed record PacketRole(string Uid, string Name, string Key, string Hash, long Size, string Carrier, Placement Place, float Lead);

/// <summary>
/// What the host tells everyone: the roles, theirs first, and once everybody is ready, when it starts (the host's clock, Unix ms; 0 before).
/// </summary>
internal sealed record HostPacket(string Session, string Name, string Source, long Start, IReadOnlyList<PacketRole> Roles)
{
    /// <summary>The DPS that goes with it, by the places in <see cref="Roles"/>.</summary>
    public IReadOnlyList<DpsLink> Dps { get; init; } = [];

    /// <summary>Milliseconds a round of an emote that plays once takes, when it is played again and again; 0 for a loop, or one that ends.</summary>
    public int Round { get; init; }

    /// <summary>
    /// The height the host's shoes give them. The others are placed from where the host stands, that much higher, and not from where Simple
    /// Heels has the host drawn. Null from a Plappy that doesn't tell it (1.0.0).
    /// </summary>
    public float? Height { get; init; }
}

internal enum JoinStage
{
    /// <summary>Said yes, and looks for the files in their own mods.</summary>
    Looking,

    /// <summary>Looked, and their own file isn't there: the host has the sync plugins carry it.</summary>
    Missing,

    /// <summary>Has their file, and gets into the pose or onto their spot.</summary>
    Preparing,

    Ready,
    Failed,
}

/// <summary>What someone invited answers the host.</summary>
internal sealed record JoinPacket(string Session, JoinStage Stage, string Why)
{
    /// <summary>Where they put themselves, from the host's spot; null while they stand where the host's packet says.</summary>
    public Placement? Place { get; init; }
}

/// <summary>
/// The packets two Plappys exchange through Slappy's relay, as short JSON. Only names, hashes and times: never a file. Everything read is
/// from another player's client, so it is checked before anything uses it. No game access: the offline tests compile this file.
/// </summary>
internal static partial class PairPacket
{
    /// <summary>The most Slappy takes from Plappy in one state.</summary>
    public const int MaxLength = 2000;
    public const int MaxRoles = RoleGuess.MaxRoles;
    public const long MaxFile = 64L * 1024 * 1024;
    // 2: the answers Missing and Preparing (2026-12-23).
    private const int Version = 2;
    public const int MinRound = 300, MaxRound = 600_000;
    // Letters as they are: escaped, a Japanese name takes six times its length, and three people's don't fit.
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex(@"^((emote|emote_sp)/[a-z0-9_]{1,40}|resident/idle)$")]
    private static partial Regex SafeKey();

    [GeneratedRegex("^[0-9A-F]{40}$")]
    private static partial Regex Sha1();

    [GeneratedRegex("^[0-9a-f]{8}$")]
    private static partial Regex SessionId();

    /// <summary>Names of signs that are written escaped after all (emoji) are cut shorter when it wouldn't fit.</summary>
    public static string Write(HostPacket packet) => Write(packet, 60, 24) is { Length: <= MaxLength } whole ? whole : Write(packet, 12, 6);

    private static string Write(HostPacket packet, int name, int part)
    {
        var roles = new JsonArray();
        foreach (var role in packet.Roles)
            roles.Add(new JsonArray(role.Uid, Cut(role.Name, part), role.Key, role.Hash, role.Size, role.Carrier, Short(role.Place.Left), Short(role.Place.Up), Short(role.Place.Forward),
                Short(role.Place.Turn), Short(role.Lead)));
        var text = new JsonObject { ["v"] = Version, ["k"] = "h", ["s"] = packet.Session, ["n"] = Cut(packet.Name, name), ["m"] = Cut(packet.Source, name), ["t"] = packet.Start, ["r"] = roles };
        if (packet.Dps.Count > 0)
            text["d"] = new JsonArray([.. packet.Dps.Select(link => new JsonArray(link.Giver, link.Receiver, link.Spot))]);
        if (packet.Round > 0)
            text["l"] = packet.Round;
        if (packet.Height is { } height)
            text["h"] = Short(height);
        return text.ToJsonString(Plain);
    }

    public static string Write(JoinPacket packet)
    {
        var text = new JsonObject { ["v"] = Version, ["k"] = "j", ["s"] = packet.Session, ["st"] = (int)packet.Stage, ["w"] = Cut(packet.Why, 100) };
        if (packet.Place is { } place)
            text["o"] = new JsonArray(Short(place.Left), Short(place.Up), Short(place.Forward), Short(place.Turn));
        return text.ToJsonString(Plain);
    }

    /// <summary>A <see cref="HostPacket"/> or <see cref="JoinPacket"/>; null for anything that isn't a sound one.</summary>
    public static object? Read(string text)
    {
        if (text.Length is 0 or > MaxLength)
            return null;
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetProperty("v").GetInt32() != Version || root.GetProperty("s").GetString() is not { } session || !SessionId().IsMatch(session))
                return null;
            return root.GetProperty("k").GetString() switch
            {
                "h" => Host(root, session),
                "j" => Join(root, session),
                _ => null,
            };
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static JoinPacket? Join(JsonElement root, string session)
    {
        var stage = (JoinStage)root.GetProperty("st").GetInt32();
        Placement? place = null;
        if (root.TryGetProperty("o", out var own) && (own.GetArrayLength() != 4 || (place = Place(own, 0)) == null))
            return null;
        return Enum.IsDefined(stage) ? new JoinPacket(session, stage, Clean(root.GetProperty("w").GetString(), 100)) { Place = place } : null;
    }

    /// <summary>Four numbers of a list from <paramref name="first"/> on; null when nobody can stand there.</summary>
    private static Placement? Place(JsonElement node, int first)
    {
        var place = new Placement(node[first].GetSingle(), node[first + 1].GetSingle(), node[first + 2].GetSingle(), node[first + 3].GetSingle());
        return Within(place.Left, 5) && Within(place.Up, 5) && Within(place.Forward, 5) && Within(place.Turn, 360) ? place : null;
    }

    private static HostPacket? Host(JsonElement root, string session)
    {
        var list = root.GetProperty("r");
        if (list.GetArrayLength() is < 2 or > MaxRoles)
            return null;
        var roles = new List<PacketRole>();
        foreach (var node in list.EnumerateArray())
        {
            if (node.GetArrayLength() != 11 || node[0].GetString() is not { Length: > 0 and <= 128 } uid || node[2].GetString() is not { } key || !SafeKey().IsMatch(key) ||
                node[3].GetString() is not { } hash || !Sha1().IsMatch(hash) || node[4].GetInt64() is not (> 0 and <= MaxFile) || node[5].GetString() is not { } carrier ||
                carrier.Length > 0 && AnimPaths.Parse(carrier) == null)
                return null;
            var lead = node[10].GetSingle();
            if (Place(node, 6) is not { } place || !Within(lead, 60))
                return null;
            roles.Add(new PacketRole(uid, Clean(node[1].GetString(), 24), key, hash, node[4].GetInt64(), carrier, place, lead));
        }
        var dps = new List<DpsLink>();
        if (root.TryGetProperty("d", out var links))
            foreach (var node in links.EnumerateArray())
            {
                if (dps.Count == DpsLink.Most || node.GetArrayLength() != 3 || new DpsLink(node[0].GetInt32(), node[1].GetInt32(), node[2].GetInt32()) is not { } link || !link.Fits(roles.Count))
                    return null;
                dps.Add(link);
            }
        var round = root.TryGetProperty("l", out var length) ? length.GetInt32() : 0;
        if (round != 0 && round is < MinRound or > MaxRound)
            return null;
        float? height = root.TryGetProperty("h", out var shoes) ? shoes.GetSingle() : null;
        if (height is { } raised && !Within(raised, 5))
            return null;
        return roles.DistinctBy(role => role.Uid).Count() != roles.Count
            ? null
            : new HostPacket(session, Clean(root.GetProperty("n").GetString(), 60), Clean(root.GetProperty("m").GetString(), 60), root.GetProperty("t").GetInt64(), roles) { Dps = dps, Round = round, Height = height };
    }

    public static string NewSession() => Random.Shared.Next().ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>Whether a name a packet told is <paramref name="name"/>, which it may have cut short.</summary>
    public static bool Tells(string told, string name) => told.Length > 0 && Clean(name, 60).StartsWith(told, StringComparison.Ordinal);

    private static bool Within(float value, float limit) => float.IsFinite(value) && Math.Abs(value) <= limit;

    private static double Short(float value) => Math.Round(value, 4);

    // Never half of a character that takes two.
    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    // Names from others are shown in the window: no line breaks, control characters or ImGui id marks.
    private static string Clean(string? text, int length) => text == null ? string.Empty : Cut(new string([.. text.Where(c => !char.IsControl(c))]).Replace("##", "# #"), length);
}
