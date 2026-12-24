using Plappy.Sync;

namespace Plappy.Library;

/// <summary>
/// Finds the roles that face the wrong way. Most mods make everyone on one spot, facing one way; some make them facing each other, and then a
/// role has to be turned round. Where the bodies meet tells which: a shaft at a spot that is open to it only after a half turn. The pelvises alone
/// don't, since they hardly move when turned. In doubt a role stays as it was made: some are meant to face the same way.
/// The numbers come from the author's own library: those who are wrong meet within 3 cm once turned (one mouth within 6), and the doubtful ones
/// come to 9 at best, or are nearly as close as they were made. No game access: the offline tests compile this file.
/// </summary>
internal static class FacingGuess
{
    // Metres: it meets this near once turned, and as it was made not even this far off.
    private const float Meets = .06f, Apart = .15f;
    private const float Nearer = 3;
    // Degrees.
    private const float Toward = 45, Open = 65;

    /// <summary>
    /// The degrees each of <paramref name="actors"/> is to be turned by, 0 or 180. The first never is, nor one that is <paramref name="held"/>.
    /// Only their turns count, not where else they are put: that is the user's own nudge over what the mod has.
    /// </summary>
    public static float[] Find(IReadOnlyList<WireActor> actors, Func<int, bool> held)
    {
        var turns = new float[actors.Count];
        // A clip made for a body Plappy doesn't play on is nobody's here.
        if (actors.Count < 2 || actors.Any(actor => Race.Of(actor.Clip.Race) == null))
            return turns;
        actors = [.. actors.Select(actor => actor with { Place = new Placement(0, 0, 0, actor.Place.Turn) })];
        var settled = actors.Where((_, role) => role == 0 || held(role)).ToList();
        var open = Enumerable.Range(1, actors.Count - 1).Where(role => !held(role)).ToList();
        // The surest first, each against those who already stand right: two who both have to turn would look right to each other.
        while (open.Count > 0)
        {
            var (role, actor, turn, _) = open.Select(each => Settle(each, actors[each], settled)).MinBy(each => each.Cost);
            turns[role] = turn;
            settled.Add(actor);
            open.Remove(role);
        }
        return turns;
    }

    /// <summary>The animation with its roles turned by <paramref name="turns"/> where they stand, for playing; the library's own stays as it is.</summary>
    public static PairAnimation Put(PairAnimation animation, IReadOnlyList<float> turns)
    {
        var placed = animation.Clone();
        foreach (var (role, turn) in placed.Roles.Zip(turns))
            role.Turn += turn;
        return placed;
    }

    private static (int Role, WireActor Actor, float Turn, float Cost) Settle(int role, WireActor made, List<WireActor> settled)
    {
        var turned = made with { Place = made.Place with { Turn = made.Place.Turn + 180 } };
        var (asMade, after) = (Contact(made, settled), Contact(turned, settled));
        return after.Joined < Meets && asMade.Joined > Apart && asMade.Near > Nearer * after.Joined ? (role, turned, 180, after.Joined) : (role, made, 0, asMade.Joined);
    }

    /// <summary>
    /// How near a shaft and a spot for it come between someone and any of the others, whoever gives: whichever way they point, and only when they
    /// point at each other.
    /// </summary>
    private static (float Near, float Joined) Contact(WireActor actor, List<WireActor> others)
    {
        var (near, joined) = (float.MaxValue, float.MaxValue);
        foreach (var other in others)
        {
            Between(actor, other);
            Between(other, actor);
        }
        return (near, joined);

        void Between(WireActor giver, WireActor receiver)
        {
            // Someone whose shaft isn't posed doesn't give to someone whose is.
            if (!giver.Clip.Posed && receiver.Clip.Posed)
                return;
            var pair = new DpsGuess.Pair(giver, receiver);
            foreach (var (opening, outOf) in new[] { (Mark.Pussy, Mark.PussyOut), (Mark.Butthole, Mark.ButtholeOut) })
            {
                var posture = pair.Posture(opening, outOf);
                Add(pair.Shaft(opening).Off, posture.Line <= Toward && posture.Way <= Open);
            }
            Add(giver.Clip.Posed ? pair.Shaft(Mark.Mouth).Off : pair.Crotch(Mark.Mouth), true);
        }

        void Add(float off, bool facing)
        {
            near = Math.Min(near, off);
            if (facing)
                joined = Math.Min(joined, off);
        }
    }
}
