using Godot;
using SingleDog.Controllers;

namespace SingleDog.UI;

/// <summary>
/// 单人军团模式入口
/// </summary>
public partial class SoloSquadModeEntry : Control
{
    private Button? _modeButton;
    private CharacterSelectionPanel? _configWindow;

    public override void _Ready()
    {
        _modeButton = new Button
        {
            Text = "Singledog",
            CustomMinimumSize = new Vector2(300, 60),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter
        };

        _modeButton.Pressed += OnModeButtonPressed;
        AddChild(_modeButton);

        SingleDog.MainFile.Logger.Info("Solo squad mode entry created.");
    }

    private void OnModeButtonPressed()
    {
        SingleDog.MainFile.Logger.Info("Open solo squad configuration panel.");
        ShowConfigPanel();
    }

    private void ShowConfigPanel()
    {
        // CharacterSelectionPanel 本身是 Window，避免 Window 套 Window 造成双层方框
        _configWindow = new CharacterSelectionPanel();
        GetTree().Root.AddChild(_configWindow);

        _configWindow.CloseRequested += () =>
        {
            _configWindow.QueueFree();
            _configWindow = null;
        };

        _configWindow.Show();
        _configWindow.PopupCentered(_configWindow.Size);
    }

    /// <summary>
    /// 尝试将入口按钮注入到单人菜单
    /// </summary>
    public static void TryInjectIntoSingleplayerMenu(Node rootNode)
    {
        SingleDog.MainFile.Logger.Info("Try inject solo squad mode entry...");

        var submenuStack = rootNode.GetNodeOrNull<Control>("MainMenu/SubmenuStack");
        if (submenuStack == null)
        {
            SingleDog.MainFile.Logger.Warn("SubmenuStack not found, skip injection.");
            return;
        }

        submenuStack.ChildEnteredTree += child =>
        {
            if (child.Name.ToString().Contains("Singleplayer"))
            {
                SingleDog.MainFile.Logger.Info("Detected singleplayer submenu, injecting entry.");
                InjectButton(child);
            }
        };
    }

    private static void InjectButton(Node singleplayerMenu)
    {
        var buttonContainer = singleplayerMenu.GetNodeOrNull<Control>("ButtonContainer") ?? singleplayerMenu as Control;
        if (buttonContainer == null)
        {
            SingleDog.MainFile.Logger.Error("Cannot find button container.");
            return;
        }

        if (buttonContainer.HasNode("SoloSquadModeEntry"))
        {
            return;
        }

        var entry = new SoloSquadModeEntry
        {
            Name = "SoloSquadModeEntry"
        };

        buttonContainer.AddChild(entry);
        SingleDog.MainFile.Logger.Info("Solo squad mode entry injected.");
    }
}

