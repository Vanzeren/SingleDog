using Godot;
using SingleDog.Controllers;
using SingleDog.Policies;
using SingleDog.Services;
using SingleDog.Util;
using System;
using System.Reflection;

namespace SingleDog.Services;

internal static class MapSwitchContextService
{
    public static bool IsSwitchContextActive(Node owner)
    {
        return IsCombatSceneActive(owner) || IsSwitchableScreenActive(owner);
    }

    public static bool CanSwitchInCurrentContext(Node owner)
    {
        if (!IsCombatSceneActive(owner))
        {
            return true;
        }

        return CharacterSwitchPolicy.CanSwitchInCombatContext(IsCardPlayInProgress(owner));
    }

    public static bool IsCombatSceneActive(Node owner)
    {
        if (IsRewardsOverlayActive())
        {
            return false;
        }

        bool? inProgress = TryGetCombatInProgress();
        if (inProgress.HasValue)
        {
            return inProgress.Value;
        }

        try
        {
            var root = owner.GetTree()?.Root;
            if (root == null)
            {
                return SquadController.Instance.IsInCombat;
            }

            var stack = new System.Collections.Generic.Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                string typeName = node.GetType().Name;
                if ((typeName.Contains("CombatRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("CombatScreen", StringComparison.OrdinalIgnoreCase))
                    && node.IsInsideTree())
                {
                    return true;
                }

                foreach (Node child in node.GetChildren())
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

    public static bool IsRewardsOverlayActive()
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

    public static bool IsCardPlayInProgress(Node owner)
    {
        try
        {
            var root = owner.GetTree()?.Root;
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

    public static Node? FindFirstNodeByTypeName(Node root, string typeName)
    {
        var stack = new System.Collections.Generic.Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (string.Equals(node.GetType().Name, typeName, StringComparison.Ordinal))
            {
                return node;
            }

            foreach (Node child in node.GetChildren())
            {
                stack.Push(child);
            }
        }

        return null;
    }

    private static bool? TryGetCombatInProgress()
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

    private static bool IsMapScreenActive(Node owner)
    {
        try
        {
            var root = owner.GetTree()?.Root;
            if (root == null)
            {
                return false;
            }

            var stack = new System.Collections.Generic.Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                var type = node.GetType();
                string typeName = type.Name;
                if (typeName.Contains("MapScreen", StringComparison.OrdinalIgnoreCase)
                    || typeName.Equals("NMapScreen", StringComparison.OrdinalIgnoreCase))
                {
                    var isOpenProp = type.GetProperty("IsOpen", BindingFlags.Public | BindingFlags.Instance);
                    if (isOpenProp?.GetValue(node) is bool isOpen)
                    {
                        if (isOpen)
                        {
                            return true;
                        }
                    }
                    else
                    {
                        return node.IsInsideTree();
                    }
                }

                foreach (Node child in node.GetChildren())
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

    private static bool IsSwitchableScreenActive(Node owner)
    {
        if (IsMapScreenActive(owner))
        {
            return true;
        }

        try
        {
            var root = owner.GetTree()?.Root;
            if (root == null)
            {
                return false;
            }

            var stack = new System.Collections.Generic.Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                string typeName = node.GetType().Name;
                if ((typeName.Contains("EventRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("MerchantRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("RewardsScreen", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("TreasureRoom", StringComparison.OrdinalIgnoreCase)
                    || typeName.Contains("RestSite", StringComparison.OrdinalIgnoreCase))
                    && node.IsInsideTree())
                {
                    return true;
                }

                foreach (Node child in node.GetChildren())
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
}
