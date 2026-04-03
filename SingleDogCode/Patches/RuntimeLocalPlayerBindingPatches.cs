using HarmonyLib;
using SingleDog.Controllers;
using SingleDog.Util;
using System;
using System.Reflection;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class RuntimeLocalPlayerBindingPatches
{
    [HarmonyPatch]
    private static class EventSynchronizerChooseLocalOptionPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Multiplayer.Game.EventSynchronizer");
            return t?.GetMethod("ChooseLocalOption", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int) }, null);
        }

        [HarmonyPrefix]
        public static void Prefix(object __instance)
        {
            TryBindInstanceLocalPlayer(__instance, "[RuntimeBind] before EventSynchronizer.ChooseLocalOption");
        }
    }

    [HarmonyPatch]
    private static class EventRoomOptionClickPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom");
            if (t == null)
            {
                return null;
            }

            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name != "OptionButtonClicked")
                {
                    continue;
                }

                var p = m.GetParameters();
                if (p.Length == 2 && p[1].ParameterType == typeof(int))
                {
                    return m;
                }
            }

            return null;
        }

        [HarmonyPrefix]
        public static bool Prefix(object __instance, object option, int index)
        {
            try
            {
                int activeIndex = SquadController.Instance.ActiveCharacterIndex;
                NativePlayerSwitchBridge.SwitchToSquadIndex(activeIndex);
                RebindEventRoomToLocalEvent(__instance);

                if (GetBool(option, "IsLocked"))
                {
                    return false;
                }

                if (GetBool(option, "IsProceed"))
                {
                    var chosen = option.GetType().GetMethod("Chosen", BindingFlags.Public | BindingFlags.Instance);
                    _ = chosen?.Invoke(option, null);
                    return false;
                }

                // Keep original behavior: clear options first if not shared.
                var eventField = __instance.GetType().GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
                var currentEvent = eventField?.GetValue(__instance);
                bool isShared = currentEvent != null && GetBool(currentEvent, "IsShared");
                if (!isShared)
                {
                    var layoutProp = __instance.GetType().GetProperty("Layout", BindingFlags.Public | BindingFlags.Instance);
                    var layout = layoutProp?.GetValue(__instance);
                    layout?.GetType().GetMethod("ClearOptions", BindingFlags.Public | BindingFlags.Instance)?.Invoke(layout, null);
                }

                var runManager = GetRunManagerInstance();
                var eventSync = runManager?.GetType().GetProperty("EventSynchronizer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
                eventSync?.GetType().GetMethod("ChooseLocalOption", BindingFlags.Public | BindingFlags.Instance)?.Invoke(eventSync, new object[] { index });
                return false;
            }
            catch (Exception ex)
            {
                SingleDog.MainFile.Logger.Warn($"[RuntimeBind] OptionButtonClicked fallback failed: {ex.Message}");
                return true;
            }
        }
    }

    private static void TryBindInstanceLocalPlayer(object? instance, string tag)
    {
        try
        {
            if (instance == null)
            {
                return;
            }

            var slot = SquadController.Instance.ActiveCharacter;
            int idx = SquadController.Instance.ActiveCharacterIndex;
            if (slot == null)
            {
                return;
            }

            ulong netId = slot.RuntimeNetId != 0 ? slot.RuntimeNetId : (ulong)(idx + 1);
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(netId);

            var f = instance.GetType().GetField("_localPlayerId", BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null)
            {
                f.SetValue(instance, netId);
                SingleDog.MainFile.Logger.Info($"{tag}: _localPlayerId={netId}, slot={idx}");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"{tag} failed: {ex.Message}");
        }
    }

    private static void RebindEventRoomToLocalEvent(object eventRoom)
    {
        var runManager = GetRunManagerInstance();
        var eventSync = runManager?.GetType().GetProperty("EventSynchronizer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
        if (eventSync == null)
        {
            return;
        }

        var getLocalEvent = eventSync.GetType().GetMethod("GetLocalEvent", BindingFlags.Public | BindingFlags.Instance);
        var localEvent = getLocalEvent?.Invoke(eventSync, null);
        if (localEvent == null)
        {
            return;
        }

        var eventField = eventRoom.GetType().GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
        var current = eventField?.GetValue(eventRoom);
        if (eventField == null || ReferenceEquals(current, localEvent))
        {
            return;
        }

        eventField.SetValue(eventRoom, localEvent);
        eventRoom.GetType().GetMethod("RefreshEventState", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.Invoke(eventRoom, new[] { localEvent });
        SingleDog.MainFile.Logger.Info("[RuntimeBind] NEventRoom rebound to local event before click.");
    }

    private static object? GetRunManagerInstance()
    {
        var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
        return t?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
    }

    private static bool GetBool(object obj, string propertyName)
    {
        var p = obj.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return p?.GetValue(obj) as bool? ?? false;
    }
}

