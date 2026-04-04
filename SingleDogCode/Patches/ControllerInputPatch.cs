using HarmonyLib;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using SingleDog.Controllers;
using System.Reflection;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class ControllerInputPatch
{
    // Prevent repeated switching while holding the button.
    private static bool _switchConsumed = false;

    [HarmonyTargetMethod]
    public static MethodBase TargetMethod()
    {
        // _Input receives all input events; this is more reliable than CheckForControllerInput.
        var method = typeof(NControllerManager).GetMethod("_Input", BindingFlags.Public | BindingFlags.Instance);

        if (method == null)
        {
            SingleDog.MainFile.Logger.Error("[ControllerInputPatch] Cannot find NControllerManager._Input method!");
        }
        else
        {
            SingleDog.MainFile.Logger.Info("[ControllerInputPatch] Successfully found NControllerManager._Input method");
        }

        return method!;
    }

    [HarmonyPostfix]
    public static void Postfix(InputEvent inputEvent)
    {
        // Vanilla mapping: joystickPress = L3.
        bool actionPressed = inputEvent.IsActionPressed(Controller.joystickPress);
        bool actionReleased = inputEvent.IsActionReleased(Controller.joystickPress);

        if (actionPressed)
        {
            if (!_switchConsumed)
            {
                _switchConsumed = true;
                SingleDog.MainFile.Logger.Info("[MapSwitch] Controller L3 detected.");
                MapCharacterSwitchController.TriggerSwitchFromController();
            }
        }
        else if (actionReleased)
        {
            _switchConsumed = false;
        }
    }
}
