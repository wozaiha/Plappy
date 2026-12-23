using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Plappy.Game;

/// <summary>
/// Whether the player tries to walk or jump, by the game's own key bindings. A held animation locks the character in place, so its position
/// alone would never tell. Framework thread only.
/// </summary>
internal sealed unsafe class MoveKeys(IGamepadState gamepad)
{
    private const float Stick = .5f;

    public bool Pressed
    {
        get
        {
            var input = UIInputData.Instance();
            var module = RaptureAtkModule.Instance();
            if (input == null || module == null || module->AtkModule.IsTextInputActive() || ImGui.GetIO().WantTextInput)
                return false;
            for (var id = InputId.MOVE_FORE; id <= InputId.MOVE_AND_STEER; id++)
                if (input->IsInputIdDown(id))
                    return true;
            return input->IsInputIdDown(InputId.JUMP) || gamepad.LeftStick.Length() > Stick;
        }
    }
}
