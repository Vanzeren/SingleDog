using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;

namespace SingleDog.Util;

/// <summary>
/// 反射辅助工具类 - 用于访问 StS2 的私有/内部成员
/// 支持跨程序集类型查找
/// </summary>
public static class ReflectionHelper
{
    /// <summary>
    /// 获取字段值
    /// </summary>
    public static T? GetFieldValue<T>(object obj, string fieldName)
    {
        var field = obj.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        return field != null ? (T?)field.GetValue(obj) : default;
    }

    /// <summary>
    /// 设置字段值
    /// </summary>
    public static void SetFieldValue(object obj, string fieldName, object value)
    {
        var field = obj.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        field?.SetValue(obj, value);
    }

    /// <summary>
    /// 获取静态字段值
    /// </summary>
    public static T? GetStaticFieldValue<T>(Type type, string fieldName)
    {
        var field = type.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        return field != null ? (T?)field.GetValue(null) : default;
    }

    /// <summary>
    /// 调用方法
    /// </summary>
    public static T? InvokeMethod<T>(object obj, string methodName, params object[] args)
    {
        var method = obj.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        return method != null ? (T?)method.Invoke(obj, args) : default;
    }

    /// <summary>
    /// 调用方法 (无返回值)
    /// </summary>
    public static void InvokeMethod(object obj, string methodName, params object[] args)
    {
        var method = obj.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        method?.Invoke(obj, args);
    }

    /// <summary>
    /// 通过反射获取属性值
    /// </summary>
    public static T? GetPropertyValue<T>(object obj, string propertyName)
    {
        var property = obj.GetType().GetProperty(propertyName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        return property != null ? (T?)property.GetValue(obj) : default;
    }

    /// <summary>
    /// 获取类型 (遍历所有加载的程序集)
    ///
    /// 注意：对于嵌套类型，需要使用 '+' 号代替 '.'
    /// 例如：Namespace.OuterClass+NestedClass
    /// </summary>
    /// <param name="typeName">类型全名</param>
    /// <param name="logFailures">是否在失败时打印日志</param>
    /// <returns>找到的类型，如果未找到则返回 null</returns>
    public static Type? FindType(string typeName, bool logFailures = true)
    {
        // 1. 首先尝试在当前 AppDomain 的所有程序集中查找
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        foreach (var assembly in assemblies)
        {
            try
            {
                // 跳过动态生成的程序集（可能没有 Location）
                if (assembly.IsDynamic)
                    continue;

                var type = assembly.GetType(typeName, throwOnError: false, ignoreCase: false);
                if (type != null)
                {
                    return type;
                }
            }
            catch (Exception ex)
            {
                // 忽略个别程序集查询失败的错误
                GD.PrintErr($"[ReflectionHelper] 查询程序集 {assembly.GetName().Name} 时出错: {ex.Message}");
            }
        }

        // 2. 如果没找到，且需要日志，打印所有已加载的程序集以便排查
        if (logFailures)
        {
            PrintLoadedAssemblies(typeName);
        }

        return null;
    }

    /// <summary>
    /// 获取类型（指定程序集名称）
    /// </summary>
    /// <param name="typeName">类型全名</param>
    /// <param name="assemblyName">程序集名称（如 "sts2"）</param>
    /// <returns>找到的类型，如果未找到则返回 null</returns>
    public static Type? FindTypeInAssembly(string typeName, string assemblyName)
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        foreach (var assembly in assemblies)
        {
            try
            {
                if (assembly.IsDynamic)
                    continue;

                // 匹配程序集名称
                if (assembly.GetName().Name == assemblyName)
                {
                    var type = assembly.GetType(typeName, throwOnError: false, ignoreCase: false);
                    if (type != null)
                    {
                        return type;
                    }
                }
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ReflectionHelper] 查询程序集 {assembly.GetName().Name} 时出错: {ex.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// 打印所有已加载的程序集，用于调试
    /// </summary>
    private static void PrintLoadedAssemblies(string targetTypeName)
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        GD.PrintErr($"========================================");
        GD.PrintErr($"[ReflectionHelper] 无法找到类型: {targetTypeName}");
        GD.PrintErr($"当前 AppDomain 中已加载的程序集:");
        GD.PrintErr($"----------------------------------------");

        var assemblyList = new List<string>();
        foreach (var assembly in assemblies)
        {
            try
            {
                if (assembly.IsDynamic)
                {
                    assemblyList.Add($"  [Dynamic] {assembly.GetName().Name}");
                }
                else
                {
                    assemblyList.Add($"  {assembly.GetName().Name} ({assembly.Location})");
                }
            }
            catch
            {
                assemblyList.Add($"  [Error] {assembly.GetName().Name}");
            }
        }

        // 按名称排序并打印
        foreach (var info in assemblyList.OrderBy(a => a))
        {
            GD.PrintErr(info);
        }

        GD.PrintErr($"----------------------------------------");
        GD.PrintErr($"提示: 如果目标 DLL 不在列表中，说明它尚未加载");
        GD.PrintErr($"提示: 对于嵌套类型，请使用 '+' 号代替 '.' 例如: Namespace.Class+Nested");
        GD.PrintErr($"========================================");
    }

    /// <summary>
    /// 查找包含指定方法的类型
    /// </summary>
    public static Type? FindTypeWithMethod(string methodName)
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        foreach (var assembly in assemblies)
        {
            try
            {
                if (assembly.IsDynamic)
                    continue;

                foreach (var type in assembly.GetTypes())
                {
                    if (type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static) != null)
                    {
                        return type;
                    }
                }
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ReflectionHelper] 在程序集 {assembly.GetName().Name} 中查找方法 {methodName} 时出错: {ex.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// 获取所有继承自指定基类的类型
    /// </summary>
    /// <param name="baseType">基类类型</param>
    /// <param name="assemblyName">可选：限制在指定程序集中查找</param>
    /// <returns>继承自基类的所有类型列表</returns>
    public static List<Type> GetDerivedTypes(Type baseType, string? assemblyName = null)
    {
        var result = new List<Type>();
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        foreach (var assembly in assemblies)
        {
            try
            {
                if (assembly.IsDynamic)
                    continue;

                // 如果指定了程序集名称，则过滤
                if (assemblyName != null && assembly.GetName().Name != assemblyName)
                    continue;

                var types = assembly.GetTypes()
                    .Where(t => t != baseType && baseType.IsAssignableFrom(t) && !t.IsAbstract);

                result.AddRange(types);
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ReflectionHelper] 在程序集 {assembly.GetName().Name} 中获取派生类型时出错: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// 尝试使用 Activator 创建实例
    /// </summary>
    /// <param name="typeName">类型全名</param>
    /// <param name="args">构造函数参数</param>
    /// <returns>创建的实例，失败返回 null</returns>
    public static object? CreateInstance(string typeName, params object[] args)
    {
        var type = FindType(typeName);
        if (type == null)
        {
            GD.PrintErr($"[ReflectionHelper] 无法创建实例，类型未找到: {typeName}");
            return null;
        }

        try
        {
            return Activator.CreateInstance(type, args);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ReflectionHelper] 创建类型 {typeName} 实例失败: {ex}");
            return null;
        }
    }

    /// <summary>
    /// 尝试使用 Activator 创建实例（指定程序集）
    /// </summary>
    /// <param name="typeName">类型全名</param>
    /// <param name="assemblyName">程序集名称</param>
    /// <param name="args">构造函数参数</param>
    /// <returns>创建的实例，失败返回 null</returns>
    public static object? CreateInstanceInAssembly(string typeName, string assemblyName, params object[] args)
    {
        var type = FindTypeInAssembly(typeName, assemblyName);
        if (type == null)
        {
            GD.PrintErr($"[ReflectionHelper] 无法创建实例，类型未找到: {typeName} in {assemblyName}");
            return null;
        }

        try
        {
            return Activator.CreateInstance(type, args);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ReflectionHelper] 创建类型 {typeName} 实例失败: {ex}");
            return null;
        }
    }
}
