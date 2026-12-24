using Plappy.Sync;

namespace Plappy.Library;

/// <summary>
/// The library's entry for an animation someone else started: the packet has its names and timelines, not its id, which only means something in
/// the host's library. No game access: the offline tests compile this file.
/// </summary>
internal sealed record PlayedAs(PairAnimation Animation, int Mine, int Host)
{
    /// <summary>The entry with the same roles from the same mod, by its name when there are several; null when none or more than one fits.</summary>
    public static PlayedAs? Find(IEnumerable<PairAnimation> library, HostPacket packet, string self)
    {
        var mine = packet.Roles.FirstOrDefault(role => role.Uid == self);
        if (mine == null)
            return null;
        var fits = new List<PlayedAs>();
        foreach (var animation in library)
            if (animation.Roles.Count == packet.Roles.Count && PairPacket.Tells(packet.Source, animation.Source) &&
                animation.Roles.TrueForAll(role => packet.Roles.Any(told => Plays(role, told))) && packet.Roles.All(told => animation.Roles.Exists(role => Plays(role, told))) &&
                Role(animation, mine) is { } me && Role(animation, packet.Roles[0]) is { } host && me != host)
                fits.Add(new PlayedAs(animation, me, host));
        return fits is [var only] ? only : Named(fits, fit => fit.Animation.Name, packet.Name) is [var named] ? named : null;
    }

    /// <summary>
    /// Where the host stands from the first role's spot, which your saved spot is kept from. Between more than two the packet says it: whoever
    /// started it may have the role turned round. Between two it is the library's: yours is only ever kept against that same role.
    /// </summary>
    public Placement HostPlace(HostPacket packet) => Host != 0 && Animation.Roles.Count > 2 && packet.Roles.FirstOrDefault(role => Role(Animation, role) == 0) is { } first
        ? default(Placement).From(first.Place).On(Placement.Of(Animation.Roles[0])) : Placement.Of(Animation.Roles[Host]);

    private static int? Role(PairAnimation animation, PacketRole told)
    {
        var same = Enumerable.Range(0, animation.Roles.Count).Where(i => Plays(animation.Roles[i], told)).ToList();
        return same is [var one] ? one : Named(same, i => animation.Roles[i].Name, told.Name) is [var named] ? named : null;
    }

    /// <summary>Also on another of the role's timelines than the one picked here: whoever started it chose.</summary>
    private static bool Plays(AnimRole role, PacketRole told) => role.Variants.Append(role.Key).Any(key => AnimPaths.Family(key) == AnimPaths.Family(told.Key));

    /// <summary>Those called just that, else those whose longer name was cut to it.</summary>
    private static List<T> Named<T>(List<T> of, Func<T, string> name, string told) =>
        of.FindAll(each => name(each) == told) is { Count: > 0 } exact ? exact : of.FindAll(each => PairPacket.Tells(told, name(each)));
}
