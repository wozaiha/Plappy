namespace Plappy.Sync;

/// <summary>
/// Where a clip should be now, and how far off it is. Every client keeps all the actors on its own screen to one clock, so they stay together
/// however late an emote or a redraw came. No game access: the offline tests compile this file.
/// </summary>
internal static class Phase
{
    /// <summary>
    /// How far a clip may drift before it is moved, in seconds: under two frames at 60 fps shows nothing, and moving it more often would show.
    /// </summary>
    public const float Tolerance = .03f;

    /// <summary>The clip's time <paramref name="elapsed"/> seconds after the start; a clip that doesn't loop stays on its end.</summary>
    public static float Target(double elapsed, float lead, float duration, bool loops)
    {
        if (!(duration > 0) || !double.IsFinite(elapsed))
            return 0;
        var time = elapsed + lead;
        if (!loops)
            return (float)Math.Clamp(time, 0, duration);
        time %= duration;
        return (float)(time < 0 ? time + duration : time);
    }

    /// <summary>
    /// Which round of <paramref name="length"/> seconds it is, and how far into it, <paramref name="elapsed"/> seconds after the start. Every
    /// client counts from the same start, so they begin each round together.
    /// </summary>
    public static (int Round, double Elapsed) Round(double elapsed, double length)
    {
        if (!(length > 0) || !(elapsed >= length))
            return (0, elapsed);
        var round = (int)Math.Min(elapsed / length, int.MaxValue);
        return (round, elapsed - round * length);
    }

    /// <summary>How far <paramref name="actual"/> is behind <paramref name="target"/>, the short way round a loop.</summary>
    public static float Error(float actual, float target, float duration, bool loops)
    {
        var error = target - actual;
        if (!loops || !(duration > 0))
            return error;
        error %= duration;
        return error > duration / 2 ? error - duration : error < -duration / 2 ? error + duration : error;
    }

    public static bool Off(float actual, float target, float duration, bool loops) => Math.Abs(Error(actual, target, duration, loops)) > Tolerance;
}
