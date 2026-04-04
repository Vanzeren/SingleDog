using System.Collections.Generic;

namespace SingleDog.Data;

/// <summary>
/// 角色槽位数据 - 存储单个角色的完整状态
/// </summary>
public class CharacterSlot
{
    /// <summary>
    /// 角色唯一标识
    /// </summary>
    public int SlotIndex { get; set; }

    /// <summary>
    /// 角色职业 (Ironclad, Silent, Defect, Regent, Necrobinder)
    /// </summary>
    public string CharacterClass { get; set; } = "Ironclad";

    /// <summary>
    /// 角色显示名称
    /// </summary>
    public string DisplayName { get; set; } = "";

    /// <summary>
    /// 当前生命值
    /// </summary>
    public int CurrentHealth { get; set; } = 80;

    /// <summary>
    /// 最大生命值
    /// </summary>
    public int MaxHealth { get; set; } = 80;

    /// <summary>
    /// 当前能量
    /// </summary>
    public int CurrentEnergy { get; set; } = 3;

    /// <summary>
    /// 最大能量
    /// </summary>
    public int MaxEnergy { get; set; } = 3;

    /// <summary>
    /// 角色是否存活
    /// </summary>
    public bool IsAlive => CurrentHealth > 0;

    /// <summary>
    /// 角色是否在本场战斗中已确认结束回合
    /// </summary>
    public bool HasEndedTurn { get; set; } = false;
    
    /// <summary>
    /// 控制模式 (Manual, Assist, Agent)
    /// </summary>
    public ControlMode ControlMode { get; set; } = ControlMode.Manual;

    /// <summary>
    /// 当前手牌列表 (存储卡牌ID或引用)
    /// </summary>
    public List<string> HandCards { get; set; } = new();

    /// <summary>
    /// 抽牌堆
    /// </summary>
    public List<string> DrawPile { get; set; } = new();

    /// <summary>
    /// 弃牌堆
    /// </summary>
    public List<string> DiscardPile { get; set; } = new();

    /// <summary>
    /// 遗物列表
    /// </summary>
    public List<string> Relics { get; set; } = new();

    /// <summary>
    /// 药水列表
    /// </summary>
    public List<string> Potions { get; set; } = new();

    /// <summary>
    /// 状态效果 (虚弱、易伤等)
    /// </summary>
    public Dictionary<string, int> StatusEffects { get; set; } = new();

    /// <summary>
    /// 对 StS2 Player 实例的引用 (运行时填充)
    /// </summary>
    public object? PlayerInstance { get; set; }

    /// <summary>
    /// Runtime multiplayer net id for this slot.
    /// </summary>
    public ulong RuntimeNetId { get; set; }

    /// <summary>
    /// 重置角色回合状态 (每回合开始时调用)
    /// </summary>
    public void ResetTurnState()
    {
        CurrentEnergy = MaxEnergy;
        HasEndedTurn = false;
    }

    /// <summary>
    /// 初始化角色 (战斗开始时)
    /// </summary>
    public void Initialize(string characterClass, int maxHealth, int maxEnergy)
    {
        CharacterClass = characterClass;
        MaxHealth = maxHealth;
        CurrentHealth = maxHealth;
        MaxEnergy = maxEnergy;
        CurrentEnergy = maxEnergy;
        DisplayName = $"{characterClass}-{SlotIndex + 1}";

        // 清空战斗相关数据
        HandCards.Clear();
        DrawPile.Clear();
        DiscardPile.Clear();
        StatusEffects.Clear();
        HasEndedTurn = false;
    }
}

/// <summary>
/// 控制模式枚举
/// </summary>
public enum ControlMode
{
    /// <summary>
    /// 手动控制 - 玩家完全操作
    /// </summary>
    Manual

    // Note: Assist and Agent modes are temporarily disabled in UI
    // /// <summary>
    // /// 协助模式 - AI提供建议，玩家决定
    // /// </summary>
    // Assist,
    //
    // /// <summary>
    // /// AI托管 - AI自动控制
    // /// </summary>
    // Agent
}
