using HarmonyLib;
using SingleDog.Controllers;
using SingleDog.Util;
using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

namespace SingleDog.Patches;

/// <summary>
/// 关键时点同步 LocalContext.NetId，确保本地玩家上下文跟随当前活动角色。
/// </summary>
[HarmonyPatch]
public static class LocalContextSyncPatches
{
    [HarmonyTargetMethod]
    public static MethodBase? MapSelectionSyncCtor()
    {
        try
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Multiplayer.Game.MapSelectionSynchronizer");
            return t?.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .FirstOrDefault(c => c.GetParameters().Length == 3);
        }
        catch
        {
            return null;
        }
    }

    [HarmonyPostfix]
    public static void MapSelectionSyncCtorPostfix()
    {
        TrySyncLocalContextToActiveSlot("[LocalContextSync] after MapSelectionSynchronizer ctor");
    }

    [HarmonyPatch]
    private static class MapScreenOpenPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen");
            return t?.GetMethod("Open", BindingFlags.Public | BindingFlags.Instance);
        }

        [HarmonyPrefix]
        public static void Prefix()
        {
            TrySyncLocalContextToActiveSlot("[LocalContextSync] before NMapScreen.Open");
        }
    }

    [HarmonyPatch]
    private static class StartRunPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame");
            if (t == null)
            {
                return null;
            }

            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!string.Equals(m.Name, "StartNewMultiplayerRun", StringComparison.Ordinal))
                {
                    continue;
                }

                var p = m.GetParameters();
                if (p.Length >= 6
                    && p[0].ParameterType.FullName == "MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby"
                    && p[1].ParameterType == typeof(bool))
                {
                    return m;
                }
            }

            return null;
        }

        [HarmonyPrefix]
        public static void Prefix()
        {
            TrySyncLocalContextToActiveSlot("[LocalContextSync] before StartNewMultiplayerRun");
        }
    }

    [HarmonyPatch]
    private static class EventSynchronizerCtorPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Multiplayer.Game.EventSynchronizer");
            return t?.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .FirstOrDefault();
        }

        [HarmonyPostfix]
        public static void Postfix()
        {
            TrySyncLocalContextToActiveSlot("[LocalContextSync] after EventSynchronizer ctor");
        }
    }

    [HarmonyPatch]
    private static class CardModelEnqueueManualPlayPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.CardModel");
            return t?.GetMethod("EnqueueManualPlay", BindingFlags.NonPublic | BindingFlags.Instance);
        }

        [HarmonyPrefix]
        public static void Prefix(object __instance)
        {
            TrySyncLocalContextToActiveSlot("[LocalContextSync] before CardModel.EnqueueManualPlay");

            try
            {
                var owner =
                    __instance.GetType().GetProperty("Owner", BindingFlags.Public | BindingFlags.Instance)?.GetValue(__instance)
                    ?? __instance.GetType().GetField("_owner", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(__instance);
                ulong? ownerId = GetPlayerNetId(owner);
                SingleDog.MainFile.Logger.Info($"[SDDBG] EnqueueManualPlay ownerNetId={ownerId}, activeSlot={SquadController.Instance.ActiveCharacterIndex}");
            }
            catch (Exception ex)
            {
                SingleDog.MainFile.Logger.Warn($"[SDDBG] EnqueueManualPlay inspect failed: {ex.Message}");
            }
        }
    }

    [HarmonyPatch]
    private static class CardPlayQueueOnActionEnqueuedPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase? TargetMethod()
        {
            var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Combat.NCardPlayQueue");
            return t?.GetMethod("OnActionEnqueued", BindingFlags.NonPublic | BindingFlags.Instance);
        }

        [HarmonyPrefix]
        public static bool Prefix(object __instance, object action)
        {
            TrySyncLocalContextToActiveSlot("[LocalContextSync] before NCardPlayQueue.OnActionEnqueued");

            try
            {
                var playerProp = action.GetType().GetProperty("Player", BindingFlags.Public | BindingFlags.Instance);
                var player = playerProp?.GetValue(action);
                ulong? playerId = GetPlayerNetId(player);

                var localContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Context.LocalContext", logFailures: false);
                var netIdProp = localContextType?.GetProperty("NetId", BindingFlags.Public | BindingFlags.Static);
                object? currentNetId = netIdProp?.GetValue(null);

                SingleDog.MainFile.Logger.Info($"[SDDBG] OnActionEnqueued playerNetId={playerId}, LocalContext.NetId={currentNetId}, activeSlot={SquadController.Instance.ActiveCharacterIndex}");

                if (ShouldHandleActionAsLocalControlledPlayer(action, playerId))
                {
                    bool handled = TryHandleActionAsLocalControlledPlayer(__instance, action);
                    SingleDog.MainFile.Logger.Info($"[SDDBG] OnActionEnqueued forced local handling for playerNetId={playerId}, handled={handled}");
                    return !handled;
                }
            }
            catch (Exception ex)
            {
                SingleDog.MainFile.Logger.Warn($"[SDDBG] OnActionEnqueued inspect failed: {ex.Message}");
            }

            return true;
        }
    }

    private static void TrySyncLocalContextToActiveSlot(string tag)
    {
        try
        {
            NativePlayerSwitchBridge.EnsureSlotsBoundToRuntimePlayers();
            int idx = SquadController.Instance.ActiveCharacterIndex;
            var slot = SquadController.Instance.ActiveCharacter;
            if (slot == null)
            {
                return;
            }

            ulong netId = slot.RuntimeNetId != 0
                ? slot.RuntimeNetId
                : GetPlayerNetId(slot.PlayerInstance) ?? (ulong)(idx + 1);
            if (NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(netId))
            {
                SingleDog.MainFile.Logger.Info($"{tag}: LocalContext.NetId={netId}, slot={idx}");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"{tag} failed: {ex.Message}");
        }
    }

    private static ulong? GetPlayerNetId(object? playerObj)
    {
        if (playerObj == null)
        {
            return null;
        }

        var t = playerObj.GetType();
        var p = t.GetProperty("NetId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? t.GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (p != null)
        {
            var v = p.GetValue(playerObj);
            if (v is ulong u) return u;
        }

        var f = t.GetField("netId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? t.GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null)
        {
            var v = f.GetValue(playerObj);
            if (v is ulong u) return u;
        }

        return null;
    }

    private static bool ShouldHandleActionAsLocalControlledPlayer(object action, ulong? actionPlayerId)
    {
        if (actionPlayerId == null)
        {
            return false;
        }

        try
        {
            var activeSlot = SquadController.Instance.ActiveCharacter;
            ulong? activeNetId = activeSlot?.RuntimeNetId != 0
                ? activeSlot?.RuntimeNetId
                : GetPlayerNetId(activeSlot?.PlayerInstance);

            if (activeNetId == null || activeNetId != actionPlayerId)
            {
                return false;
            }

            var localContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Context.LocalContext", logFailures: false);
            var isMe = localContextType?.GetMethod("IsMe", BindingFlags.Public | BindingFlags.Static, null, new[] { action.GetType().GetProperty("Player", BindingFlags.Public | BindingFlags.Instance)?.PropertyType! }, null);
            var player = action.GetType().GetProperty("Player", BindingFlags.Public | BindingFlags.Instance)?.GetValue(action);
            if (isMe != null && player != null && isMe.Invoke(null, new[] { player }) is bool alreadyLocal && alreadyLocal)
            {
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[SDDBG] ShouldHandleActionAsLocalControlledPlayer failed: {ex.Message}");
            return false;
        }
    }

    private static bool TryHandleActionAsLocalControlledPlayer(object cardPlayQueue, object action)
    {
        try
        {
            var playCardActionType = action.GetType();
            var player = playCardActionType.GetProperty("Player", BindingFlags.Public | BindingFlags.Instance)?.GetValue(action);
            if (player == null)
            {
                return false;
            }

            object? cardModel = ResolveCardModelForPlayCardAction(action);
            if (cardModel == null)
            {
                SingleDog.MainFile.Logger.Warn("[SDDBG] TryHandleActionAsLocalControlledPlayer: card model unresolved.");
                return false;
            }

            var handType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand", logFailures: false);
            object? handInstance = handType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (handInstance == null)
            {
                SingleDog.MainFile.Logger.Warn("[SDDBG] TryHandleActionAsLocalControlledPlayer: NPlayerHand.Instance is null.");
                return false;
            }

            var getCardHolder = handType?.GetMethod("GetCardHolder", BindingFlags.Public | BindingFlags.Instance);
            object? holder = getCardHolder?.Invoke(handInstance, new[] { cardModel });

            var onLocalCardPlayed = cardPlayQueue.GetType().GetMethod("OnLocalCardPlayed", BindingFlags.Public | BindingFlags.Instance);
            if (onLocalCardPlayed == null)
            {
                SingleDog.MainFile.Logger.Warn("[SDDBG] TryHandleActionAsLocalControlledPlayer: OnLocalCardPlayed not found.");
                return false;
            }

            onLocalCardPlayed.Invoke(cardPlayQueue, new[] { action, holder, cardModel });
            return true;
        }
        catch (TargetInvocationException tie)
        {
            SingleDog.MainFile.Logger.Warn($"[SDDBG] TryHandleActionAsLocalControlledPlayer invoke failed: {tie.InnerException?.Message ?? tie.Message}");
            return false;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[SDDBG] TryHandleActionAsLocalControlledPlayer failed: {ex.Message}");
            return false;
        }
    }

    private static object? ResolveCardModelForPlayCardAction(object action)
    {
        try
        {
            object? netCombatCard = action.GetType().GetProperty("NetCombatCard", BindingFlags.Public | BindingFlags.Instance)?.GetValue(action);
            if (netCombatCard != null)
            {
                var toCardModelOrNull = netCombatCard.GetType().GetMethod("ToCardModelOrNull", BindingFlags.Public | BindingFlags.Instance);
                object? resolved = toCardModelOrNull?.Invoke(netCombatCard, null);
                if (resolved != null)
                {
                    return resolved;
                }
            }

            object? cardModelId = action.GetType().GetProperty("CardModelId", BindingFlags.Public | BindingFlags.Instance)?.GetValue(action);
            if (cardModelId == null)
            {
                return null;
            }

            var modelDbType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.ModelDb", logFailures: false);
            var getById = modelDbType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "GetById" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            var cardModelType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.CardModel", logFailures: false);
            if (getById == null || cardModelType == null)
            {
                return null;
            }

            return getById.MakeGenericMethod(cardModelType).Invoke(null, new[] { cardModelId });
        }
        catch
        {
            return null;
        }
    }
}

[HarmonyPatch]
public static class LocalContextGetMeOverridePatch
{
    [HarmonyTargetMethods]
    public static IEnumerable<MethodBase> TargetMethods()
    {
        var t = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Context.LocalContext");
        if (t == null)
        {
            yield break;
        }

        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (!string.Equals(m.Name, "GetMe", StringComparison.Ordinal))
            {
                continue;
            }

            var p = m.GetParameters();
            if (p.Length != 1)
            {
                continue;
            }

            if (m.ReturnType == typeof(void))
            {
                continue;
            }

            yield return m;
        }
    }

    [HarmonyPrefix]
    public static bool Prefix(object __0, ref object? __result)
    {
        return true;
    }

    private static List<object>? GetPlayersFromState(object state)
    {
        if (state == null)
        {
            return null;
        }

        object? playersObj = state.GetType()
            .GetProperty("Players", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(state);

        if (playersObj is not IEnumerable enumerable || playersObj is string)
        {
            return null;
        }

        var result = new List<object>();
        foreach (var item in enumerable)
        {
            if (item != null)
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static ulong? GetPlayerNetId(object? playerObj)
    {
        if (playerObj == null)
        {
            return null;
        }

        var t = playerObj.GetType();
        var p = t.GetProperty("NetId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? t.GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (p != null)
        {
            var v = p.GetValue(playerObj);
            if (v is ulong u) return u;
        }

        var f = t.GetField("netId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? t.GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null)
        {
            var v = f.GetValue(playerObj);
            if (v is ulong u) return u;
        }

        return null;
    }
}
