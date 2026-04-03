using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Util;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class TreasureRoomPatches
{
    [HarmonyPatch(typeof(TreasureRoom), nameof(TreasureRoom.Enter))]
    [HarmonyPrefix]
    public static void BeforeTreasureRoomEnter()
    {
        LocalPlayerContextHelper.TrySyncLocalContextToTrueLocalPlayer("[TreasureRoom] sync true local player");
    }

    [HarmonyPatch(typeof(NTreasureRoomRelicCollection), nameof(NTreasureRoomRelicCollection.InitializeRelics))]
    [HarmonyPrefix]
    public static void BeforeInitializeRelics(NTreasureRoomRelicCollection __instance)
    {
        ResetTreasureRelicCollectionState(__instance);
    }

    [HarmonyPatch(typeof(NTreasureRoomRelicCollection), nameof(NTreasureRoomRelicCollection.AnimOut))]
    [HarmonyPostfix]
    public static void AfterTreasureAnimOut()
    {
        RestoreTreasureCursorAndScreenState();
    }

    [HarmonyPatch(typeof(NTreasureRoomRelicCollection), "AnimateRelicAwards")]
    [HarmonyFinalizer]
    public static Exception? AfterAnimateRelicAwards(Exception? __exception)
    {
        RestoreTreasureCursorAndScreenState();
        return __exception;
    }

    [HarmonyPatch(typeof(NTreasureRoom), "OpenChest")]
    [HarmonyFinalizer]
    public static Exception? AfterOpenChest(Exception? __exception)
    {
        if (__exception != null)
        {
            RestoreTreasureCursorAndScreenState();
            SingleDog.MainFile.Logger.Warn($"[TreasureRoom] OpenChest failed, cursor state restored: {__exception.Message}");
        }

        return __exception;
    }

    private static void ResetTreasureRelicCollectionState(NTreasureRoomRelicCollection relicCollection)
    {
        try
        {
            SetFieldValue(relicCollection, "_isEmptyChest", false);
            SetFieldValue(relicCollection, "_openedTicks", Time.GetTicksMsec());

            if (GetFieldValue<Node>(relicCollection, "_emptyLabel") is Node emptyLabel && GodotObject.IsInstanceValid(emptyLabel))
            {
                emptyLabel.QueueFree();
            }
            SetFieldValue<object?>(relicCollection, "_emptyLabel", null);

            if (GetFieldValue<IList>(relicCollection, "_holdersInUse") is IList holdersInUse)
            {
                holdersInUse.Clear();
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureRoom] failed to reset relic collection state: {ex.Message}");
        }
    }

    private static void RestoreTreasureCursorAndScreenState()
    {
        try
        {
            NRun.Instance?.ScreenStateTracker?.SetIsInSharedRelicPickingScreen(false);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureRoom] failed to reset shared relic screen state: {ex.Message}");
        }

        try
        {
            RunManager.Instance?.InputSynchronizer?.SyncLocalScreen(NetScreenType.Room);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureRoom] failed to sync local peer input screen: {ex.Message}");
        }

        try
        {
            ActiveScreenContext.Instance.Update();
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureRoom] failed to refresh active screen context: {ex.Message}");
        }

        try
        {
            var gameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame", logFailures: false);
            var game = gameType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var cursorManager = game?.GetType().GetProperty("CursorManager", BindingFlags.Public | BindingFlags.Instance)?.GetValue(game);
            cursorManager?.GetType().GetMethod("SetCursorShown", BindingFlags.Public | BindingFlags.Instance)?.Invoke(cursorManager, new object[] { true });
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureRoom] failed to restore cursor visibility: {ex.Message}");
        }

        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    private static T? GetFieldValue<T>(object instance, string fieldName)
    {
        var field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null)
        {
            return default;
        }

        var value = field.GetValue(instance);
        if (value is T typedValue)
        {
            return typedValue;
        }

        return default;
    }

    private static void SetFieldValue<T>(object instance, string fieldName, T value)
    {
        var field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(instance, value);
    }
}
