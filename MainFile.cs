using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using SingleDog.Controllers;
using SingleDog.UI;

namespace SingleDog;

[ModInitializer(nameof(Initialize))]
public partial class MainFile : Node
{
    public const string ModId = "SingleDog";
    public const string BuildStamp = "2026-04-01 22:05 combat-refresh-v7";

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } =
        new(ModId, MegaCrit.Sts2.Core.Logging.LogType.Generic);

    public static Harmony Harmony { get; private set; } = null!;

    public static MainFile? Instance { get; private set; }
    private MapCharacterSwitchController? _mapCharacterSwitchController;

    public override void _Ready()
    {
        Instance = this;
        Logger.Info($"MainFile _Ready called. Build={BuildStamp}");

        // 挂载地图阶段角色切换控制器（非战斗时处理 Tab/Shift+Tab）
        _mapCharacterSwitchController = new MapCharacterSwitchController();
        AddChild(_mapCharacterSwitchController);
    }

    public static void Initialize()
    {
        Logger.Info("======================================");
        Logger.Info("SingleDog Mod initialization start...");
        Logger.Info($"SingleDog build stamp: {BuildStamp}");
        Logger.Info("======================================");

        Harmony = new Harmony(ModId);
        Harmony.PatchAll();

        Logger.Info("SingleDog Mod initialization complete.");
        Logger.Info("======================================");
    }

    /// <summary>
    /// 显示角色选择面板
    /// </summary>
    public static void ShowCharacterSelection()
    {
        if (Instance == null)
        {
            Logger.Error("MainFile instance is null, cannot show character selection panel.");
            return;
        }

        Logger.Info("Show character selection panel...");
        CharacterSelectionPanel.ShowSelectionPanel(Instance);
    }

    /// <summary>
    /// 检查小队是否已配置
    /// </summary>
    public static bool IsSquadConfigured()
    {
        return SquadController.Instance.SquadMembers.Count > 0;
    }
}
