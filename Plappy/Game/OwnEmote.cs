using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Plappy.Library;

namespace Plappy.Game;

/// <summary>
/// Gets your own character into an emote or a numbered pose the way you would yourself, so everyone around sees it: the emote, or sitting down
/// and changing the pose until it is the right one. It looks at what plays after each step rather than counting them. A chair or a bed has to
/// be yours already: the game sits you on the ground without one. Framework thread only.
/// </summary>
internal sealed unsafe class OwnEmote(EmoteBook book)
{
    private const ushort GroundSit = 52, ChangePose = 90;
    private const byte OnGround = 1, OnChair = 2, InBed = 3, NoPose = byte.MaxValue;
    // A step's animation starts within this; the game itself refuses emotes that come faster.
    private const long StepTime = 900;
    private const int MaxSteps = 12;

    private long next;
    private int steps;

    public void Reset() => (next, steps) = (0, 0);

    /// <summary>
    /// The next step towards <paramref name="key"/> when one is due, <paramref name="playing"/> being the timeline your body plays. False once
    /// there is no way there: an emote you don't have, a chair you don't sit on, or a pose that never came up.
    /// </summary>
    public bool Step(Character* you, string key, ushort playing, long now)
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
            // The mode changes at once; the pose type is unset on the way into a posture and in its first pose.
            var current = (you->Mode, you->ModeParam) switch
            {
                (CharacterModes.Normal, _) => Posture.Stand,
                (CharacterModes.InPositionLoop, OnGround) => Posture.Ground,
                (CharacterModes.InPositionLoop, OnChair) => Posture.Chair,
                (CharacterModes.InPositionLoop, InBed) => Posture.Doze,
                _ => Posture.Emote,
            };
            if (current != posture)
                emote = posture == Posture.Ground ? GroundSit : (ushort)0;
            else if (book.Leads(playing) || ((byte)you->EmoteController.CurrentPoseType == NoPose ? 0 : you->EmoteController.CPoseState) == number)
                return true;
            else
                emote = ChangePose;
        }
        if (emote == 0 || !agent->CanUseEmote(emote))
            return false;
        agent->ExecuteEmote(emote, null, false, false);
        return true;
    }
}
