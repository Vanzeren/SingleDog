using HarmonyLib;
using SingleDog.Util;
using System;
using System.Reflection;
using Godot;

namespace SingleDog.Patches;

/// <summary>
/// 主菜单补丁 - 备用注入方案（如果 SubmenuStackPatch 失败）
/// 使用 [HarmonyPatch] 特性类方式
/// </summary>
[HarmonyPatch]
public static class MainMenuPatches
{
    /// <summary>
    /// 目标方法：NSingleplayerSubmenu.OnSubmenuOpened
    /// </summary>
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        try
        {
            var type = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NSingleplayerSubmenu");
            if (type == null)
            {
                SingleDog.MainFile.Logger.Warn("MainMenuPatches: 未找到 NSingleplayerSubmenu 类型");
                return null;
            }

            var method = type.GetMethod("OnSubmenuOpened",
                BindingFlags.Public |
                BindingFlags.Instance);

            if (method != null)
            {
                SingleDog.MainFile.Logger.Info($"MainMenuPatches: 找到目标方法 {type.Name}.OnSubmenuOpened");
                return method;
            }

            SingleDog.MainFile.Logger.Warn("MainMenuPatches: 未找到 OnSubmenuOpened 方法");
            return null;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"MainMenuPatches.TargetMethod 失败: {ex}");
            return null;
        }
    }

    [HarmonyPostfix]
    public static void Postfix(object __instance)
    {
        // 这个补丁现在只是备用，实际注入在 SubmenuStackPatch 中处理
        // 但可以用来验证 OnSubmenuOpened 是否被调用
        if (__instance is Node node)
        {
            SingleDog.MainFile.Logger.Info($"MainMenuPatches: OnSubmenuOpened 被调用 - {node.Name}");
        }
    }
}
