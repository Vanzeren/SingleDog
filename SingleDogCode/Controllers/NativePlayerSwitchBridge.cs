using SingleDog.Util;

using System;
using SingleDog.Services;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SingleDog.Controllers;

/// <summary>
/// 原生玩家切换桥：
/// 1) 绑定运行�?Player 列表
/// 2) 在目标对象图上自动发现并调用可能的“切当前玩家”方�?属�?/// </summary>
public static class NativePlayerSwitchBridge
{
    private static long _lastHudRefreshAtTicks;

    public static bool SwitchToSquadIndex(int squadIndex)
    {
        var squad = SquadController.Instance.SquadMembers;
        if (squadIndex < 0 || squadIndex >= squad.Count)
        {
            return false;
        }

        EnsureSlotsBoundToRuntimePlayers(forceRebind: false);
        object? playerObj = squad[squadIndex].PlayerInstance;
        ulong playerId = squad[squadIndex].RuntimeNetId != 0
            ? squad[squadIndex].RuntimeNetId
            : NativePlayerRuntimeBindingService.GetPlayerId(playerObj) ?? (ulong)(squadIndex + 1);

        bool switched = NativePlayerRuntimeBindingService.TrySwitchTargets(squadIndex, playerId, playerObj);
        if (switched)
        {
            NativePlayerHudRefreshService.RefreshForActiveLocalPlayer(playerId, squadIndex);
            NativePlayerCombatUiRefreshService.RefreshForActiveLocalPlayer(playerId, squadIndex);
            SingleDog.MainFile.Logger.Info($"[NativeSwitch] switched active player to squad index {squadIndex} (netId={playerId}).");
        }
        else
        {
            SingleDog.MainFile.Logger.Warn("[NativeSwitch] found targets but no writable API/field matched.");
        }

        return switched;
    }

    public static bool TrySetLocalContextNetIdPublic(ulong playerId) => NativePlayerRuntimeBindingService.TrySetLocalContextNetId(playerId);

    public static void EnsureSlotsBoundToRuntimePlayers(bool forceRebind = false)
    {
        NativePlayerRuntimeBindingService.EnsureSlotsBoundToRuntimePlayers(forceRebind);
    }

    internal static void TryRefreshHudForActiveLocalPlayer(ulong playerId, int squadIndex)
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

            // Conservative reset: clear holder content and holder nodes, but do not nuke container root children.
            // Some static layout nodes under the container are required by Initialize and removing them can freeze UI.
            var holdersField = potionContainer.GetType().GetField("_holders", BindingFlags.NonPublic | BindingFlags.Instance);
            if (holdersField?.GetValue(potionContainer) is IEnumerable holders)
            {
                foreach (var holder in holders.Cast<object>().ToList())
                {
                    if (holder == null)
                    {
                        continue;
                    }

                    RemoveAllChildren(holder);
                    RemoveChildAndQueueFree(potionContainer, holder);
                }
            }

            ClearCollectionFieldIfPresent(potionContainer, "_holders");
            ClearCollectionFieldIfPresent(potionContainer, "_holderByPotion");
            ClearCollectionFieldIfPresent(potionContainer, "_holdersByPotion");
            ClearCollectionFieldIfPresent(potionContainer, "_potionHolders");
        }
        catch
        {
        }
    }

    private static void ClearCollectionFieldIfPresent(object owner, string fieldName)
    {
        try
        {
            var field = owner.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            if (field?.GetValue(owner) is IList list)
            {
                list.Clear();
                return;
            }

            if (field?.GetValue(owner) is IDictionary map)
            {
                map.Clear();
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
    /// 将角色槽位的当前能量值同步写入原�?PlayerCombatState，确保切换后能量显示正确�?    /// </summary>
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

            // 尝试 EnergyModel 模式：Energy.Current �?Energy._current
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
    /// 如果目标玩家手中没有牌（首次切换到该角色），触发游戏为其抽起始手牌�?    /// </summary>
    private static void TryEnsurePlayerHasInitialHand(object me, int squadIndex)
    {
        try
        {
            // 不为 slot 0 干预——游戏自己处理主玩家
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
                // 手牌非空，不需要额外抽�?                return;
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

        // 尝试 Player.DrawCards(int)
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

        // 尝试 PlayerCombatState.DrawCards(int)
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

    internal static void TryRefreshCombatUiForActiveLocalPlayer(ulong playerId, int squadIndex)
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

            object? me = ResolveCombatPlayerByNetId(combatState, playerId);
            if (me != null
                && squadIndex >= 0
                && squadIndex < SquadController.Instance.SquadMembers.Count)
            {
                SquadController.Instance.SquadMembers[squadIndex].PlayerInstance = me;
            }

            me ??=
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
            // TryEnsurePlayerHasInitialHand 暂时禁用�?            // DrawCards 会向游戏 action queue 里排队，导致下一回合时非当前角色的牌混入可视手牌造成 NPE�?            // 需要找到正确的「仅填充 PlayerCombatState 而不触发 UI draw action」的 API 后再启用�?            // TryEnsurePlayerHasInitialHand(me, squadIndex);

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

            var playerCombatState =
                me.GetType().GetProperty("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me)
                ?? me.GetType().GetField("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me);
            var handPile =
                playerCombatState?.GetType().GetProperty("Hand", BindingFlags.Public | BindingFlags.Instance)?.GetValue(playerCombatState)
                ?? playerCombatState?.GetType().GetField("Hand", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(playerCombatState);
            var cardsObj = handPile?.GetType().GetProperty("Cards", BindingFlags.Public | BindingFlags.Instance)?.GetValue(handPile);
            if (cardsObj is not IEnumerable cards)
            {
                SingleDog.MainFile.Logger.Warn("[CombatRefresh] skipped hand rebuild because target hand cards are unavailable.");
                return -1;
            }

            var cardList = cards.Cast<object>().Where(card => card != null).ToList();

            // 尝试多种可能的属�?字段名来获取手牌容器节点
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
                // 回退：直接用 GetChildren �?hand 自身查找并清除所有持�?CardModel 的子节点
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

            // 确定 NPlayerHand.Add 的实际参数数量，避免 Parameter count mismatch
            var addMethodParams = addMethod.GetParameters();
            int added = 0;
            foreach (var card in cardList)
            {
                var createParams = nCardCreate.GetParameters();
                object? nCard;
                if (createParams.Length == 1)
                {
                    nCard = nCardCreate.Invoke(null, new object?[] { card });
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

                    nCard = nCardCreate.Invoke(null, new object?[] { card, visibilityArg });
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

    private static object? ResolveCombatPlayerByNetId(object combatState, ulong playerId)
    {
        try
        {
            var players =
                combatState.GetType().GetProperty("Players", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combatState)
                ?? combatState.GetType().GetField("Players", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combatState);
            if (players is not IEnumerable enumerable)
            {
                return null;
            }

            foreach (var player in enumerable)
            {
                if (player == null)
                {
                    continue;
                }

                ulong? resolvedPlayerId = NativePlayerRuntimeBindingService.GetPlayerId(player);
                if (resolvedPlayerId == playerId)
                {
                    return player;
                }
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[CombatRefresh] failed to resolve combat player by netId={playerId}: {ex.Message}");
        }

        return null;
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

            // ��֤ Player ������Ч����� PlayerCombatState �Ƿ�ɷ���
            var pcs = me.GetType().GetProperty("PlayerCombatState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me)
                ?? me.GetType().GetField("PlayerCombatState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(me);
            if (pcs == null)
            {
                SingleDog.MainFile.Logger.Warn("[TryRebindCombatMeters] skipped: PlayerCombatState is null, player may be invalid.");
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

}


