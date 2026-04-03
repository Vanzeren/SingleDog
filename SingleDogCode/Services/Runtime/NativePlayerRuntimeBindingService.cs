using SingleDog.Controllers;
using SingleDog.Util;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SingleDog.Services;

internal static class NativePlayerRuntimeBindingService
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

    private static readonly HashSet<string> LoggedTargetTypes = new();
    private static bool _loggedCandidates;

    public static bool TrySwitchTargets(int squadIndex, ulong playerId, object? playerObj)
    {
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
        return changed || localContextChanged || syncedLocalPlayerFields;
    }

    public static bool TrySetLocalContextNetId(ulong playerId)
    {
        try
        {
            var localContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Context.LocalContext", logFailures: false);
            var netIdProp = localContextType?.GetProperty("NetId", BindingFlags.Public | BindingFlags.Static);
            if (netIdProp == null || !netIdProp.CanWrite)
            {
                return false;
            }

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

    public static void EnsureSlotsBoundToRuntimePlayers(bool forceRebind = false)
    {
        var players = ResolveRuntimePlayers();
        if (players.Count == 0)
        {
            return;
        }

        var squad = SquadController.Instance.SquadMembers;

        // 强制重新绑定：清理所有现有绑定
        if (forceRebind)
        {
            foreach (var slot in squad)
            {
                slot.PlayerInstance = null;
            }
            SingleDog.MainFile.Logger.Info("[EnsureSlotsBound] force rebind: cleared all PlayerInstance bindings.");
        }

        var byNetId = new Dictionary<ulong, object>();
        foreach (var player in players)
        {
            var id = GetPlayerId(player);
            if (id.HasValue && !byNetId.ContainsKey(id.Value))
            {
                byNetId[id.Value] = player;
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

    public static ulong? GetPlayerId(object? playerObj)
    {
        if (playerObj == null)
        {
            return null;
        }

        var type = playerObj.GetType();
        var prop = type.GetProperty("NetId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                   ?? type.GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (prop != null)
        {
            var value = prop.GetValue(playerObj);
            if (value is ulong ulongValue)
            {
                return ulongValue;
            }
        }

        var field = type.GetField("netId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? type.GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field != null)
        {
            var value = field.GetValue(playerObj);
            if (value is ulong ulongValue)
            {
                return ulongValue;
            }
        }

        return null;
    }

    private static void LogTargetsOnce(List<object> targets)
    {
        foreach (var target in targets)
        {
            var key = target.GetType().FullName ?? target.GetType().Name;
            if (LoggedTargetTypes.Add(key))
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
        foreach (var target in targets)
        {
            var methods = target.GetType()
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(method =>
                {
                    string n = method.Name.ToLowerInvariant();
                    bool hasVerb = CandidateVerbTokens.Any(v => n.Contains(v));
                    bool hasTarget = CandidateTargetTokens.Any(v => n.Contains(v));
                    return hasVerb && hasTarget && method.GetParameters().Length == 1;
                })
                .Take(20)
                .ToList();

            foreach (var method in methods)
            {
                var parameterTypeName = method.GetParameters()[0].ParameterType.Name;
                SingleDog.MainFile.Logger.Info($"[NativeSwitch] candidate method: {target.GetType().Name}.{method.Name}({parameterTypeName})");
            }
        }
    }

    private static bool TryKnownMethods(object target, int squadIndex, ulong playerId, object? playerObj)
    {
        bool changed = false;
        foreach (var methodName in DirectMethodNames)
        {
            var methods = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(method => string.Equals(method.Name, methodName, StringComparison.Ordinal))
                .ToArray();

            foreach (var method in methods)
            {
                changed |= TryInvokeWithBestArg(target, method, squadIndex, playerId, playerObj);
            }
        }

        return changed;
    }

    private static bool TryAutoDiscoverMethods(object target, int squadIndex, ulong playerId, object? playerObj)
    {
        bool changed = false;
        var candidates = target.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(method =>
            {
                if (method.GetParameters().Length != 1)
                {
                    return false;
                }

                string name = method.Name.ToLowerInvariant();
                bool hasVerb = CandidateVerbTokens.Any(v => name.Contains(v));
                bool hasTarget = CandidateTargetTokens.Any(v => name.Contains(v));
                return hasVerb && hasTarget;
            });

        foreach (var method in candidates)
        {
            changed |= TryInvokeWithBestArg(target, method, squadIndex, playerId, playerObj);
        }

        return changed;
    }

    private static bool TryInvokeWithBestArg(object target, MethodInfo method, int squadIndex, ulong playerId, object? playerObj)
    {
        var parameterType = method.GetParameters()[0].ParameterType;

        try
        {
            if (parameterType == typeof(int))
            {
                method.Invoke(target, new object[] { squadIndex });
                return true;
            }

            if (parameterType == typeof(ulong))
            {
                method.Invoke(target, new object[] { playerId });
                return true;
            }

            if (parameterType == typeof(uint))
            {
                method.Invoke(target, new object[] { (uint)playerId });
                return true;
            }

            if (parameterType == typeof(long))
            {
                method.Invoke(target, new object[] { (long)playerId });
                return true;
            }

            if (playerObj != null && parameterType.IsInstanceOfType(playerObj))
            {
                method.Invoke(target, new[] { playerObj });
                return true;
            }
        }
        catch
        {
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
            var prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop == null || !prop.CanWrite || prop.PropertyType != typeof(int))
            {
                continue;
            }

            try
            {
                prop.SetValue(target, value);
                changed = true;
            }
            catch
            {
            }
        }

        return changed;
    }

    private static bool TrySetULongLikeProps(object target, IEnumerable<string> names, ulong value)
    {
        bool changed = false;
        foreach (var name in names)
        {
            var prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop == null || !prop.CanWrite)
            {
                continue;
            }

            try
            {
                if (TryConvertForMemberType(prop.PropertyType, value, out var converted))
                {
                    prop.SetValue(target, converted);
                    changed = true;
                }
            }
            catch
            {
            }
        }

        return changed;
    }

    private static bool TrySetULongLikeFields(object target, IEnumerable<string> names, ulong value)
    {
        bool changed = false;
        foreach (var name in names)
        {
            var field = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null)
            {
                continue;
            }

            try
            {
                if (TryConvertForMemberType(field.FieldType, value, out var converted))
                {
                    field.SetValue(target, converted);
                    changed = true;
                }
            }
            catch
            {
            }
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
            var prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop == null || !prop.CanWrite || !prop.PropertyType.IsInstanceOfType(value))
            {
                continue;
            }

            try
            {
                prop.SetValue(target, value);
                changed = true;
            }
            catch
            {
            }
        }

        return changed;
    }

    private static List<object> ResolveSwitchTargets()
    {
        var result = new List<object>();

        var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
        var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        var currentRun = runManagerType?.GetProperty("CurrentRun", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
        if (currentRun != null)
        {
            result.Add(currentRun);
        }

        if (runManager != null)
        {
            result.Add(runManager);
        }

        var nGameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame", logFailures: false);
        var nGame = nGameType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        if (nGame != null)
        {
            result.Add(nGame);
        }

        foreach (var obj in result.ToList())
        {
            foreach (var prop in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (prop.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                object? value;
                try
                {
                    value = prop.GetValue(obj);
                }
                catch
                {
                    continue;
                }

                if (value == null)
                {
                    continue;
                }

                var valueType = value.GetType();
                if (valueType.IsPrimitive || value is string)
                {
                    continue;
                }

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

    private static List<object> ResolveRuntimePlayers()
    {
        var runManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.RunManager", logFailures: false);
        var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        var currentRun = runManagerType?.GetProperty("CurrentRun", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
        var list = TryGetPlayersList(currentRun);
        if (list.Count > 0)
        {
            return list;
        }

        var nGameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame", logFailures: false);
        var nGame = nGameType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        list = TryGetPlayersList(nGame);
        if (list.Count > 0)
        {
            return list;
        }

        return TryGetPlayersList(runManager);
    }

    private static List<object> TryGetPlayersList(object? obj)
    {
        if (obj == null)
        {
            return new List<object>();
        }

        var direct = ToObjectList(GetProperty(obj, "Players"));
        if (direct.Count > 0)
        {
            return direct;
        }

        foreach (var prop in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? value;
            try
            {
                value = prop.GetValue(obj);
            }
            catch
            {
                continue;
            }

            var nested = ToObjectList(GetProperty(value, "Players"));
            if (nested.Count > 0)
            {
                return nested;
            }
        }

        return new List<object>();
    }

    private static object? GetProperty(object? obj, string name)
    {
        if (obj == null)
        {
            return null;
        }

        var prop = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return prop?.GetValue(obj);
    }

    private static List<object> ToObjectList(object? maybeEnumerable)
    {
        var list = new List<object>();
        if (maybeEnumerable is not IEnumerable enumerable || maybeEnumerable is string)
        {
            return list;
        }

        foreach (var item in enumerable)
        {
            if (item != null)
            {
                list.Add(item);
            }
        }

        return list;
    }
}
