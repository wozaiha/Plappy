using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Plappy.Library;

namespace Plappy.Game;

/// <summary>
/// Gets your own character into an emote or a numbered pose the way you would yourself, so everyone around sees it: the emote, or sitting down
/// and changing the pose to the right one. A chair or a bed has to be yours already: the game sits you on the ground without one. Framework
/// thread only.
/// </summary>
internal sealed unsafe class OwnEmote(EmoteBook book)
{
    private const ushort GroundSit = 52, ChangePose = 90;
    private const byte OnGround = 1, OnChair = 2, InBed = 3;
    // A step's animation starts within this; the game itself refuses emotes that come faster.
    private const long StepTime = 900;
    private const int MaxSteps = 12;

    private long next;
    private int steps;

    public void Reset() => (next, steps) = (0, 0);

    /// <summary>
    /// The next step towards <paramref name="key"/> when one is due. False once there is no way there: an emote you don't have, a chair you
    /// don't sit on, or a pose that never came up.
    /// </summary>
    public bool Step(Character* you, string key, long now)
    {
        if (now < next)
            return true;
        var agent = AgentEmote.Instance();
        if (agent == null || steps++ >= MaxSteps)
            return false;
        next = now + StepTime;
        var (posture, number) = AnimPaths.PoseOf(key);
        ushort emote;
        if (posture == Posture.Emote)
        {
            // Once: an emote asked for twice would start over.
            if (steps > 1)
                return steps <= 3;
            emote = book.EmoteOf(key);
        }
        else
        {
            // The mode changes at once, and the pose can be changed while the character still sits down.
            if (Current(you) == posture)
                return Change(agent, you, key, number);
            emote = posture == Posture.Ground ? GroundSit : (ushort)0;
        }
        if (emote == 0 || !agent->CanUseEmote(emote))
            return false;
        agent->ExecuteEmote(emote, null, false, false);
        return true;
    }

    /// <summary>The posture someone is in; an emote for anything that is none.</summary>
    public static Posture Current(Character* character) => (character->Mode, character->ModeParam) switch
    {
        (CharacterModes.Normal, _) => Posture.Stand,
        (CharacterModes.InPositionLoop, OnGround) => Posture.Ground,
        (CharacterModes.InPositionLoop, OnChair) => Posture.Chair,
        (CharacterModes.InPositionLoop, InBed) => Posture.Doze,
        _ => Posture.Emote,
    };

    /// <summary>
    /// Changes the pose to that of <paramref name="key"/>. The game's Change Pose takes the one after the pose it remembers for the posture, so
    /// with the one before remembered, a single change gets there.
    /// </summary>
    private bool Change(AgentEmote* agent, Character* you, string key, int number)
    {
        var kind = you->EmoteController.GetPoseKind();
        if (kind < 0)
            return true;
        // The game's own order: in bed the second pose comes first.
        var info = PoseTypeInfoList.Instance()->PoseTypeInfo[kind];
        var pose = number == 0 ? 0 : info.EmotesSpan.IndexOf(book.PoseEmote(key)) + 1;
        // Another set of poses, such as those with the weapon drawn.
        if (number != 0 && pose == 0 || !agent->CanUseEmote(ChangePose))
            return false;
        ref var remembered = ref PlayerState.Instance()->SelectedPoses[kind];
        if (you->EmoteController.CPoseState == pose)
        {
            // A second into a posture's first pose the game goes on to the one it remembers.
            remembered = (byte)pose;
            return true;
        }
        var before = remembered;
        remembered = (byte)(pose == 0 ? info.PoseCount : pose - 1);
        agent->ExecuteEmote(ChangePose, null, false, false);
        if (remembered != pose)
            remembered = before;
        return true;
    }
}
