using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Plappy.Library;
using Plappy.Sync;

namespace Plappy.Game;

/// <summary>
/// Moving yourself by hand, and the places kept with an animation. Alone or as the one who started it, you are moved from where you stand; the
/// others are lined up with that spot, so they stay where they are. Someone who joined stands on a spot of the host's, so theirs is another
/// spot, which the host is told: its screen would put them back otherwise.
/// </summary>
internal sealed unsafe partial class Director
{
    // The library's animation that plays, your role in it, and the spot of the host's role when you joined.
    private (string Id, int Role, Placement Host)? entry;
    // Waits for the emote it goes on.
    private Placement? savedOffset;
    private Placement? ownSpot;
    private Placement givenSpot;
    private bool moving;
    private (Vector3 At, float Yaw, Vector3 Offset, float Turn) movedTo;

    private bool Joined => session is { Host: false } && stage != null;

    /// <summary>Why you can't be moved now, or null.</summary>
    public string? MoveProblem => !heels.Ready ? "Moving yourself needs Simple Heels."
        : client.IsGPosing ? "In GPose, move your character with your posing plugin."
        : Blocked() ?? (Movable(player.At(0)) ? null : "Simple Heels can only move you in a looping emote, or while you sit or lie down.");

    /// <summary>Whether the animation that plays is one of your library's, so a place can be kept with it.</summary>
    public bool CanSave => startedOn && entry != null;

    /// <summary>Whether a place is kept for the way you play the animation now.</summary>
    public bool HasSaved => entry is { } playing && library.Note(playing.Id) is { } note && (Joined ? note.Spots : note.Offsets).ContainsKey(playing.Role);

    /// <summary>Where you are drawn.</summary>
    public (Vector3 At, float Yaw)? Drawn() => Stage.Place(player.At(0), out var yaw) is { } at ? (at, yaw) : null;

    private static bool Movable(Character* character) =>
        character != null && character->GameObject.DrawObject != null && character->Mode is CharacterModes.EmoteLoop or CharacterModes.InPositionLoop;

    /// <summary>Has you drawn there from now on; <see cref="MoveDone"/> once you stay.</summary>
    public void MoveTo(Vector3 at, float yaw)
    {
        if (MoveProblem != null)
            return;
        var you = player.At(0);
        Vector3 stands = you->GameObject.Position;
        var from = Joined && Host(out _) is { } host ? host : stands;
        if (Vector3.Distance(at, from) is > LineUp.Reach and var far)
            at = from + (at - from) * LineUp.Reach / far;
        var (offset, turn) = LineUp.Shift(stands, you->GameObject.Rotation, at, yaw);
        savedOffset = null;
        moving = true;
        movedTo = (at, yaw, offset, turn);
        heels.Put(offset, turn);
    }

    public void MoveDone()
    {
        if (!moving)
            return;
        moving = false;
        if (Joined && Host(out var hostYaw) is { } host)
            Stand(Placement.Between(host, hostYaw, movedTo.At, movedTo.Yaw), movedTo.Offset, movedTo.Turn);
    }

    /// <summary>Takes it back: to where you stand, or to the spot the host gave you.</summary>
    public void MoveBack()
    {
        moving = false;
        savedOffset = null;
        if (!Joined || !config.LineUp)
            heels.Clear();
        if (Joined && Stage.Place(player.At(0), out var yaw) is { } at)
        {
            var (offset, turn) = config.LineUp ? LineUp.Shift(player.At(0)->GameObject.Position, player.At(0)->GameObject.Rotation, at, yaw) : default;
            Stand(givenSpot, offset, turn);
        }
    }

    /// <summary>Another spot from the host's for someone who joined. The line-up goes on from the offset that is on you.</summary>
    private void Stand(Placement spot, Vector3 offset, float turn)
    {
        stage!.You!.Place = spot;
        ownSpot = spot;
        lineUp = new LineUp(offset, turn);
        (linedUp, lineUpFailed) = (false, false);
    }

    /// <summary>The spot everyone who joined is placed from.</summary>
    private Vector3? Host(out float yaw) => Stage.Anchor(player.At(stage!.People.First(person => person.Uid == session!.HostUid).Index), session!.Packet.Height, out yaw);

    /// <summary>The height your shoes give you in what you play now, which the others are told.</summary>
    private float ShoeHeight()
    {
        var you = player.At(0);
        return heels.HeightIn(you != null && you->Mode is CharacterModes.EmoteLoop or CharacterModes.InPositionLoop ? (you->ModeParam, you->EmoteController.CPoseState) : null);
    }

    /// <summary>Keeps where you are now with the animation, for your role.</summary>
    public void SavePosition()
    {
        if (!CanSave || entry is not { } playing || Stage.Place(player.At(0), out var yaw) == null)
            return;
        Placement place;
        if (Joined)
            place = stage!.You!.Place.On(playing.Host);
        else
        {
            // As the game has it, so what was set with Simple Heels' own window counts too.
            Vector3 offset = player.At(0)->GameObject.DrawOffset;
            place = new Placement(offset.X, offset.Y - heels.OwnHeight, offset.Z, LineUp.Wrap(yaw - player.At(0)->GameObject.Rotation) * 180 / MathF.PI);
        }
        library.Edit(playing.Id, note => (Joined ? note.Spots : note.Offsets)[playing.Role] = place);
        library.Save();
    }

    public void ForgetPosition()
    {
        if (entry is not { } playing)
            return;
        library.Edit(playing.Id, note => (Joined ? note.Spots : note.Offsets).Remove(playing.Role));
        library.Save();
    }

    private void ForgetEntry()
    {
        entry = null;
        savedOffset = ownSpot = null;
        givenSpot = default;
        moving = false;
    }

    /// <summary>An animation of the library begins, alone or with you as the one who starts it.</summary>
    private void Enter(PairAnimation animation, int role)
    {
        entry = (animation.Id, role, default);
        if (library.Note(animation.Id) is { } note && note.Offsets.TryGetValue(role, out var place))
            savedOffset = place;
    }

    /// <summary>One someone else started begins, which may be in your library too.</summary>
    private void Enter(HostPacket packet, Participant you)
    {
        givenSpot = you.Place;
        if (PlayedAs.Find(library.All, packet, you.Uid) is not { } played)
            return;
        var host = played.HostPlace(packet);
        entry = (played.Animation.Id, played.Mine, host);
        if (library.Note(played.Animation.Id) is { } note && note.Spots.TryGetValue(played.Mine, out var spot))
            you.Place = (ownSpot = spot.From(host)).Value;
    }

    /// <summary>Puts the saved offset on once you are in the emote: Simple Heels takes it off with another one.</summary>
    private void PutSaved(Participant you)
    {
        if (savedOffset is not { } place || you.State != Readiness.Ready || !heels.Ready || !Wanted(you) || !Movable(player.At(0)))
            return;
        savedOffset = null;
        heels.Put(new Vector3(place.Left, place.Up + heels.OwnHeight, place.Forward), place.Turn);
    }
}
