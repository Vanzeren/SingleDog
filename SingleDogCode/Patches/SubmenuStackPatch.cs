using HarmonyLib;
using SingleDog.Controllers;
using SingleDog.UI;
using SingleDog.Util;
using System;
using System.Reflection;
using Godot;

namespace SingleDog.Patches;

/// <summary>
/// Patch NSubmenuStack.Push and inject solo squad button into singleplayer-related screens.
/// </summary>
[HarmonyPatch]
public static class SubmenuStackPatch
{
    private static readonly System.Collections.Generic.HashSet<ulong> _injectedInstances = new();
    private static bool _targetMethodCalled;
    private const string MapSwitchControllerNodeName = "SingleDog_MapSwitchController";

    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        try
        {
            SingleDog.MainFile.Logger.Info("=== SubmenuStackPatch.TargetMethod called ===");
            _targetMethodCalled = true;

            var type = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NSubmenuStack")
                       ?? ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenuSubmenuStack");

            if (type == null)
            {
                SingleDog.MainFile.Logger.Error("Cannot find submenu stack type.");
                return null;
            }

            var method = type.GetMethod("Push", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
            {
                SingleDog.MainFile.Logger.Warn("Push method not found.");
                return null;
            }

            SingleDog.MainFile.Logger.Info($"Target method: {method.DeclaringType?.Name}.{method.Name}");
            return method;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"TargetMethod failed: {ex}");
            return null;
        }
    }

    [HarmonyPostfix]
    public static void Postfix(object __instance, Node screen)
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"=== Postfix called, targetMethodCalled={_targetMethodCalled} ===");

            if (screen == null)
            {
                SingleDog.MainFile.Logger.Warn("Postfix: screen is null.");
                return;
            }

            var typeName = screen.GetType().Name;
            var fullName = screen.GetType().FullName;

            SingleDog.MainFile.Logger.Info("=== NSubmenuStack.Push called ===");
            SingleDog.MainFile.Logger.Info($"  Screen name: {screen.Name}");
            SingleDog.MainFile.Logger.Info($"  Type name: {typeName}");
            SingleDog.MainFile.Logger.Info($"  Full type: {fullName}");

            EnsureMapSwitchController(screen);

            var isTargetScreen = typeName.Contains("Singleplayer", StringComparison.OrdinalIgnoreCase)
                                 || typeName == "NSingleplayerSubmenu";

            SingleDog.MainFile.Logger.Info($"  Is target screen: {isTargetScreen}");

            if (isTargetScreen)
            {
                SingleDog.MainFile.Logger.Info("Detected target screen, preparing to inject button.");
                InjectButton(screen);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"Postfix failed: {ex}");
        }
    }

    private static void EnsureMapSwitchController(Node screen)
    {
        try
        {
            var root = screen.GetTree()?.Root;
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
            SingleDog.MainFile.Logger.Info("[MapSwitch] controller attached from SubmenuStackPatch.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[MapSwitch] attach failed: {ex}");
        }
    }

    private static void InjectButton(Node submenuNode)
    {
        var instanceId = submenuNode.GetInstanceId();

        if (_injectedInstances.Contains(instanceId))
        {
            SingleDog.MainFile.Logger.Info($"Instance {instanceId} already injected, skip.");
            return;
        }

        try
        {
            SingleDog.MainFile.Logger.Info($"=== Begin inject button into {submenuNode.Name} (instanceId: {instanceId}) ===");

            if (submenuNode.HasNode("SoloSquadButton"))
            {
                SingleDog.MainFile.Logger.Info("Button already exists.");
                _injectedInstances.Add(instanceId);
                return;
            }

            var timer = new Godot.Timer
            {
                WaitTime = 0.1f,
                OneShot = true
            };

            submenuNode.AddChild(timer);
            timer.Timeout += () =>
            {
                PerformInject(submenuNode, instanceId);
                timer.QueueFree();
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"InjectButton failed: {ex}");
        }
    }

    private static void PerformInject(Node submenuNode, ulong instanceId)
    {
        try
        {
            SingleDog.MainFile.Logger.Info($"Perform inject (instanceId: {instanceId})");

            if (_injectedInstances.Contains(instanceId))
            {
                SingleDog.MainFile.Logger.Info("Already handled while injecting, skip.");
                return;
            }

            if (submenuNode.HasNode("SoloSquadButton"))
            {
                SingleDog.MainFile.Logger.Info("Button already exists.");
                _injectedInstances.Add(instanceId);
                return;
            }

            var container = FindButtonContainer(submenuNode);
            if (container == null)
            {
                SingleDog.MainFile.Logger.Error("Cannot find button container.");
                return;
            }

            SingleDog.MainFile.Logger.Info($"Container found: {container.Name} ({container.GetType().Name})");

            var buttonHost = new MarginContainer
            {
                Name = "SoloSquadButtonHost",
                SizeFlagsHorizontal = Control.SizeFlags.Fill
            };
            buttonHost.AddThemeConstantOverride("margin_top", 18);

            var centerContainer = new CenterContainer
            {
                Name = "SoloSquadButtonCenter",
                SizeFlagsHorizontal = Control.SizeFlags.Fill
            };
            buttonHost.AddChild(centerContainer);

            var button = new Button
            {
                Name = "SoloSquadButton",
                Text = "SingleDog",
                CustomMinimumSize = new Vector2(500, 80),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
            };

            button.AddThemeFontSizeOverride("font_size", 28);
            button.Pressed += () =>
            {
                SingleDog.MainFile.Logger.Info("=== Solo squad mode button clicked ===");
                ShowConfigWindow(submenuNode);
            };

            centerContainer.AddChild(button);
            container.AddChild(buttonHost);
            _injectedInstances.Add(instanceId);

            SingleDog.MainFile.Logger.Info($"=== Button injected into {container.Name} ===");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"PerformInject failed: {ex}");
        }
    }

    private static Control? FindButtonContainer(Node node)
    {
        SingleDog.MainFile.Logger.Info($"Find button container, children of {node.Name}:");
        foreach (Node child in node.GetChildren())
        {
            SingleDog.MainFile.Logger.Info($"  - {child.Name} ({child.GetType().Name})");
        }

        string[] paths =
        {
            "VBoxContainer",
            "ButtonContainer",
            "MarginContainer/VBoxContainer",
            "CenterContainer/VBoxContainer",
            "Buttons",
            "Content/Buttons"
        };

        foreach (var path in paths)
        {
            var container = node.GetNodeOrNull<Control>(path);
            if (container != null)
            {
                SingleDog.MainFile.Logger.Info($"Container path found: {path}");
                return container;
            }
        }

        foreach (Node child in node.GetChildren())
        {
            if (child is VBoxContainer vbox)
            {
                SingleDog.MainFile.Logger.Info($"Found VBoxContainer: {child.Name}");
                return vbox;
            }

            foreach (Node grandchild in child.GetChildren())
            {
                if (grandchild is VBoxContainer innerVbox)
                {
                    SingleDog.MainFile.Logger.Info($"Found nested VBoxContainer: {grandchild.Name}");
                    return innerVbox;
                }
            }
        }

        if (node is Control control)
        {
            SingleDog.MainFile.Logger.Info("Use submenu node itself as container.");
            return control;
        }

        return null;
    }

    private static void ShowConfigWindow(Node parentNode)
    {
        try
        {
            var root = parentNode.GetTree()?.Root;
            if (root == null)
            {
                SingleDog.MainFile.Logger.Error("Cannot get scene root.");
                return;
            }

            var panel = new CharacterSelectionPanel();
            root.AddChild(panel);

            panel.CloseRequested += () => panel.QueueFree();
            panel.Show();
            panel.PopupCentered(panel.Size);

            SingleDog.MainFile.Logger.Info("Config window shown.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"ShowConfigWindow failed: {ex}");
        }
    }
}
