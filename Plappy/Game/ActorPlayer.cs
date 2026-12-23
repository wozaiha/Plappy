using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;
using Plappy.Library;
using Plappy.Sync;

namespace Plappy.Game;

/// <summary>
/// Timelines started, held and kept in time on actors, on this screen only. What an actor had before (its mode and base timeline) goes back
/// when it is let go. A clip that moves bones the actor hasn't crashes the game later, so <see cref="Problem"/> comes before every play and a
/// redraw takes the hold off until the new body is checked. Every call looks the actor up again. Framework thread only.
/// </summary>
internal sealed unsafe class ActorPlayer(IObjectTable objects, IPluginLog log)
{
    private const ushort Idle = 3;
    private const float DurationTolerance = 1e-3f;
    private const int MaxControls = 64;

    private sealed record Held(nint Address, CharacterModes Mode, byte ModeParam, ushort Base, ushort Before, (int, int) Size);

    private readonly Dictionary<int, Held> held = [];
    private readonly Dictionary<(string Path, long Size, long Written), List<ClipFacts>> facts = [];

    public Character* At(int index)
    {
        var address = objects.GetObjectAddress(index);
        return address == 0 || !((Character*)address)->GameObject.IsCharacter() ? null : (Character*)address;
    }

    /// <summary>The body skeleton's bones and float slots; null while the actor isn't drawn (a redraw takes it away for a few frames).</summary>
    public static (int Bones, int Floats)? Skeleton(Character* character)
    {
        var drawn = character == null || character->GameObject.DrawObject == null ? null : character->GetCharacterBase();
        if (drawn == null || drawn->Skeleton == null || drawn->Skeleton->PartialSkeletonCount < 1 || drawn->Skeleton->PartialSkeletons == null)
            return null;
        var animated = drawn->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(0);
        return animated == null || animated->Skeleton == null || animated->AnimationControls.Length == 0 ? null : (animated->Skeleton->Bones.Length, animated->Skeleton->FloatSlots.Length);
    }

    /// <summary>The human body an actor is drawn with, when it is an adult's Plappy plays on; null for anyone else, or while they aren't drawn.</summary>
    public static Race? Body(Character* character)
    {
        var drawn = character == null || character->GameObject.DrawObject == null ? null : character->GetCharacterBase();
        if (drawn == null || drawn->GetModelType() != CharacterBase.ModelType.Human)
            return null;
        var human = (Human*)drawn;
        // The look it is drawn with, and the one it has: another may be about to be drawn. Byte 0 is the race, 2 the body type.
        var worn = human->Customize.Data;
        var own = character->DrawData.CustomizeData.Data;
        return Race.Adult(human->RaceSexId, worn[0], worn[2]) && Race.Adult(human->RaceSexId, own[0], own[2]) ? Race.Of(human->RaceSexId) : null;
    }

    /// <summary>Why the actor can't play the clips of <paramref name="file"/> now, or null when they are safe on it.</summary>
    public string? Problem(int index, string file)
    {
        var character = At(index);
        if (Skeleton(character) is not { } size)
            return "They aren't drawn yet.";
        if (Body(character) == null)
            return "Only adult player characters can take part.";
        if (character->Mode is CharacterModes.Mounted or CharacterModes.RidingPillion)
            return "Get off the mount first.";
        try
        {
            var clips = Facts(file);
            return clips.Count == 0 ? "The animation file is empty."
                : clips.All(clip => clip.Bones <= size.Bones && clip.Floats <= size.Floats) ? null
                : "This animation moves bones the character doesn't have. It needs a skeleton mod such as IVCS.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.Warning(e, $"Could not check {file}.");
            return "The animation file couldn't be read.";
        }
    }

    /// <summary>The clips of a PAP on disk, read again when it changes.</summary>
    public List<ClipFacts> Facts(string file)
    {
        var info = new FileInfo(file);
        var key = (file, info.Length, info.LastWriteTimeUtc.Ticks);
        if (facts.TryGetValue(key, out var known))
            return known;
        if (facts.Count > 256)
            facts.Clear();
        return facts[key] = Havok.Facts(File.ReadAllBytes(file));
    }

    /// <summary>Seconds the longest clip of a PAP takes; 0 when it can't be read.</summary>
    public float Length(string file)
    {
        try { return Facts(file).Select(clip => clip.Duration).DefaultIfEmpty(0).Max(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return 0; }
    }

    /// <summary>The timeline the actor's body plays now.</summary>
    public ushort Playing(int index)
    {
        var character = At(index);
        return character == null ? (ushort)0 : character->Timeline.TimelineSequencer.TimelineIds[0];
    }

    /// <summary>Whether Plappy holds a timeline on the actor.</summary>
    public bool Holds(int index) => held.ContainsKey(index);

    /// <summary>Plays a timeline on the actor and holds it there; the caller has checked <see cref="Problem"/>.</summary>
    public void Force(int index, ushort timeline)
    {
        var character = At(index);
        if (Skeleton(character) is not { } size)
            return;
        var before = held.GetValueOrDefault(index) is { } known && known.Address == (nint)character
            ? known with { Size = size }
            : new Held((nint)character, character->Mode, character->ModeParam, character->Timeline.BaseOverride, Playing(index), size);
        held[index] = before;
        character->SetMode(CharacterModes.AnimLock, 0);
        character->Timeline.BaseOverride = timeline;
        character->Timeline.TimelineSequencer.PlayTimeline(timeline);
    }

    /// <summary>
    /// Plays an upper body timeline once over whatever the actor does, which stays as it is; the caller has checked <see cref="Problem"/>.
    /// </summary>
    public void PlayOver(int index, ushort timeline)
    {
        var character = At(index);
        if (Skeleton(character) != null)
            character->Timeline.TimelineSequencer.PlayTimeline(timeline);
    }

    /// <summary>
    /// Takes the hold off actors whose body went or changed, before the game plays the held timeline on a new body nobody checked. They are
    /// forced again by whoever holds them.
    /// </summary>
    public void Tick()
    {
        foreach (var (index, hold) in held.ToArray())
        {
            var character = At(index);
            if (character == null || (nint)character != hold.Address)
                held.Remove(index);
            else if (Skeleton(character) != hold.Size)
            {
                held.Remove(index);
                WriteBack(character, hold);
            }
        }
    }

    /// <summary>Lets an actor go: its own mode and base timeline come back, and what it played before goes on.</summary>
    public void Release(int index)
    {
        if (!held.Remove(index, out var hold))
            return;
        var character = At(index);
        if (character == null || (nint)character != hold.Address)
            return;
        WriteBack(character, hold);
        if (Skeleton(character) == hold.Size)
            character->Timeline.TimelineSequencer.PlayTimeline(hold.Base != 0 ? hold.Base : hold.Before != 0 ? hold.Before : Idle);
    }

    public void ReleaseAll()
    {
        foreach (var index in held.Keys.ToArray())
            Release(index);
    }

    /// <summary>
    /// Moves the clips of <paramref name="file"/> on the actor to where they should be <paramref name="elapsed"/> seconds after the start,
    /// when they are off by more than anyone sees. Whether one of them was there. A clip is known by its length.
    /// </summary>
    public bool Keep(int index, string file, double elapsed, float lead, bool loops)
    {
        var character = At(index);
        if (Skeleton(character) == null)
            return false;
        List<ClipFacts> clips;
        try { clips = Facts(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
        var found = false;
        for (var buffer = 0; buffer < 2; buffer++)
        {
            var animated = character->GetCharacterBase()->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(buffer);
            if (animated == null || animated->AnimationControls.Length is < 1 or > MaxControls || animated->AnimationControls.Data == null)
                continue;
            for (var i = 0; i < animated->AnimationControls.Length; i++)
            {
                var control = (hkaDefaultAnimationControl*)animated->AnimationControls[i].Value;
                if (control == null || control->Binding.ptr == null || control->Binding.ptr->Animation.ptr == null)
                    continue;
                var duration = control->Binding.ptr->Animation.ptr->Duration;
                if (!clips.Any(clip => Math.Abs(clip.Duration - duration) < DurationTolerance))
                    continue;
                found = true;
                var target = Phase.Target(elapsed, lead, duration, loops);
                if (Phase.Off(control->LocalTime, target, duration, loops))
                    control->LocalTime = target;
            }
        }
        return found;
    }

    // Through the game's own call: on you, the lock also sets a condition that blocks emotes and more until it is told of the change.
    private static void WriteBack(Character* character, Held hold)
    {
        character->Timeline.BaseOverride = hold.Base;
        character->SetMode(hold.Mode, hold.ModeParam);
    }
}
