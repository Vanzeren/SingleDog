using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using SingleDog.Controllers;
using SingleDog.UI;

namespace SingleDog.Patches;

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class MainMenuSoloSquadPatch
{
    private const string ButtonName = "SoloSquadButton";
    private const string ButtonLabel = "SingleDog";
    private const string MapSwitchControllerNodeName = "SingleDog_MapSwitchController";

    private static readonly MethodInfo FocusedHandler =
        AccessTools.Method(typeof(NMainMenu), "MainMenuButtonFocused")!;

    private static readonly MethodInfo UnfocusedHandler =
        AccessTools.Method(typeof(NMainMenu), "MainMenuButtonUnfocused")!;

    private static readonly FieldInfo LocStringField =
        AccessTools.Field(typeof(NMainMenuTextButton), "_locString")!;

    private static readonly FieldInfo LastHitButtonField =
        AccessTools.Field(typeof(NMainMenu), "_lastHitButton")!;

    public static void Postfix(NMainMenu __instance)
    {
        try
        {
            AddSoloSquadButton(__instance);
            EnsureMapSwitchController(__instance);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] Failed to add main menu button: {ex}");
        }
    }

    /// <summary>
    /// 确保 MapSwitchController 存在于场景中，用于处理角色切换功能。
    /// </summary>
    private static void EnsureMapSwitchController(Node mainMenu)
    {
        try
        {
            var root = mainMenu.GetTree()?.Root;
            if (root == null)
            {
                return;
            }

            if (root.HasNode(MapSwitchControllerNodeName))
            {
                return;
            }

            var controller = new MapCharacterSwitchController
            {
                Name = MapSwitchControllerNodeName
            };

            root.AddChild(controller);
            SingleDog.MainFile.Logger.Info("[MapSwitch] Controller attached from MainMenuSoloSquadPatch.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[MapSwitch] Attach failed: {ex}");
        }
    }

    private static void AddSoloSquadButton(NMainMenu mainMenu)
    {
        var buttonContainer = ((Node)mainMenu).GetNode<Control>("%MainMenuTextButtons");
        if (((Node)buttonContainer).GetNodeOrNull<NMainMenuTextButton>(ButtonName) != null)
        {
            return;
        }

        // 找到参考按钮：在 Multiplayer 和 Compendium 之间插入
        var multiplayerButton = ((Node)mainMenu).GetNode<NMainMenuTextButton>("MainMenuTextButtons/MultiplayerButton");
        var compendiumButton = ((Node)mainMenu).GetNode<NMainMenuTextButton>("MainMenuTextButtons/CompendiumButton");

        // 复制 Multiplayer 按钮
        var soloButton = (NMainMenuTextButton)((Node)multiplayerButton).Duplicate(14);
        ((Node)soloButton).Name = ButtonName;
        buttonContainer.AddChild(soloButton);
        buttonContainer.MoveChild(soloButton, multiplayerButton.GetIndex(false) + 1);

        ConfigureLabel(soloButton);
        ConfigureFocus(mainMenu, multiplayerButton, soloButton, compendiumButton);
        ConnectSignals(soloButton);

        SingleDog.MainFile.Logger.Info("[SingleDog] Main menu button created.");
    }

    private static void ConfigureLabel(NMainMenuTextButton soloButton)
    {
        LocStringField.SetValue(soloButton, null);

        var labelNode = ((Node)soloButton).GetChild(0, false);
        if (labelNode is not Label label)
        {
            SingleDog.MainFile.Logger.Warn("[SingleDog] Could not relabel the button because its label node was not a Godot Label.");
            return;
        }

        label.Text = ButtonLabel;
        label.PivotOffset = label.Size * 0.5f;
    }

    private static void ConfigureFocus(
        NMainMenu mainMenu,
        NMainMenuTextButton multiplayerButton,
        NMainMenuTextButton soloButton,
        NMainMenuTextButton compendiumButton)
    {
        soloButton.FocusNeighborTop = multiplayerButton.GetPath();
        soloButton.FocusNeighborBottom = compendiumButton.GetPath();

        multiplayerButton.FocusNeighborBottom = soloButton.GetPath();
        compendiumButton.FocusNeighborTop = soloButton.GetPath();

        // 匹配焦点行为
        soloButton.Connect(
            NClickableControl.SignalName.Unfocused,
            Callable.From<NMainMenuTextButton>((button =>
            {
                UnfocusedHandler.Invoke(mainMenu, new object[] { button });
            })),
            0u);

        soloButton.Connect(
            NClickableControl.SignalName.Focused,
            Callable.From<NMainMenuTextButton>((button =>
            {
                var callable = Callable.From(() =>
                {
                    FocusedHandler.Invoke(mainMenu, new object[] { button });
                });
                callable.CallDeferred(Array.Empty<Variant>());
            })),
            0u);
    }

    private static void ConnectSignals(NMainMenuTextButton soloButton)
    {
        soloButton.Connect(
            NClickableControl.SignalName.Released,
            Callable.From<NButton>((_ => OnSoloSquadButtonPressed(soloButton))),
            0u);
    }

    private static void OnSoloSquadButtonPressed(NMainMenuTextButton soloButton)
    {
        SingleDog.MainFile.Logger.Info("[SingleDog] Main menu button clicked.");

        var buttonContainer = ((Node)soloButton).GetParent();
        var mainMenu = buttonContainer?.GetParent() as NMainMenu;
        if (mainMenu == null)
        {
            SingleDog.MainFile.Logger.Warn("[SingleDog] Could not open config because the main menu was not found.");
            return;
        }

        // 设置最后点击的按钮（用于返回焦点）
        LastHitButtonField.SetValue(mainMenu, soloButton);

        // 显示配置面板
        ShowConfigPanel(mainMenu);
    }

    private static void ShowConfigPanel(NMainMenu mainMenu)
    {
        try
        {
            var panel = new CharacterSelectionPanel();
            mainMenu.GetTree().Root.AddChild(panel);

            panel.CloseRequested += () =>
            {
                panel.QueueFree();
            };

            panel.Show();
            panel.PopupCentered(panel.Size);

            SingleDog.MainFile.Logger.Info("[SingleDog] Config panel shown.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] Failed to show config panel: {ex}");
        }
    }
}
