using SingleDog.Util;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SingleDog.Controllers;

/// <summary>
/// 鍘熺敓鐜╁鍒囨崲妗ワ細
/// 1) 缁戝畾杩愯鏃?Player 鍒楄〃
/// 2) 鍦ㄧ洰鏍囧璞″浘涓婅嚜鍔ㄥ彂鐜板苟璋冪敤鍙兘鐨勨€滃垏褰撳墠鐜╁鈥濇柟娉?灞炴€?/// </summary>
public static class NativePlayerSwitchBridge
{
    private static readonly string[] DirectMethodNames =
    {
        "SetCurrentPlayer",
        "SetActivePlayer",
        "SetControlledPlayer",
        "SetCurrentPlayerIndex",
        "SetActivePlayerIndex",
        "SetControlledPlayerIndex",
        "SwitchToPlayer",
        "SwitchPlayer",
        "SetPlayer"
    };

    private static readonly string[] CandidateVerbTokens = { "set", "switch", "control", "active", "current" };
    private static readonly string[] CandidateTargetTokens = { "player", "controller", "state", "run" };

    private static readonly HashSet<string> _loggedTargetTypes = new();
    private static bool _loggedCandidates;
    private static long _lastHudRefreshAtTicks;

    public static bool SwitchToSquadIndex(int squadIndex)
    {
        var squad = SquadController.Instance.SquadMembers;
        if (squadIndex < 0 || squadIndex >= squad.Count)
        {
            return false;
        }

        EnsureSlotsBoundToRuntimePlayers();
        object? playerObj = squad[squadIndex].PlayerInstance;
        ulong playerId = squad[squadIndex].RuntimeNetId != 0
            ? squad[squadIndex].RuntimeNetId
            : GetPlayerId(playerObj) ?? (ulong)(squadIndex + 1);

        var targets = ResolveSwitchTargets();
        if (targets.Count == 0)
        {
            SingleDog.MainFile.Logger.Warn("[NativeSwitch] no switch target object resolved.");
            return TrySetLocalContextNetId(playerId);
        }

        LogTargetsOnce(targets);
        LogCandidateMethodsOnce(targets);

        bool changed = false;
        foreach (var target in targets)
        {
            changed |= TryKnownMethods(target, squadIndex, playerId, playerObj);
            changed |= TryKnownProperties(target, squadIndex, playerId, playerObj);
            changed |= TryAutoDiscoverMethods(target, squadIndex, playerId, playerObj);
        }

        bool localContextChanged = TrySetLocalContextNetId(playerId);
        bool syncedLocalPlayerFields = TrySetRunManagerLocalPlayerIds(playerId);

        bool switched = changed || localContextChanged || syncedLocalPlayerFields;
        if (switched)
        {
            TryRefreshHudForActiveLocalPlayer(playerId, squadIndex);
            TryRefreshCombatUiForActiveLocalPlayer(playerId, squadIndex);
            SingleDog.MainFile.Logger.Info($"[NativeSwitch] switched active player to squad index {squadIndex} (netId={playerId}).");
        }
        else
        {
            SingleDog.MainFile.Logger.Warn("[NativeSwitch] found targets but no writable API/field matched.");
        }

        return switched;
    }

    public static bool TrySetLocalContextNetIdPublic(ulong playerId) => TrySetLocalContextNetId(playerId);

    private static bool TrySetLocalContextNetId(ulong playerId)
    {
        try
        {
            var localContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Context.LocalContext", logFailures: false);
            var netIdProp = localContextType?.GetProperty("NetId", BindingFlags.Public | BindingFlags.Static);
            if (netIdProp == null || !netIdProp.CanWrite)
            {
                return false;
            }

            // LocalContext.NetId 鏄?ulong?锛岀洿鎺ヤ紶 ulong 鐢辫绠辫浆鎹负 Nullable<ulong>
            netIdProp.SetValue(null, playerId);
            SingleDog.MainFile.Logger.Info($"[NativeSwitch] LocalContext.NetId -> {playerId}");
            return true;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[NativeSwitch] failed to set LocalContext.NetId: {ex.Message}");
            return false;
        }
    }

    private static void LogTargetsOnce(List<object> targets)
    {
        foreach (var t in targets)
        {
            var key = t.GetType().FullName ?? t.GetType().Name;
            if (_loggedTargetTypes.Add(key))
            {
                SingleDog.MainFile.Logger.Info($"[NativeSwitch] target: {key}");
            }
        }
    }

    private static void LogCandidateMethodsOnce(List<object> targets)
    {
        if (_loggedCandidates)
        {
            return;
        }

        _loggedCandidates = true;

        foreach (var t in targets)
        {
            var methods = t.GetType()
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(m =>
                {
                    string n = m.Name.ToLowerInvariant();
                    bool hasVerb = CandidateVerbTokens.Any(v => n.Contains(v));
                    bool hasTarget = CandidateTargetTokens.Any(v => n.Contains(v));
                    return hasVerb && hasTarget && m.GetParameters().Length == 1;
                })
                .Take(20)
                .ToList();

            foreach (var m in methods)
            {
                var p = m.GetParameters()[0].ParameterType.Name;
                SingleDog.MainFile.Logger.Info($"[NativeSwitch] candidate method: {t.GetType().Name}.{m.Name}({p})");
            }
        }
    }

    private static bool TryKnownMethods(object target, int squadIndex, ulong playerId, object? playerObj)
    {
        bool changed = false;

        foreach (var methodName in DirectMethodNames)
        {
            var methods = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(m => string.Equals(m.Name, methodName, StringComparison.Ordinal))
                .ToArray();

            foreach (var m in methods)
            {
                changed |= TryInvokeWithBestArg(target, m, squadIndex, playerId, playerObj);
            }
        }

        return changed;
    }

    private static bool TryAutoDiscoverMethods(object target, int squadIndex, ulong playerId, object? playerObj)
    {
        bool changed = false;

        var candidates = target.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(m =>
            {
                if (m.GetParameters().Length != 1)
                {
                    return false;
                }

                string n = m.Name.ToLowerInvariant();
                bool hasVerb = CandidateVerbTokens.Any(v => n.Contains(v));
                bool hasTarget = CandidateTargetTokens.Any(v => n.Contains(v));
                return hasVerb && hasTarget;
            });

        foreach (var m in candidates)
        {
            changed |= TryInvokeWithBestArg(target, m, squadIndex, playerId, playerObj);
        }

        return changed;
    }

    private static bool TryInvokeWithBestArg(object target, MethodInfo method, int squadIndex, ulong playerId, object? playerObj)
    {
        var pType = method.GetParameters()[0].ParameterType;

        try
        {
            if (pType == typeof(int))
            {
                method.Invoke(target, new object[] { squadIndex });
                return true;
            }

            if (pType == typeof(ulong))
            {
                method.Invoke(target, new object[] { playerId });
                return true;
            }

            if (pType == typeof(uint))
            {
                method.Invoke(target, new object[] { (uint)playerId });
                return true;
            }

            if (pType == typeof(long))
            {
                method.Invoke(target, new object[] { (long)playerId });
                return true;
            }

            if (playerObj != null && pType.IsInstanceOfType(playerObj))
            {
                method.Invoke(target, new[] { playerObj });
                return true;
            }
        }
        catch
        {
            // ignore and continue trying
        }

        return false;
    }

    private static bool TryKnownProperties(object target, int squadIndex, ulong playerId, object? playerObj)
    {
        bool changed = false;

        changed |= TrySetIntProps(target, new[] { "CurrentPlayerIndex", "ActivePlayerIndex", "ControlledPlayerIndex" }, squadIndex);
        changed |= TrySetULongLikeProps(target, new[]
        {
            "CurrentPlayerId", "ActivePlayerId", "ControlledPlayerId",
            "LocalPlayerId", "LocalNetId", "MyPlayerId", "PlayerId", "NetId"
        }, playerId);

        if (playerObj != null)
        {
            changed |= TrySetObjectProps(target, new[] { "CurrentPlayer", "ActivePlayer", "ControlledPlayer", "Player" }, playerObj);
        }

        changed |= TrySetULongLikeFields(target, new[]
        {
            "localPlayerId", "_localPlayerId", "LocalPlayerId",
            "localNetId", "_localNetId", "LocalNetId",
            "myPlayerId", "_myPlayerId", "MyPlayerId",
            "playerId", "_playerId", "PlayerId",
            "netId", "_netId", "NetId",
            "_localPlayer", "localPlayer", "LocalPlayer"
        }, playerId);

        return changed;
    }

    private static bool TrySetIntProps(object target, IEnumerable<string> names, int value)
    {
        bool changed = false;
        foreach (var name in names)
        {
            var p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p == null || !p.CanWrite || p.PropertyType != typeof(int))
            {
                continue;
            }

            try
            {
                p.SetValue(target, value);
                changed = true;
            }
            catch { }
        }
        return changed;
    }

    private static bool TrySetULongLikeProps(object target, IEnumerable<string> names, ulong value)
    {
        bool changed = false;
        foreach (var name in names)
        {
            var p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p == null || !p.CanWrite)
            {
                continue;
            }

            try
            {
                if (TryConvertForMemberType(p.PropertyType, value, out var converted))
                {
                    p.SetValue(target, converted);
                    changed = true;
                }
            }
            catch { }
        }
        return changed;
    }

    private static bool TrySetULongLikeFields(object target, IEnumerable<string> names, ulong value)
    {
        bool changed = false;
        foreach (var name in names)
        {
            var f = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null)
            {
                continue;
            }

            try
            {
                if (TryConvertForMemberType(f.FieldType, value, out var converted))
                {
                    f.SetValue(target, converted);
                    changed = true;
                }
            }
            catch { }
        }

        return changed;
    }

    private static bool TryConvertForMemberType(Type targetType, ulong value, out object? converted)
    {
        if (targetType == typeof(ulong))
        {
            converted = value;
            return true;
        }

        if (targetType == typeof(ulong?))
        {
            converted = (ulong?)value;
            return true;
        }

        if (targetType == typeof(long))
        {
            converted = (long)value;
            return true;
        }

        if (targetType == typeof(long?))
        {
            converted = (long?)value;
            return true;
        }

        if (targetType == typeof(uint))
        {
            converted = (uint)value;
            return true;
        }

        if (targetType == typeof(uint?))
        {
            converted = (uint?)value;
            return true;
        }

        if (targetType == typeof(int))
        {
            converted = unchecked((int)value);
            return true;
        }

        if (targetType == typeof(int?))
        {
            converted = unchecked((int?)value);
            return true;
        }

        converted = null;
        return false;
    }

    private static bool TrySetObjectProps(object target, IEnumerable<string> names, object value)
    {
        bool changed = false;
        foreach (var name in names)
        {
            var p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p == null || !p.CanWrite || !p.PropertyType.IsInstanceOfType(value))
            {
                continue;
            }

            try
            {
                p.SetValue(target, value);
                changed = true;
            }
            catch { }
        }
        return changed;
    }

    public static void EnsureSlotsBoundToRuntimePlayers()
    {
        var players = ResolveRuntimePlayers();
        if (players.Count == 0)
        {
            return;
        }

        var squad = SquadController.Instance.SquadMembers;
        // Prefer matching by runtime net id (stable after starter-based lobby reorder).
        var byNetId = new Dictionary<ulong, object>();
        foreach (var p in players)
        {
            var id = GetPlayerId(p);
            if (id.HasValue && !byNetId.ContainsKey(id.Value))
            {
                byNetId[id.Value] = p;
            }
        }

        bool allBound = true;
        foreach (var slot in squad)
        {
            if (slot.PlayerInstance != null)
            {
                continue;
            }

            if (slot.RuntimeNetId != 0 && byNetId.TryGetValue(slot.RuntimeNetId, out var matched))
            {
                slot.PlayerInstance = matched;
            }
            else
            {
                allBound = false;
            }
        }

        if (!allBound)
        {
            int bindCount = Math.Min(players.Count, squad.Count);
            for (int i = 0; i < bindCount; i++)
            {
                if (squad[i].PlayerInstance == null)
                {
                    squad[i].PlayerInstance = players[i];
                    if (squad[i].RuntimeNetId == 0)
                    {
                        squad[i].RuntimeNetId = GetPlayerId(players[i]) ?? (ulong)(i + 1);
                    }
                }
            }
        }
    }

    private static List<object> ResolveSwitchTargets()
    {
        var result = new List<object>();

        var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
        var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        var currentRun = runManagerType?.GetProperty("CurrentRun", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
        if (currentRun != null) result.Add(currentRun);
        if (runManager != null) result.Add(runManager);

        var nGameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame", logFailures: false);
        var nGame = nGameType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        if (nGame != null) result.Add(nGame);

        // Add one more layer: include first-level property objects as switch targets.
        foreach (var obj in result.ToList())
        {
            foreach (var p in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                object? value;
                try { value = p.GetValue(obj); } catch { continue; }
                if (value == null) continue;
                var t = value.GetType();
                if (t.IsPrimitive || value is string) continue;
                result.Add(value);
            }
        }

        return result.Distinct().ToList();
    }

    private static bool TrySetRunManagerLocalPlayerIds(ulong playerId)
    {
        bool changed = false;
        try
        {
            var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
            var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (runManager == null)
            {
                return false;
            }

            string[] synchronizerProps =
            {
                "EventSynchronizer",
                "RewardSynchronizer",
                "RestSiteSynchronizer",
                "FlavorSynchronizer"
            };

            foreach (var propName in synchronizerProps)
            {
                var prop = runManager.GetType().GetProperty(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var syncObj = prop?.GetValue(runManager);
                if (syncObj == null)
                {
                    continue;
                }

                changed |= TrySetULongLikeFields(syncObj, new[] { "_localPlayerId", "localPlayerId", "LocalPlayerId" }, playerId);
                changed |= TrySetULongLikeProps(syncObj, new[] { "LocalPlayerId" }, playerId);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[NativeSwitch] sync run manager local ids failed: {ex.Message}");
        }

        return changed;
    }

    private static void TryRefreshHudForActiveLocalPlayer(ulong playerId, int squadIndex)
    {
        try
        {
            long nowTicks = DateTime.UtcNow.Ticks;
            if (nowTicks - _lastHudRefreshAtTicks < TimeSpan.FromMilliseconds(120).Ticks)
            {
                return;
            }

            _lastHudRefreshAtTicks = nowTicks;

            var runState = ResolveRunState();
            if (runState == null)
            {
                return;
            }

            var nRunType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NRun", logFailures: false);
            var nRun = nRunType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (nRun == null)
            {
                return;
            }

            var globalUi = nRun.GetType().GetProperty("GlobalUi", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(nRun);
            if (globalUi == null)
            {
                return;
            }

            PrepareHudForRebind(globalUi);

            bool reboundTopBar = TryInvokeInitialize(globalUi, "TopBar", runState);
            bool reboundRelic = TryInvokeInitialize(globalUi, "RelicInventory", runState);
            bool reboundPotion = TryInvokeInitializeOnNested(globalUi, "TopBar", "PotionContainer", runState);
            bool portraitFixed = TryForceSinglePortraitIcon(globalUi, runState);
            bool activeScreenUpdated = TryUpdateActiveScreenContext();

            if (reboundTopBar || reboundRelic || reboundPotion || portraitFixed || activeScreenUpdated)
            {
                SingleDog.MainFile.Logger.Info($"[HudRefresh] rebound hud for slot={squadIndex}, netId={playerId} (topBar={reboundTopBar}, relic={reboundRelic}, potion={reboundPotion}, portrait={portraitFixed}, ctx={activeScreenUpdated})");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[HudRefresh] failed: {ex.Message}");
        }
    }

    private static object? ResolveRunState()
    {
        var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
        var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        if (runManager == null)
        {
            return null;
        }

        var debugOnlyGetState = runManager.GetType().GetMethod("DebugOnlyGetState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (debugOnlyGetState != null)
        {
            try
            {
                var state = debugOnlyGetState.Invoke(runManager, null);
                if (state != null)
                {
                    return state;
                }
            }
            catch
            {
            }
        }

        return runManager.GetType().GetProperty("State", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(runManager);
    }

    private static bool TryInvokeInitialize(object owner, string memberName, object runState)
    {
        object? target =
            owner.GetType().GetProperty(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(owner)
            ?? owner.GetType().GetField(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(owner);
        if (target == null)
        {
            return false;
        }

        var initialize = target.GetType().GetMethod("Initialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { runState.GetType() }, null)
            ?? target.GetType().GetMethod("Initialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (initialize == null)
        {
            return false;
        }

        try
        {
            if (initialize.GetParameters().Length == 1)
            {
                initialize.Invoke(target, new[] { runState });
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private static bool TryInvokeInitializeOnNested(object owner, string firstMemberName, string nestedMemberName, object runState)
    {
        object? first =
            owner.GetType().GetProperty(firstMemberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(owner)
            ?? owner.GetType().GetField(firstMemberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(owner);
        if (first == null)
        {
            return false;
        }

        return TryInvokeInitialize(first, nestedMemberName, runState);
    }

    private static void PrepareHudForRebind(object globalUi)
    {
        try
        {
            object? topBar =
                globalUi.GetType().GetProperty("TopBar", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(globalUi)
                ?? globalUi.GetType().GetField("TopBar", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(globalUi);
            object? relicInventory =
                globalUi.GetType().GetProperty("RelicInventory", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(globalUi)
                ?? globalUi.GetType().GetField("RelicInventory", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(globalUi);

            if (topBar != null)
            {
                PrepareTopBarForRebind(topBar);
                var potionContainer =
                    topBar.GetType().GetProperty("PotionContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar)
                    ?? topBar.GetType().GetField("PotionContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar);
                if (potionContainer != null)
                {
                    PreparePotionContainerForRebind(potionContainer);
                }
            }

            if (relicInventory != null)
            {
                PrepareRelicInventoryForRebind(relicInventory);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[HudRefresh] prepare rebind failed: {ex.Message}");
        }
    }

    private static void PrepareTopBarForRebind(object topBar)
    {
        try
        {
            DisconnectPlayerEventsIfPresent(topBar);

            var modifiersContainer =
                topBar.GetType().GetField("_modifiersContainer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar)
                ?? topBar.GetType().GetProperty("ModifiersContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar);
            RemoveAllChildren(modifiersContainer);

            var portrait =
                topBar.GetType().GetProperty("Portrait", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar)
                ?? topBar.GetType().GetField("Portrait", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar);
            RemoveAllChildren(portrait);
        }
        catch
        {
        }
    }

    private static void PreparePotionContainerForRebind(object potionContainer)
    {
        try
        {
            DisconnectPlayerEventsIfPresent(potionContainer);

            var holdersField = potionContainer.GetType().GetField("_holders", BindingFlags.NonPublic | BindingFlags.Instance);
            if (holdersField?.GetValue(potionContainer) is not IEnumerable holders)
            {
                return;
            }

            foreach (var holder in holders)
            {
                if (holder == null)
                {
                    continue;
                }

                var potionProp = holder.GetType().GetProperty("Potion", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object? potion = potionProp?.GetValue(holder);
                if (potion != null)
                {
                    RemoveChildAndQueueFree(holder, potion);

                    var potionBackingField = holder.GetType().GetField("<Potion>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (potionBackingField != null)
                    {
                        potionBackingField.SetValue(holder, null);
                    }
                }
            }
        }
        catch
        {
        }
    }

    private static void PrepareRelicInventoryForRebind(object relicInventory)
    {
        try
        {
            DisconnectPlayerEventsIfPresent(relicInventory);

            var relicNodesProp = relicInventory.GetType().GetProperty("RelicNodes", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (relicNodesProp?.GetValue(relicInventory) is IEnumerable relicNodes)
            {
                foreach (var node in relicNodes.Cast<object>().ToList())
                {
                    RemoveChildAndQueueFree(relicInventory, node);
                }
            }

            var backingList = relicInventory.GetType().GetField("_relicNodes", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(relicInventory);
            (backingList as IList)?.Clear();
        }
        catch
        {
        }
    }

    private static void DisconnectPlayerEventsIfPresent(object target)
    {
        var method = target.GetType().GetMethod("DisconnectPlayerEvents", BindingFlags.NonPublic | BindingFlags.Instance);
        if (method == null || method.GetParameters().Length != 0)
        {
            return;
        }

        try
        {
            method.Invoke(target, null);
        }
        catch
        {
        }
    }

    private static void RemoveAllChildren(object? parent)
    {
        if (parent == null)
        {
            return;
        }

        object? children = InvokeGetChildren(parent);
        if (children is not IEnumerable enumerable)
        {
            return;
        }

        foreach (var child in enumerable.Cast<object>().ToList())
        {
            RemoveChildAndQueueFree(parent, child);
        }
    }

    private static void RemoveChildAndQueueFree(object parent, object child)
    {
        try
        {
            InvokeRemoveChild(parent, child);
        }
        catch
        {
        }

        try
        {
            InvokeQueueFree(child);
        }
        catch
        {
        }
    }

    private static bool TryForceSinglePortraitIcon(object globalUi, object runState)
    {
        try
        {
            object? topBar =
                globalUi.GetType().GetProperty("TopBar", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(globalUi)
                ?? globalUi.GetType().GetField("TopBar", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(globalUi);
            if (topBar == null)
            {
                return false;
            }

            object? portrait =
                topBar.GetType().GetProperty("Portrait", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar)
                ?? topBar.GetType().GetField("Portrait", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(topBar);
            if (portrait == null)
            {
                return false;
            }

            object? localPlayer = ResolveLocalPlayer(runState);
            object? currentIcon = ResolvePlayerIcon(localPlayer);
            if (currentIcon == null)
            {
                return false;
            }

            object? portraitChildren = InvokeGetChildren(portrait);
            if (portraitChildren is IEnumerable enumerable)
            {
                foreach (var child in enumerable.Cast<object>().ToList())
                {
                    if (ReferenceEquals(child, currentIcon))
                    {
                        continue;
                    }

                    RemoveChildAndQueueFree(portrait, child);
                }
            }

            object? iconParent = currentIcon.GetType().GetMethod("GetParent", BindingFlags.Public | BindingFlags.Instance)?.Invoke(currentIcon, null);
            if (!ReferenceEquals(iconParent, portrait))
            {
                InvokeAddChild(portrait, currentIcon);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static object? ResolveLocalPlayer(object runState)
    {
        try
        {
            var localContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Context.LocalContext", logFailures: false);
            var methods = localContextType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "GetMe" && m.GetParameters().Length == 1)
                .ToList();
            if (methods == null || methods.Count == 0)
            {
                return null;
            }

            foreach (var method in methods)
            {
                var pType = method.GetParameters()[0].ParameterType;
                if (!pType.IsAssignableFrom(runState.GetType()) && !runState.GetType().IsAssignableTo(pType))
                {
                    continue;
                }

                return method.Invoke(null, new[] { runState });
            }

            return methods[0].Invoke(null, new[] { runState });
        }
        catch
        {
            return null;
        }
    }

    private static object? ResolvePlayerIcon(object? player)
    {
        if (player == null)
        {
            return null;
        }

        try
        {
            object? character =
                player.GetType().GetProperty("Character", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(player)
                ?? player.GetType().GetField("Character", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(player);
            if (character == null)
            {
                return null;
            }

            return character.GetType().GetProperty("Icon", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(character)
                ?? character.GetType().GetField("Icon", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(character);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryUpdateActiveScreenContext()
    {
        var activeScreenType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.ScreenState.ActiveScreenContext", logFailures: false);
        var activeScreenInstance = activeScreenType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        if (activeScreenInstance == null)
        {
            return false;
        }

        var update = activeScreenInstance.GetType().GetMethod("Update", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (update == null || update.GetParameters().Length != 0)
        {
            return false;
        }

        try
        {
            update.Invoke(activeScreenInstance, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 灏嗚鑹叉Ы浣嶇殑褰撳墠鑳介噺鍊煎悓姝ュ啓鍏ュ師鐢?PlayerCombatState锛岀‘淇濆垏鎹㈠悗鑳介噺鏄剧ず姝ｇ‘銆?    /// </summary>
    private static void TrySyncNativePlayerEnergyForSlot(object me, int squadIndex)
    {
        try
        {
            if (squadIndex < 0 || squadIndex >= SquadController.Instance.SquadMembers.Count)
            {
                return;
            }

            int energyTarget = SquadController.Instance.SquadMembers[squadIndex].CurrentEnergy;

            var pcs =
                me.GetType().GetProperty("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me)
                ?? me.GetType().GetField("PlayerCombatState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me);
            if (pcs == null)
            {
                return;
            }

            // 灏濊瘯 EnergyModel 妯″紡锛欵nergy.Current 鎴?Energy._current
            object? energyModel =
                pcs.GetType().GetProperty("Energy", BindingFlags.Public | BindingFlags.Instance)?.GetValue(pcs)
                ?? pcs.GetType().GetField("_energy", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(pcs);

            if (energyModel != null)
            {
                var currentProp = energyModel.GetType().GetProperty("Current", BindingFlags.Public | BindingFlags.Instance);
                if (currentProp?.CanWrite == true)
                {
                    currentProp.SetValue(energyModel, energyTarget);
                    SingleDog.MainFile.Logger.Info($"[NativeSwitch] synced EnergyModel.Current={energyTarget} for slot={squadIndex}");
                    return;
                }

                var currentField = GetFieldRecursive(energyModel.GetType(), "_current")
                                   ?? GetFieldRecursive(energyModel.GetType(), "current");
                if (currentField != null)
                {
                    currentField.SetValue(energyModel, energyTarget);
                    SingleDog.MainFile.Logger.Info($"[NativeSwitch] synced energyModel._current={energyTarget} for slot={squadIndex}");
                    return;
                }
            }

            // Fallback: try writing int-like energy properties directly on PlayerCombatState.
            foreach (var name in new[] { "CurrentEnergy", "Energy", "EnergyRemaining", "EnergyCurrent" })
            {
                var p = pcs.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (p == null || !p.CanWrite)
                {
                    continue;
                }

                if (p.PropertyType == typeof(int) || p.PropertyType == typeof(int?))
                {
                    p.SetValue(pcs, energyTarget);
                    SingleDog.MainFile.Logger.Info($"[NativeSwitch] synced pcs.{name}={energyTarget} for slot={squadIndex}");
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[NativeSwitch] TrySyncNativePlayerEnergyForSlot failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 濡傛灉鐩爣鐜╁鎵嬩腑娌℃湁鐗岋紙棣栨鍒囨崲鍒拌瑙掕壊锛夛紝瑙﹀彂娓告垙涓哄叾鎶借捣濮嬫墜鐗屻€?    /// </summary>
    private static void TryEnsurePlayerHasInitialHand(object me, int squadIndex)
    {
        try
        {
            // 涓嶄负 slot 0 骞查鈥斺€旀父鎴忚嚜宸卞鐞嗕富鐜╁
            if (squadIndex == 0)
            {
                return;
            }

            var pcs =
                me.GetType().GetProperty("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me)
                ?? me.GetType().GetField("PlayerCombatState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me);

            var handPile =
                pcs?.GetType().GetProperty("Hand", BindingFlags.Public | BindingFlags.Instance)?.GetValue(pcs)
                ?? pcs?.GetType().GetField("Hand", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(pcs);

            var cardsObj = handPile?.GetType().GetProperty("Cards", BindingFlags.Public | BindingFlags.Instance)?.GetValue(handPile);
            if (cardsObj is IEnumerable existing && existing.Cast<object>().Any())
            {
                // 鎵嬬墝闈炵┖锛屼笉闇€瑕侀澶栨娊鐗?                return;
            }

            SingleDog.MainFile.Logger.Info($"[NativeSwitch] slot={squadIndex} has empty hand, attempting initial draw.");
            TryDrawStartingHandForPlayer(me, pcs);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[NativeSwitch] TryEnsurePlayerHasInitialHand failed: {ex.Message}");
        }
    }

    private static void TryDrawStartingHandForPlayer(object player, object? pcs)
    {
        const int drawCount = 5;

        // 灏濊瘯 Player.DrawCards(int)
        foreach (var name in new[] { "DrawCards", "DrawStartingHand", "DrawInitialHand", "DrawStartHand" })
        {
            var m = player.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (m == null)
            {
                continue;
            }

            var parms = m.GetParameters();
            if (parms.Length == 0)
            {
                try
                {
                    m.Invoke(player, null);
                    SingleDog.MainFile.Logger.Info($"[NativeSwitch] drew starting hand via Player.{name}()");
                    return;
                }
                catch { }
            }
            else if (parms.Length == 1 && parms[0].ParameterType == typeof(int))
            {
                try
                {
                    m.Invoke(player, new object[] { drawCount });
                    SingleDog.MainFile.Logger.Info($"[NativeSwitch] drew starting hand via Player.{name}({drawCount})");
                    return;
                }
                catch { }
            }
        }

        if (pcs == null)
        {
            return;
        }

        // 灏濊瘯 PlayerCombatState.DrawCards(int)
        var pcsDrawCards = pcs.GetType().GetMethod("DrawCards", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (pcsDrawCards != null)
        {
            var parms = pcsDrawCards.GetParameters();
            if (parms.Length == 1 && parms[0].ParameterType == typeof(int))
            {
                try
                {
                    pcsDrawCards.Invoke(pcs, new object[] { drawCount });
                    SingleDog.MainFile.Logger.Info($"[NativeSwitch] drew starting hand via PlayerCombatState.DrawCards({drawCount})");
                }
                catch (Exception ex)
                {
                    SingleDog.MainFile.Logger.Warn($"[NativeSwitch] PlayerCombatState.DrawCards failed: {ex.Message}");
                }
            }
        }
    }

    private static void TryRefreshCombatUiForActiveLocalPlayer(ulong playerId, int squadIndex)
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"[SDDBG] TryRefreshCombatUiForActiveLocalPlayer entered. Build={SingleDog.MainFile.BuildStamp}, slot={squadIndex}, netId={playerId}");
            var nCombatRoomType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom", logFailures: false);
            var room = nCombatRoomType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (room == null)
            {
                SingleDog.MainFile.Logger.Info("[CombatRefresh] skipped: NCombatRoom.Instance is null.");
                return;
            }

            var ui = room.GetType().GetProperty("Ui", BindingFlags.Public | BindingFlags.Instance)?.GetValue(room);
            if (ui == null)
            {
                SingleDog.MainFile.Logger.Info("[CombatRefresh] skipped: combat room Ui is null.");
                return;
            }

            var combatState = ui.GetType().GetField("_state", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(ui);
            if (combatState == null)
            {
                SingleDog.MainFile.Logger.Info("[CombatRefresh] skipped: NCombatUi._state is null.");
                return;
            }

            object? me =
                squadIndex >= 0 && squadIndex < SquadController.Instance.SquadMembers.Count
                    ? SquadController.Instance.SquadMembers[squadIndex].PlayerInstance
                    : null;
            me ??= ResolveLocalPlayer(combatState);
            if (me == null)
            {
                SingleDog.MainFile.Logger.Info("[CombatRefresh] skipped: ResolveLocalPlayer(combatState) returned null.");
                return;
            }

            TrySyncNativePlayerEnergyForSlot(me, squadIndex);
            // TryEnsurePlayerHasInitialHand 鏆傛椂绂佺敤锛?            // DrawCards 浼氬悜娓告垙 action queue 閲屾帓闃燂紝瀵艰嚧涓嬩竴鍥炲悎鏃堕潪褰撳墠瑙掕壊鐨勭墝娣峰叆鍙鎵嬬墝閫犳垚 NPE銆?            // 闇€瑕佹壘鍒版纭殑銆屼粎濉厖 PlayerCombatState 鑰屼笉瑙﹀彂 UI draw action銆嶇殑 API 鍚庡啀鍚敤銆?            // TryEnsurePlayerHasInitialHand(me, squadIndex);

            bool piles = TryRebindCombatPiles(ui, me);
            var meterResult = TryRebindCombatMeters(ui, me);
            bool endTurn = TryRebindEndTurnButton(ui, combatState);
            int handCount = RefreshCombatHand(ui, combatState, me);
            if (handCount <= 0)
            {
                TryEnsurePlayerHasInitialHand(me, squadIndex);
                handCount = RefreshCombatHand(ui, combatState, me);
            }
            SingleDog.MainFile.Logger.Info($"[CombatRefresh] rebound combat ui for slot={squadIndex}, netId={playerId} (hand={handCount}, endTurn={endTurn}, energy={meterResult.energy}, stars={meterResult.stars}, piles={piles})");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[CombatRefresh] failed: {ex.Message}");
        }
    }

    private static int RefreshCombatHand(object combatUi, object combatState, object me)
    {
        try
        {
            var hand = combatUi.GetType().GetProperty("Hand", BindingFlags.Public | BindingFlags.Instance)?.GetValue(combatUi);
            if (hand == null)
            {
                return -1;
            }

            PrepareHandForRebind(hand);
            hand.GetType().GetMethod("CancelAllCardPlay", BindingFlags.Public | BindingFlags.Instance)?.Invoke(hand, null);

            var removeByModel = hand.GetType().GetMethod("Remove", BindingFlags.Public | BindingFlags.Instance);
            var addMethod = hand.GetType().GetMethod("Add", BindingFlags.Public | BindingFlags.Instance);
            var onStateChanged = hand.GetType().GetMethod("OnCombatStateChanged", BindingFlags.NonPublic | BindingFlags.Instance);
            var forceRefresh = hand.GetType().GetMethod("ForceRefreshCardIndices", BindingFlags.Public | BindingFlags.Instance);
            var enableNav = hand.GetType().GetMethod("EnableControllerNavigation", BindingFlags.Public | BindingFlags.Instance);
            if (removeByModel == null || addMethod == null)
            {
                return -1;
            }

            // 灏濊瘯澶氱鍙兘鐨勫睘鎬?瀛楁鍚嶆潵鑾峰彇鎵嬬墝瀹瑰櫒鑺傜偣
            var holderContainer =
                hand.GetType().GetProperty("CardHolderContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(hand)
                ?? hand.GetType().GetProperty("HandContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(hand)
                ?? hand.GetType().GetField("_cardHolderContainer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(hand)
                ?? hand.GetType().GetField("_handContainer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(hand)
                ?? hand.GetType().GetField("_holderContainer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(hand);

            if (holderContainer != null)
            {
                object? childrenObj = InvokeGetChildren(holderContainer);
                if (childrenObj is IEnumerable children)
                {
                    var toRemove = new List<object>();
                    foreach (var child in children.Cast<object>())
                    {
                        var model = child.GetType().GetProperty("CardModel", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(child);
                        if (model != null)
                        {
                            toRemove.Add(model);
                        }
                    }

                    foreach (var model in toRemove)
                    {
                        removeByModel.Invoke(hand, new[] { model });
                    }
                }
            }
            else
            {
                // 鍥為€€锛氱洿鎺ョ敤 GetChildren 浠?hand 鑷韩鏌ユ壘骞舵竻闄ゆ墍鏈夋寔鏈?CardModel 鐨勫瓙鑺傜偣
                object? directChildren = InvokeGetChildren(hand);
                if (directChildren is IEnumerable directEnum)
                {
                    var toRemove = new List<object>();
                    foreach (var child in directEnum.Cast<object>())
                    {
                        var model = child.GetType().GetProperty("CardModel", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(child);
                        if (model != null)
                        {
                            toRemove.Add(model);
                        }
                    }

                    foreach (var model in toRemove)
                    {
                        removeByModel.Invoke(hand, new[] { model });
                    }

                    if (toRemove.Count > 0)
                    {
                        SingleDog.MainFile.Logger.Info($"[CombatRefresh] cleared {toRemove.Count} cards via direct hand children (fallback).");
                    }
                }
            }

            var playerCombatState =
                me.GetType().GetProperty("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me)
                ?? me.GetType().GetField("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me);
            var handPile =
                playerCombatState?.GetType().GetProperty("Hand", BindingFlags.Public | BindingFlags.Instance)?.GetValue(playerCombatState)
                ?? playerCombatState?.GetType().GetField("Hand", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(playerCombatState);
            var cardsObj = handPile?.GetType().GetProperty("Cards", BindingFlags.Public | BindingFlags.Instance)?.GetValue(handPile);
            if (cardsObj is not IEnumerable cards)
            {
                return -1;
            }

            var nCardType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Cards.NCard", logFailures: false);
            var nCardCreate = nCardType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m =>
                {
                    if (m.Name != "Create")
                    {
                        return false;
                    }

                    var ps = m.GetParameters();
                    return ps.Length >= 1;
                });
            if (nCardCreate == null)
            {
                return -1;
            }

            // 纭畾 NPlayerHand.Add 鐨勫疄闄呭弬鏁版暟閲忥紝閬垮厤 Parameter count mismatch
            var addMethodParams = addMethod.GetParameters();
            int added = 0;
            foreach (var card in cards)
            {
                if (card == null)
                {
                    continue;
                }

                var createParams = nCardCreate.GetParameters();
                object? nCard;
                if (createParams.Length == 1)
                {
                    nCard = nCardCreate.Invoke(null, new[] { card });
                }
                else
                {
                    // Always request visible card visuals; passing enum default(0) maps to None and can throw in NCard.UpdateVisuals.
                    object visibilityArg;
                    if (createParams[1].ParameterType.IsEnum)
                    {
                        visibilityArg = Enum.IsDefined(createParams[1].ParameterType, "Visible")
                            ? Enum.Parse(createParams[1].ParameterType, "Visible")
                            : Enum.ToObject(createParams[1].ParameterType, 1);
                    }
                    else
                    {
                        visibilityArg = Activator.CreateInstance(createParams[1].ParameterType) ?? 1;
                    }

                    nCard = nCardCreate.Invoke(null, new[] { card, visibilityArg });
                }
                if (nCard == null)
                {
                    continue;
                }

                object[] addArgs = addMethodParams.Length switch
                {
                    1 => new[] { nCard },
                    2 => new[] { nCard, (object)added },
                    _ => new[] { nCard, (object)added, (object)false }
                };
                addMethod.Invoke(hand, addArgs);
                added++;
            }

            forceRefresh?.Invoke(hand, null);
            onStateChanged?.Invoke(hand, new[] { combatState });
            enableNav?.Invoke(hand, null);
            return added;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[CombatRefresh] hand rebuild failed: {ex.Message}");
            return -1;
        }
    }

    private static void PrepareHandForRebind(object hand)
    {
        try
        {
            var awaitingQueueField = hand.GetType().GetField("_holdersAwaitingQueue", BindingFlags.NonPublic | BindingFlags.Instance);
            if (awaitingQueueField?.GetValue(hand) is IDictionary awaitingQueue)
            {
                foreach (var holder in awaitingQueue.Keys.Cast<object>().ToList())
                {
                    RemoveFromParentAndQueueFree(holder);
                }

                awaitingQueue.Clear();
            }

            var selectedCardsField = hand.GetType().GetField("_selectedCards", BindingFlags.NonPublic | BindingFlags.Instance);
            (selectedCardsField?.GetValue(hand) as IList)?.Clear();

            var selectedContainer = hand.GetType().GetField("_selectedHandCardContainer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(hand);
            RemoveAllChildren(selectedContainer);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[CombatRefresh] prepare hand failed: {ex.Message}");
        }
    }

    private static bool TryRebindCombatPiles(object combatUi, object me)
    {
        try
        {
            var container =
                combatUi.GetType().GetField("_combatPilesContainer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combatUi)
                ?? combatUi.GetType().GetProperty("CombatPilesContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combatUi);
            if (container == null)
            {
                return false;
            }

            foreach (var propName in new[] { "DrawPile", "DiscardPile", "ExhaustPile" })
            {
                var pileButton = container.GetType().GetProperty(propName, BindingFlags.Public | BindingFlags.Instance)?.GetValue(container);
                PrepareCombatPileForRebind(pileButton);
            }

            container.GetType().GetMethod("Initialize", BindingFlags.Public | BindingFlags.Instance)?.Invoke(container, new[] { me });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void PrepareCombatPileForRebind(object? pileButton)
    {
        if (pileButton == null)
        {
            return;
        }

        try
        {
            var pileField = GetFieldRecursive(pileButton.GetType(), "_pile");
            object? pile = pileField?.GetValue(pileButton);
            if (pile == null)
            {
                return;
            }

            var addEvent = pile.GetType().GetEvent("CardAddFinished", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var removeEvent = pile.GetType().GetEvent("CardRemoveFinished", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var addMethod = GetMethodRecursive(pileButton.GetType(), "AddCard", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            var removeMethod = GetMethodRecursive(pileButton.GetType(), "RemoveCard", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);

            if (addEvent != null && addMethod != null)
            {
                var handler = Delegate.CreateDelegate(addEvent.EventHandlerType!, pileButton, addMethod, false);
                if (handler != null)
                {
                    addEvent.RemoveEventHandler(pile, handler);
                }
            }

            if (removeEvent != null && removeMethod != null)
            {
                var handler = Delegate.CreateDelegate(removeEvent.EventHandlerType!, pileButton, removeMethod, false);
                if (handler != null)
                {
                    removeEvent.RemoveEventHandler(pile, handler);
                }
            }
        }
        catch
        {
        }
    }

    private static (bool energy, bool stars) TryRebindCombatMeters(object combatUi, object me)
    {
        try
        {
            var energyContainer = combatUi.GetType().GetProperty("EnergyCounterContainer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(combatUi);
            if (energyContainer == null)
            {
                return (false, false);
            }

            var starField = GetFieldRecursive(combatUi.GetType(), "_starCounter");
            var energyField = GetFieldRecursive(combatUi.GetType(), "_energyCounter");
            object? starCounter = starField?.GetValue(combatUi);
            object? oldEnergyCounter = energyField?.GetValue(combatUi);

            bool starRebound = TryPrepareAndRebindStarCounter(starCounter, me);

            if (starCounter != null && oldEnergyCounter != null)
            {
                TryDetachChild(oldEnergyCounter, starCounter);
            }

            if (oldEnergyCounter != null)
            {
                RemoveFromParentAndQueueFree(oldEnergyCounter);
            }

            var energyCounterType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter", logFailures: false);
            var create = energyCounterType?.GetMethod("Create", BindingFlags.Public | BindingFlags.Static);
            object? newEnergyCounter = create?.Invoke(null, new[] { me });
            if (newEnergyCounter == null)
            {
                return (false, starRebound);
            }

            InvokeAddChild(energyContainer, newEnergyCounter);
            energyField?.SetValue(combatUi, newEnergyCounter);

            if (starCounter != null)
            {
                InvokeAddChild(newEnergyCounter, starCounter);
            }

            return (true, starRebound);
        }
        catch
        {
            return (false, false);
        }
    }

    private static bool TryPrepareAndRebindStarCounter(object? starCounter, object me)
    {
        if (starCounter == null)
        {
            return false;
        }

        try
        {
            var starCounterType = starCounter.GetType();
            var playerField = GetFieldRecursive(starCounterType, "_player");
            var listeningField = GetFieldRecursive(starCounterType, "_isListeningToCombatState");
            object? oldPlayer = playerField?.GetValue(starCounter);
            if (oldPlayer != null && listeningField?.GetValue(starCounter) is bool listening && listening)
            {
                var pcs =
                    oldPlayer.GetType().GetProperty("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(oldPlayer)
                    ?? oldPlayer.GetType().GetField("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(oldPlayer);
                var eventInfo = pcs?.GetType().GetEvent("StarsChanged", BindingFlags.Public | BindingFlags.Instance);
                var handlerMethod = GetMethodRecursive(starCounterType, "OnStarsChanged", BindingFlags.NonPublic | BindingFlags.Instance);
                if (pcs != null && eventInfo != null && handlerMethod != null)
                {
                    var handler = Delegate.CreateDelegate(eventInfo.EventHandlerType!, starCounter, handlerMethod, false);
                    if (handler != null)
                    {
                        eventInfo.RemoveEventHandler(pcs, handler);
                    }
                }

                listeningField?.SetValue(starCounter, false);
            }

            starCounterType.GetMethod("Initialize", BindingFlags.Public | BindingFlags.Instance)?.Invoke(starCounter, new[] { me });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryRebindEndTurnButton(object combatUi, object combatState)
    {
        try
        {
            var endTurnButton = combatUi.GetType().GetProperty("EndTurnButton", BindingFlags.Public | BindingFlags.Instance)?.GetValue(combatUi);
            if (endTurnButton == null)
            {
                return false;
            }

            var voteContainer = GetFieldRecursive(endTurnButton.GetType(), "_playerIconContainer")?.GetValue(endTurnButton);
            PrepareVoteContainerForRebind(voteContainer);

            endTurnButton.GetType().GetMethod("Initialize", BindingFlags.Public | BindingFlags.Instance)?.Invoke(endTurnButton, new[] { combatState });
            endTurnButton.GetType().GetMethod("RefreshEnabled", BindingFlags.Public | BindingFlags.Instance)?.Invoke(endTurnButton, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void PrepareVoteContainerForRebind(object? voteContainer)
    {
        if (voteContainer == null)
        {
            return;
        }

        try
        {
            RemoveAllChildren(voteContainer);
            foreach (var fieldName in new[] { "_votes", "_iconsAnimatingOut", "_allPlayers" })
            {
                var field = GetFieldRecursive(voteContainer.GetType(), fieldName);
                (field?.GetValue(voteContainer) as IList)?.Clear();
            }
        }
        catch
        {
        }
    }

    private static void TryDetachChild(object parent, object child)
    {
        try
        {
            InvokeRemoveChild(parent, child);
        }
        catch
        {
        }
    }

    private static void RemoveFromParentAndQueueFree(object node)
    {
        try
        {
            object? parent = node.GetType().GetMethod("GetParent", BindingFlags.Public | BindingFlags.Instance)?.Invoke(node, null);
            if (parent != null)
            {
                InvokeRemoveChild(parent, node);
            }
        }
        catch
        {
        }

        try
        {
            InvokeQueueFree(node);
        }
        catch
        {
        }
    }

    private static object? InvokeGetChildren(object node)
    {
        var methods = node.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == "GetChildren")
            .ToList();
        foreach (var m in methods)
        {
            try
            {
                var ps = m.GetParameters();
                if (ps.Length == 0)
                {
                    return m.Invoke(node, null);
                }

                if (ps.Length == 1 && ps[0].ParameterType == typeof(bool))
                {
                    return m.Invoke(node, new object[] { false });
                }
            }
            catch
            {
            }
        }

        return null;
    }

    private static void InvokeAddChild(object parent, object child)
    {
        var methods = parent.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == "AddChild")
            .ToList();
        foreach (var m in methods)
        {
            try
            {
                var ps = m.GetParameters();
                if (ps.Length == 1)
                {
                    m.Invoke(parent, new[] { child });
                    return;
                }

                if (ps.Length == 2 && ps[1].ParameterType == typeof(bool))
                {
                    m.Invoke(parent, new object[] { child, false });
                    return;
                }

                if (ps.Length == 3)
                {
                    object internalMode = ps[2].ParameterType.IsEnum
                        ? Enum.ToObject(ps[2].ParameterType, 0)
                        : Activator.CreateInstance(ps[2].ParameterType) ?? 0;
                    m.Invoke(parent, new object[] { child, false, internalMode });
                    return;
                }
            }
            catch
            {
            }
        }
    }

    private static void InvokeRemoveChild(object parent, object child)
    {
        var method = parent.GetType().GetMethod("RemoveChild", BindingFlags.Public | BindingFlags.Instance);
        if (method == null)
        {
            return;
        }

        var ps = method.GetParameters();
        if (ps.Length == 1)
        {
            method.Invoke(parent, new[] { child });
        }
    }

    private static void InvokeQueueFree(object node)
    {
        var method = node.GetType().GetMethod("QueueFree", BindingFlags.Public | BindingFlags.Instance);
        if (method == null || method.GetParameters().Length != 0)
        {
            return;
        }

        method.Invoke(node, null);
    }

    private static FieldInfo? GetFieldRecursive(Type type, string name)
    {
        Type? current = type;
        while (current != null)
        {
            var field = current.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null)
            {
                return field;
            }

            current = current.BaseType;
        }

        return null;
    }

    private static MethodInfo? GetMethodRecursive(Type type, string name, BindingFlags flags)
    {
        Type? current = type;
        while (current != null)
        {
            var method = current.GetMethod(name, flags);
            if (method != null)
            {
                return method;
            }

            current = current.BaseType;
        }

        return null;
    }

    private static List<object> ResolveRuntimePlayers()
    {
        var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
        var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        var currentRun = runManagerType?.GetProperty("CurrentRun", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
        var list = TryGetPlayersList(currentRun);
        if (list.Count > 0) return list;

        var nGameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame", logFailures: false);
        var nGame = nGameType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        list = TryGetPlayersList(nGame);
        if (list.Count > 0) return list;

        list = TryGetPlayersList(runManager);
        return list;
    }

    private static List<object> TryGetPlayersList(object? obj)
    {
        if (obj == null)
        {
            return new List<object>();
        }

        var direct = ToObjectList(GetProperty(obj, "Players"));
        if (direct.Count > 0) return direct;

        foreach (var p in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            object? value;
            try { value = p.GetValue(obj); } catch { continue; }
            var nested = ToObjectList(GetProperty(value, "Players"));
            if (nested.Count > 0) return nested;
        }

        return new List<object>();
    }

    private static object? GetProperty(object? obj, string name)
    {
        if (obj == null) return null;
        var p = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return p?.GetValue(obj);
    }

    private static List<object> ToObjectList(object? maybeEnumerable)
    {
        var list = new List<object>();
        if (maybeEnumerable is not IEnumerable e || maybeEnumerable is string)
        {
            return list;
        }

        foreach (var item in e)
        {
            if (item != null) list.Add(item);
        }

        return list;
    }

    private static ulong? GetPlayerId(object? playerObj)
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

