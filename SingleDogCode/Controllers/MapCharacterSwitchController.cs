using Godot;
using System;
using System.Reflection;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Services;
using SingleDog.Util;

namespace SingleDog.Controllers;

public partial class MapCharacterSwitchController : Node
{
    private bool _tabConsumed;
    private ulong _lastSwitchAtMs;
    private int _pendingSwitchSteps;


    public static MapCharacterSwitchController? Instance { get; private set; }

    public override void _Ready()
    {
        Instance = this;
        SetProcessUnhandledInput(true);
        SetProcess(true);
        SingleDog.MainFile.Logger.Info("[MapSwitch] controller ready. Tab/L3 switching active.");
    }

    public override void _ExitTree()
    {
        Instance = null;
    }

    /// <summary>
    /// 通过手柄 L3 触发切换（供 ControllerInputPatch 调用）
    /// </summary>
    public static void TriggerSwitchFromController()
    {
        if (Instance == null)
        {
            SingleDog.MainFile.Logger.Warn("[MapSwitch] Instance is null, cannot trigger switch from controller");
            return;
        }

        Instance.TrySwitchOrQueue(false, fromKeyPress: true);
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

        // 键盘 Tab 键检测
        bool tabDown = Input.IsKeyPressed(Key.Tab);
        if (tabDown && !_tabConsumed)
        {
            _tabConsumed = true;
            TrySwitchOrQueue(Input.IsKeyPressed(Key.Shift));
        }
        else if (!tabDown)
        {
            _tabConsumed = false;
        }

    }

    // 手柄 L3 检测由 ControllerInputPatch 处理

    private void TrySwitchOrQueue(bool backward, bool fromKeyPress = false)
    {
        if (SquadController.Instance.SquadMembers.Count <= 1)
        {
            return;
        }

        SingleDog.MainFile.Logger.Info($"[MapSwitch] switch request: backward={backward}, key={fromKeyPress}, combat={MapSwitchContextService.IsCombatSceneActive(this)}, rewards={MapSwitchContextService.IsRewardsOverlayActive()}, ctx={MapSwitchContextService.IsSwitchContextActive(this)}");
        if (!MapSwitchContextService.CanSwitchInCurrentContext(this))
        {
            SingleDog.MainFile.Logger.Info("[MapSwitch] switch request ignored: current combat state is not safe for switching.");
            return;
        }

        PerformImmediateSwitch(backward, fromKeyPress);
    }

    private void PerformImmediateSwitch(bool backward, bool fromKeyPress = false)
    {
        if (SquadController.Instance.SquadMembers.Count <= 1 || !MapSwitchContextService.IsSwitchContextActive(this))
        {
            return;
        }

        if (MapSwitchContextService.IsCombatSceneActive(this) && MapSwitchContextService.IsCardPlayInProgress(this))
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

        bool switched = MapSwitchContextService.IsCombatSceneActive(this)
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
            string context = MapSwitchContextService.IsCombatSceneActive(this) ? "combat" : "room";
            SingleDog.MainFile.Logger.Info($"[MapSwitch] switched in {context} context, slot={SquadController.Instance.ActiveCharacterIndex}");
            RoomRefreshCoordinatorService.RefreshForActivePlayer(this);
        }
    }

    private void ApplyPendingSwitchesIfPossible()
    {
        if (_pendingSwitchSteps == 0 || !MapSwitchContextService.IsSwitchContextActive(this))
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
}
