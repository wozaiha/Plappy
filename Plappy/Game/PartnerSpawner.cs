using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace Plappy.Game;

/// <summary>
/// Partners made up in GPose: copies of a character that only this client has, deleted again when the animation ends. Lifted from Instant
/// Pose's spawner (after Brio's <c>ActorSpawnService</c>, GPL-3.0), with Brio's guard over the game's height update, which would otherwise crash
/// on such a copy when GPose began in water. Framework thread only, but for the guard.
/// </summary>
internal sealed unsafe class PartnerSpawner : IDisposable
{
    // Brio's signature (GPoseService).
    private const string HeightUpdate = "48 89 74 24 10 57 48 83 EC 60 48 8B F9 0F 29 74 24 50 48 8B 49 08";
    private const uint NoSlot = 0xFFFFFFFF;

    private delegate void HeightUpdateDelegate(nint effects, float target);

    private sealed record Spawn(ushort Slot, int Index, nint Address);

    private readonly IClientState client;
    private readonly IPluginLog log;
    private readonly Hook<HeightUpdateDelegate>? guard;
    private readonly List<Spawn> spawns = [];
    private volatile bool live;

    public PartnerSpawner(IClientState client, IGameInteropProvider interop, IPluginLog log)
    {
        this.client = client;
        this.log = log;
        try
        {
            guard = interop.HookFromSignature<HeightUpdateDelegate>(HeightUpdate, Guarded);
            guard.Enable();
        }
        catch (Exception e)
        {
            log.Warning(e, "This game version doesn't have the function a spawned partner needs guarded, so none are spawned.");
        }
    }

    public string? Problem => guard == null ? "Plappy can't spawn partners in this game version yet." : client.IsGPosing ? null : "Enter GPose first.";

    /// <summary>A copy of the character at <paramref name="source"/>, not drawn yet; its object index, or -1.</summary>
    public int Make(Character* source, string name)
    {
        if (Problem != null || source == null)
            return -1;
        var manager = ClientObjectManager.Instance();
        var slot = manager->CreateBattleCharacter(param: 0);
        if (slot == NoSlot || manager->GetObjectByIndex((ushort)slot) is var made && made == null)
            return -1;
        var spawn = new Spawn((ushort)slot, made->ObjectIndex, (nint)made);
        spawns.Add(spawn);
        live = true;
        try
        {
            var character = (Character*)made;
            // The copy onto itself makes Penumbra take the actor for one of its own.
            character->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.WeaponHiding);
            character->CharacterSetup.CopyFromCharacter(character, CharacterSetupContainer.CopyFlags.None);
            character->GameObject.SetName(name);
            // The copy has no home world, and Glamourer knows nobody without one.
            if (Control.GetLocalPlayer() is var you && you != null)
                character->HomeWorld = you->HomeWorld;
            Move(character, source->GameObject.Position, source->GameObject.Rotation);
            EventFramework.Instance()->EventSceneModule.EventGPoseController.AddCharacterToGPose(character);
            return spawn.Index;
        }
        catch (Exception e)
        {
            log.Warning(e, "A partner couldn't be spawned.");
            Remove(spawn);
            return -1;
        }
    }

    /// <summary>Draws a spawn once the game has it ready; whether it is drawn.</summary>
    public bool Draw(int index)
    {
        var character = At(index);
        if (character == null)
            return false;
        if (character->GameObject.DrawObject != null)
            return true;
        if (character->GameObject.IsReadyToDraw())
            character->GameObject.EnableDraw();
        return false;
    }

    /// <summary>
    /// Puts a GPose actor on a spot. Its default spot too, where the game puts it back to, and no draw offset, which Simple Heels may have
    /// copied onto it.
    /// </summary>
    public static void Move(Character* character, Vector3 at, float yaw)
    {
        character->GameObject.DrawOffset = default;
        character->GameObject.Position = at;
        character->GameObject.DefaultPosition = at;
        character->GameObject.Rotation = yaw;
        character->GameObject.DefaultRotation = yaw;
        if (character->GameObject.DrawObject == null)
            return;
        character->GameObject.DrawObject->Object.Position = at;
        character->GameObject.DrawObject->Object.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    }

    public Character* At(int index) => spawns.Find(spawn => spawn.Index == index) is { } spawn ? Held(spawn) : null;

    public void Clear()
    {
        foreach (var spawn in spawns.ToArray())
            Remove(spawn);
        live = false;
    }

    private void Remove(Spawn spawn)
    {
        spawns.Remove(spawn);
        try
        {
            var character = Held(spawn);
            if (character == null)
                return;
            if (EventFramework.Instance() is var events && events != null)
                events->EventSceneModule.EventGPoseController.RemoveCharacterFromGPose(character);
            ClientObjectManager.Instance()->DeleteObjectByIndex(spawn.Slot, 0);
        }
        catch (Exception e)
        {
            log.Warning(e, "A spawned partner couldn't be deleted.");
        }
    }

    // Only while its slot still holds the same actor.
    private static Character* Held(Spawn spawn)
    {
        var character = (Character*)ClientObjectManager.Instance()->GetObjectByIndex(spawn.Slot);
        return (nint)character == spawn.Address ? character : null;
    }

    private void Guarded(nint effects, float target)
    {
        if (!client.IsGPosing && !live)
            guard!.OriginalDisposeSafe(effects, target);
    }

    public void Dispose()
    {
        Clear();
        guard?.Dispose();
    }
}
