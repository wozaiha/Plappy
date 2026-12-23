using System.Globalization;

namespace Plappy.Sync;

/// <summary>
/// Which invitations this client takes. Slappy asks about a token once and then hands on everything said under it, so a yes counts for the one
/// animation that token names, until it ends. No game access: the offline tests compile this file.
/// </summary>
internal sealed class Invitations
{
    private readonly HashSet<string> over = [];

    /// <summary>What Slappy knows a session by.</summary>
    public static int Token(string session) => int.Parse(session, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>A session that ended here, or was refused: nothing said under it later starts it again.</summary>
    public void Over(string session) => over.Add(session);

    /// <summary>Whether <paramref name="host"/>, sent by <paramref name="from"/> under <paramref name="token"/>, is one to join now.</summary>
    public bool Takes(HostPacket host, string from, int token, PairSession? running)
    {
        if (Token(host.Session) != token || over.Contains(host.Session) || host.Session == running?.Id)
            return false;
        // Two who invited each other at once: the lower id goes on, so both sides end up in the same one.
        return running is not { Host: true, Stage: SessionStage.Preparing } || running.Invited.All(person => person.Uid != from) ||
            string.CompareOrdinal(host.Session, running.Id) < 0;
    }
}
