using Godot;
using System;
using System.Reflection;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Util;

namespace SingleDog.Controllers;

public partial class MapCharacterSwitchController : Node
{
    private static readonly System.Collections.Generic.Dictionary<ulong, MerchantInventory> _merchantInventoryByPlayer = new();

    private bool _tabConsumed;
    private ulong _lastSwitchAtMs;
    private int _pendingSwitchSteps;

    public override void _Ready()
    {
        SetProcessUnhandledInput(true);
        SetProcess(true);
        SingleDog.MainFile.Logger.Info("[MapSwitch] controller ready. Switch button disabled, tab switching active.");
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo || key.Keycode != Key.Tab)
        {
            return;
        }

        TrySwitchOrQueue(key.ShiftPressed, fromKeyPress: true);
        _tabConsumed = true;
        GetViewport()?.SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        ApplyPendingSwitchesIfPossible();

        bool down = Input.IsKeyPressed(Key.Tab);
        if (!down)
        {
            _tabConsumed = false;
            return;
        }

        if (_tabConsumed)
        {
            return;
        }

        TrySwitchOrQueue(Input.IsKeyPressed(Key.Shift));
        _tabConsumed = true;
    }

    private void TrySwitchOrQueue(bool backward, bool fromKeyPress = false)
    {
        if (SquadController.Instance.SquadMembers.Count <= 1)
        {
            return;
        }

        SingleDog.MainFile.Logger.Info($"[MapSwitch] switch request: backward={backward}, key={fromKeyPress}, combat={IsCombatSceneActive()}, rewards={IsRewardsOverlayActive()}, ctx={IsSwitchContextActive()}");
        if (!CanSwitchInCurrentContext())
        {
            SingleDog.MainFile.Logger.Info("[MapSwitch] switch request ignored: current combat state is not safe for switching.");
            return;
        }

        PerformImmediateSwitch(backward, fromKeyPress);
    }

    private void PerformImmediateSwitch(bool backward, bool fromKeyPress = false)
    {
        if (SquadController.Instance.SquadMembers.Count <= 1 || !IsSwitchContextActive())
        {
            return;
        }

        if (IsCombatSceneActive() && IsCardPlayInProgress())
        {
            SingleDog.MainFile.Logger.Info("[MapSwitch] blocked: card play/targeting in progress.");
            return;
        }

        ulong now = Time.GetTicksMsec();
        // 离散按键事件（fromKeyPress=true）绕过速率限制，只有持续轮询的 _Process 路径受限
        if (!fromKeyPress && now < _lastSwitchAtMs + 180)
        {
            return;
        }
        _lastSwitchAtMs = now;

        bool switched = IsCombatSceneActive()
            ? (backward
                ? SquadController.Instance.SwitchToPreviousCombatCharacter()
                : SquadController.Instance.SwitchToNextCombatCharacter())
            : (backward
                ? SquadController.Instance.SwitchToPreviousAliveCharacter()
                : SquadController.Instance.SwitchToNextAliveCharacter());

        if (!switched)
        {
            return;
        }

        bool nativeOk = NativePlayerSwitchBridge.SwitchToSquadIndex(SquadController.Instance.ActiveCharacterIndex);
        if (!nativeOk)
        {
            SingleDog.MainFile.Logger.Warn("[MapSwitch] squad index changed, but native switch bridge did not find a writable target.");
        }
        else
        {
            string context = IsCombatSceneActive() ? "combat" : "room";
            SingleDog.MainFile.Logger.Info($"[MapSwitch] switched in {context} context, slot={SquadController.Instance.ActiveCharacterIndex}");
            TryRefreshCurrentRoomUiForActivePlayer();
        }
    }

    private void ApplyPendingSwitchesIfPossible()
    {
        if (_pendingSwitchSteps == 0 || !IsSwitchContextActive())
        {
            return;
        }

        int pending = _pendingSwitchSteps;
        _pendingSwitchSteps = 0;

        int times = Math.Min(Math.Abs(pending), Math.Max(1, SquadController.Instance.SquadMembers.Count * 2));
        bool backward = pending < 0;
        for (int i = 0; i < times; i++)
        {
            PerformImmediateSwitch(backward);
        }

        SingleDog.MainFile.Logger.Info($"[MapSwitch] applied queued switch steps: {pending:+#;-#;0}");
    }

    private bool IsCombatSceneActive()
    {
        if (IsRewardsOverlayActive())
        {
            return false;
        }

        // Prefer combat runtime truth: rewards UI can still live under combat room nodes after combat is over.
        bool? inProgress = TryGetCombatInProgress();
        if (inProgress.HasValue)
        {
            return inProgress.Value;
        }

        try
        {
            var root = GetTree()?.Root;
            if (root == null)
            {
                return SquadController.Instance.IsInCombat;
            }

            var stack = new System.Collections.Generic.Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                string typeName = n.GetType().Name;
                if ((typeName.Contains("CombatRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("CombatScreen", StringComparison.OrdinalIgnoreCase))
                    && n.IsInsideTree())
                {
                    return true;
                }

                foreach (Node child in n.GetChildren())
                {
                    stack.Push(child);
                }
            }
        }
        catch
        {
        }

        return SquadController.Instance.IsInCombat;
    }

    private bool? TryGetCombatInProgress()
    {
        try
        {
            var combatManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Combat.CombatManager", logFailures: false)
                ?? Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, sts2");
            var instance = combatManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (instance == null)
            {
                return null;
            }

            var inProgressProp = instance.GetType().GetProperty("IsInProgress", BindingFlags.Public | BindingFlags.Instance);
            if (inProgressProp?.GetValue(instance) is bool inProgress)
            {
                return inProgress;
            }
        }
        catch
        {
        }

        return null;
    }

    private bool IsRewardsOverlayActive()
    {
        try
        {
            var overlayType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack", logFailures: false)
                ?? Type.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack, sts2");
            var overlayInstance = overlayType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (overlayInstance == null)
            {
                return false;
            }

            object? top = overlayInstance.GetType().GetMethod("Peek", BindingFlags.Public | BindingFlags.Instance)?.Invoke(overlayInstance, null);
            if (top == null)
            {
                return false;
            }

            string name = top.GetType().Name;
            return name.Contains("RewardsScreen", StringComparison.OrdinalIgnoreCase)
                || name.Contains("CardRewardSelectionScreen", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private bool IsMapScreenActive()
    {
        try
        {
            var root = GetTree()?.Root;
            if (root == null)
            {
                return false;
            }

            var stack = new System.Collections.Generic.Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var t = n.GetType();
                string typeName = t.Name;
                if (typeName.Contains("MapScreen", StringComparison.OrdinalIgnoreCase)
                    || typeName.Equals("NMapScreen", StringComparison.OrdinalIgnoreCase))
                {
                    var isOpenProp = t.GetProperty("IsOpen", BindingFlags.Public | BindingFlags.Instance);
                    if (isOpenProp?.GetValue(n) is bool isOpen)
                    {
                        if (isOpen)
                        {
                            return true;
                        }
                    }
                    else
                    {
                        return n.IsInsideTree();
                    }
                }

                foreach (Node child in n.GetChildren())
                {
                    stack.Push(child);
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private bool IsSwitchableScreenActive()
    {
        if (IsMapScreenActive())
        {
            return true;
        }

        try
        {
            var root = GetTree()?.Root;
            if (root == null)
            {
                return false;
            }

            var stack = new System.Collections.Generic.Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                string typeName = n.GetType().Name;
                if ((typeName.Contains("EventRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("MerchantRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("RewardsScreen", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("TreasureRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("RestSite", StringComparison.OrdinalIgnoreCase))
                    && n.IsInsideTree())
                {
                    return true;
                }

                foreach (Node child in n.GetChildren())
                {
                    stack.Push(child);
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private bool IsSwitchContextActive()
    {
        return IsCombatSceneActive() || IsSwitchableScreenActive();
    }

    private bool CanSwitchInCurrentContext()
    {
        if (!IsCombatSceneActive())
        {
            return true;
        }

        if (IsCardPlayInProgress())
        {
            return false;
        }

        var activeCharacter = SquadController.Instance.ActiveCharacter;
        return activeCharacter == null || !activeCharacter.HasEndedTurn;
    }

    private bool IsCardPlayInProgress()
    {
        try
        {
            var root = GetTree()?.Root;
            if (root == null)
            {
                return false;
            }

            var combatRoom = FindFirstNodeByTypeName(root, "NCombatRoom");
            var ui = combatRoom?.GetType().GetProperty("Ui", BindingFlags.Public | BindingFlags.Instance)?.GetValue(combatRoom);
            var hand = ui?.GetType().GetProperty("Hand", BindingFlags.Public | BindingFlags.Instance)?.GetValue(ui);
            if (hand == null)
            {
                return false;
            }

            var inCardPlayProp = hand.GetType().GetProperty("InCardPlay", BindingFlags.Public | BindingFlags.Instance);
            if (inCardPlayProp?.GetValue(hand) is bool inCardPlay && inCardPlay)
            {
                return true;
            }

            var targetManagerType = Type.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager, sts2");
            var targetManager = targetManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var isInSelection = targetManager?.GetType().GetProperty("IsInSelection", BindingFlags.Public | BindingFlags.Instance)?.GetValue(targetManager) as bool?;
            return isInSelection == true;
        }
        catch
        {
            return false;
        }
    }

    private void TryRefreshCurrentRoomUiForActivePlayer()
    {
        try
        {
            var root = GetTree()?.Root;
            if (root == null)
            {
                return;
            }

            var eventRoom = FindFirstNodeByTypeName(root, "NEventRoom");
            if (eventRoom != null)
            {
                RebindEventRoomToLocalEvent(eventRoom);
            }

            var merchantRoom = FindFirstNodeByTypeName(root, "NMerchantRoom");
            if (merchantRoom != null)
            {
                RebuildMerchantRoomForActivePlayer();
            }

            var restSiteRoom = FindFirstNodeByTypeName(root, "NRestSiteRoom");
            if (restSiteRoom != null)
            {
                RebuildRestSiteRoomForActivePlayer();
            }

            var treasureRoom = FindFirstNodeByTypeName(root, "NTreasureRoom");
            if (treasureRoom != null)
            {
                RefreshTreasureRoomForActivePlayer(treasureRoom);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] refresh room ui failed: {ex.Message}");
        }
    }

    private static Node? FindFirstNodeByTypeName(Node root, string typeName)
    {
        var stack = new System.Collections.Generic.Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (string.Equals(n.GetType().Name, typeName, StringComparison.Ordinal))
            {
                return n;
            }

            foreach (Node child in n.GetChildren())
            {
                stack.Push(child);
            }
        }

        return null;
    }

    private void RebindEventRoomToLocalEvent(Node eventRoomNode)
    {
        try
        {
            var eventRoomType = eventRoomNode.GetType();
            var eventField = eventRoomType.GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
            if (eventField == null)
            {
                return;
            }

            object? oldEvent = eventField.GetValue(eventRoomNode);
            if (oldEvent == null)
            {
                return;
            }

            var runManagerType = Type.GetType("MegaCrit.Sts2.Core.Runs.RunManager, sts2");
            var runManager = runManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var eventSync = runManager?.GetType().GetProperty("EventSynchronizer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(runManager);
            var getLocalEvent = eventSync?.GetType().GetMethod("GetLocalEvent", BindingFlags.Public | BindingFlags.Instance);
            object? newEvent = getLocalEvent?.Invoke(eventSync, null);
            if (newEvent == null || ReferenceEquals(newEvent, oldEvent))
            {
                return;
            }

            var stateChangedEvent = oldEvent.GetType().GetEvent("StateChanged", BindingFlags.Public | BindingFlags.Instance);
            var enteringCombatEvent = oldEvent.GetType().GetEvent("EnteringEventCombat", BindingFlags.Public | BindingFlags.Instance);
            var refreshMethod = eventRoomType.GetMethod("RefreshEventState", BindingFlags.NonPublic | BindingFlags.Instance);
            var enteringMethod = eventRoomType.GetMethod("OnEnteringEventCombat", BindingFlags.NonPublic | BindingFlags.Instance);

            if (stateChangedEvent != null && refreshMethod != null)
            {
                var handler = Delegate.CreateDelegate(stateChangedEvent.EventHandlerType!, eventRoomNode, refreshMethod, false);
                if (handler != null)
                {
                    stateChangedEvent.RemoveEventHandler(oldEvent, handler);
                }
            }

            if (enteringCombatEvent != null && enteringMethod != null)
            {
                var handler = Delegate.CreateDelegate(enteringCombatEvent.EventHandlerType!, eventRoomNode, enteringMethod, false);
                if (handler != null)
                {
                    enteringCombatEvent.RemoveEventHandler(oldEvent, handler);
                }
            }

            eventField.SetValue(eventRoomNode, newEvent);

            if (stateChangedEvent != null && refreshMethod != null)
            {
                var handler = Delegate.CreateDelegate(stateChangedEvent.EventHandlerType!, eventRoomNode, refreshMethod, false);
                if (handler != null)
                {
                    stateChangedEvent.AddEventHandler(newEvent, handler);
                }
            }

            if (enteringCombatEvent != null && enteringMethod != null)
            {
                var handler = Delegate.CreateDelegate(enteringCombatEvent.EventHandlerType!, eventRoomNode, enteringMethod, false);
                if (handler != null)
                {
                    enteringCombatEvent.AddEventHandler(newEvent, handler);
                }
            }

            refreshMethod?.Invoke(eventRoomNode, new[] { newEvent });
            SingleDog.MainFile.Logger.Info("[MapSwitch] event room rebound to current local event.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] event room rebind failed: {ex.Message}");
        }
    }

    private void RebuildMerchantRoomForActivePlayer()
    {
        try
        {
            if (NRun.Instance?.MerchantRoom is not NMerchantRoom currentRoom)
            {
                return;
            }

            var room = currentRoom.Room;
            var players = room?.Inventory?.Player?.RunState?.Players;
            if (room == null || players == null)
            {
                return;
            }

            bool reopenInventory = currentRoom.Inventory?.IsOpen == true;
            var activePlayer = ResolveActiveRunPlayer(players);
            if (activePlayer == null)
            {
                return;
            }

            LocalContext.NetId = activePlayer.NetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activePlayer.NetId);

            CacheCurrentMerchantInventory(room);

            if (!_merchantInventoryByPlayer.TryGetValue(activePlayer.NetId, out MerchantInventory? rebuiltInventory))
            {
                rebuiltInventory = MerchantInventory.CreateForNormalMerchant(activePlayer);
                _merchantInventoryByPlayer[activePlayer.NetId] = rebuiltInventory;
            }

            PropertyInfo? inventoryProperty = room.GetType().GetProperty("Inventory", BindingFlags.Public | BindingFlags.Instance);
            inventoryProperty?.SetValue(room, rebuiltInventory);

            NMerchantRoom? rebuiltRoom = NMerchantRoom.Create(room, players);
            if (rebuiltRoom == null)
            {
                return;
            }

            NRun.Instance.SetCurrentRoom(rebuiltRoom);
            if (reopenInventory)
            {
                rebuiltRoom.CallDeferred(nameof(NMerchantRoom.OpenInventory));
            }

            SingleDog.MainFile.Logger.Info("[MapSwitch] merchant room rebuilt for active squad character.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] merchant room rebuild failed: {ex.Message}");
        }
    }

    private void RebuildRestSiteRoomForActivePlayer()
    {
        try
        {
            if (NRun.Instance?.RestSiteRoom is not NRestSiteRoom currentRoom)
            {
                return;
            }

            var room = currentRoom.GetType().GetField("_room", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(currentRoom) as RestSiteRoom;
            var runState = currentRoom.GetType().GetField("_runState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(currentRoom) as IRunState;
            var players = runState?.Players;
            if (room == null || players == null)
            {
                return;
            }

            var activePlayer = ResolveActiveRunPlayer(players);
            if (activePlayer == null)
            {
                return;
            }

            LocalContext.NetId = activePlayer.NetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activePlayer.NetId);

            NRestSiteRoom? rebuiltRoom = NRestSiteRoom.Create(room, runState);
            if (rebuiltRoom == null)
            {
                return;
            }

            NRun.Instance.SetCurrentRoom(rebuiltRoom);
            SingleDog.MainFile.Logger.Info("[MapSwitch] rest site room rebuilt for active squad character.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] rest site room rebuild failed: {ex.Message}");
        }
    }

    private static Player? ResolveActiveRunPlayer(System.Collections.Generic.IReadOnlyList<Player> players)
    {
        var activeSlot = SquadController.Instance.ActiveCharacter;
        if (activeSlot == null)
        {
            return null;
        }

        ulong targetNetId = activeSlot.RuntimeNetId;
        if (targetNetId == 0 && activeSlot.PlayerInstance is Player boundPlayer)
        {
            targetNetId = boundPlayer.NetId;
        }

        if (targetNetId != 0)
        {
            foreach (var player in players)
            {
                if (player.NetId == targetNetId)
                {
                    return player;
                }
            }
        }

        return LocalContext.GetMe(players);
    }

    private static void CacheCurrentMerchantInventory(MerchantRoom room)
    {
        MerchantInventory? inventory = room.Inventory;
        if (inventory?.Player == null)
        {
            return;
        }

        _merchantInventoryByPlayer[inventory.Player.NetId] = inventory;
    }

    private void RefreshTreasureRoomForActivePlayer(Node treasureRoomNode)
    {
        try
        {
            var runState = treasureRoomNode.GetType().GetField("_runState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(treasureRoomNode) as IRunState;
            if (runState == null)
            {
                return;
            }

            Player? activePlayer = ResolveActiveRunPlayer(runState.Players);
            if (activePlayer == null)
            {
                return;
            }

            LocalContext.NetId = activePlayer.NetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activePlayer.NetId);

            object? relicCollection = treasureRoomNode.GetType().GetField("_relicCollection", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(treasureRoomNode);
            if (relicCollection == null)
            {
                return;
            }

            bool isRelicCollectionOpen = treasureRoomNode.GetType().GetField("_isRelicCollectionOpen", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(treasureRoomNode) as bool? == true;
            if (!isRelicCollectionOpen)
            {
                return;
            }

            relicCollection.GetType().GetMethod("InitializeRelics", BindingFlags.Public | BindingFlags.Instance)?.Invoke(relicCollection, null);

            var activeScreenContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext.ActiveScreenContext", logFailures: false)
                ?? ReflectionHelper.FindType("MegaCrit.Sts2.Core.ScreenState.ActiveScreenContext", logFailures: false);
            var activeScreenContext = activeScreenContextType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            activeScreenContext?.GetType().GetMethod("Update", BindingFlags.Public | BindingFlags.Instance)?.Invoke(activeScreenContext, null);

            SingleDog.MainFile.Logger.Info($"[MapSwitch] treasure room vote view refreshed for slot={SquadController.Instance.ActiveCharacterIndex}");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] treasure room refresh failed: {ex.Message}");
        }
    }
}

