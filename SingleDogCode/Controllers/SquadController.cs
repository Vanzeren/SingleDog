using System;
using System.Collections.Generic;
using System.Linq;
using SingleDog.Data;
using SingleDog.Patches;
using SingleDog.Policies;
using SingleDog.Services;
using MegaCrit.Sts2.Core.Entities.Players;
using System.Reflection;

namespace SingleDog.Controllers;

/// <summary>
/// 小队总控制器 - 管理所有角色和整体游戏流程
/// </summary>
public class SquadController
{
    private static SquadController? _instance;
    public static SquadController Instance => _instance ??= new SquadController();

    /// <summary>
    /// 小队成员列表
    /// </summary>
    public List<CharacterSlot> SquadMembers { get; private set; } = new();

    /// <summary>
    /// 当前激活的角色索引
    /// </summary>
    public int ActiveCharacterIndex { get; private set; } = 0;

    /// <summary>
    /// 当前激活的角色
    /// </summary>
    public CharacterSlot? ActiveCharacter =>
        ActiveCharacterIndex >= 0 && ActiveCharacterIndex < SquadMembers.Count
            ? SquadMembers[ActiveCharacterIndex]
            : null;

    /// <summary>
    /// 是否正在战斗中
    /// </summary>
    public bool IsInCombat { get; set; } = false;

    /// <summary>
    /// 小队金币 (全队共享)
    /// </summary>
    public int Gold { get; set; } = 99;

    /// <summary>
    /// 当前地图层级/Act
    /// </summary>
    public int CurrentAct { get; set; } = 1;

    /// <summary>
    /// 事件：角色切换时触发
    /// </summary>
    public event Action<int, int>? OnCharacterSwitched;

    /// <summary>
    /// 事件：角色死亡时触发
    /// </summary>
    public event Action<int, CharacterSlot>? OnCharacterDied;

    /// <summary>
    /// 事件：小队回合结束时触发
    /// </summary>
    public event Action? OnSquadTurnEnded;

    /// <summary>
    /// 触发角色死亡事件
    /// </summary>
    public void InvokeCharacterDied(int characterIndex, CharacterSlot character)
    {
        OnCharacterDied?.Invoke(characterIndex, character);
    }

    /// <summary>
    /// 初始化小队 (游戏开始时调用)
    /// </summary>
    public void InitializeSquad(int squadSize, List<CharacterConfig> configs)
    {
        // 重置所有状态，但保持单例实例
        SquadMembers.Clear();
        ActiveCharacterIndex = 0;
        IsInCombat = false;
        Gold = 99;
        CurrentAct = 1;

        // 重置静态状态
        CombatManagerPatchesState.LastProcessedPlayerRound = -1;
        SharedCombatGoldHelper.ResetSyncState();
        int desiredActiveIndex = 0;

        for (int i = 0; i < squadSize; i++)
        {
            var config = i < configs.Count ? configs[i] : new CharacterConfig();
            if (config.IsPreferredStarter)
            {
                desiredActiveIndex = i;
            }
            var slot = new CharacterSlot
            {
                SlotIndex = i,
                CharacterClass = config.Class,
                ControlMode = config.InitialControlMode,
                RuntimeNetId = 0
            };

            // 根据职业设置初始血量
            slot.Initialize(config.Class, GetDefaultHealth(config.Class), 3);
            SquadMembers.Add(slot);
        }

        ActiveCharacterIndex = Math.Clamp(desiredActiveIndex, 0, Math.Max(0, SquadMembers.Count - 1));
        IsInCombat = false;
        foreach (var member in SquadMembers)
        {
            member.HasEndedTurn = false;
        }

        SingleDog.MainFile.Logger.Info($"小队初始化完成，成员数: {SquadMembers.Count}");
    }

    /// <summary>
    /// 获取职业默认血量
    /// </summary>
    private int GetDefaultHealth(string characterClass)
    {
        return Util.CharacterRosterHelper.GetStartingHp(characterClass);
    }

    /// <summary>
    /// 切换到指定角色
    /// </summary>
    public bool SwitchToCharacter(int index)
    {
        if (index < 0 || index >= SquadMembers.Count)
            return false;

        if (!CharacterSwitchPolicy.CanSelectCharacter(SquadMembers[index], requireCombatReady: false))
            return false;

        int oldIndex = ActiveCharacterIndex;
        ActiveCharacterIndex = index;

        SingleDog.MainFile.Logger.Info($"切换到角色 {index}: {SquadMembers[index].DisplayName}");
        OnCharacterSwitched?.Invoke(oldIndex, index);

        return true;
    }

    /// <summary>
    /// 切换到下一个存活角色
    /// </summary>
    public bool SwitchToNextAliveCharacter()
    {
        for (int i = 1; i <= SquadMembers.Count; i++)
        {
            int nextIndex = (ActiveCharacterIndex + i) % SquadMembers.Count;
            if (SquadMembers[nextIndex].IsAlive)
            {
                return SwitchToCharacter(nextIndex);
            }
        }
        return false;
    }

    public bool SwitchToNextCombatCharacter()
    {
        for (int i = 1; i <= SquadMembers.Count; i++)
        {
            int nextIndex = (ActiveCharacterIndex + i) % SquadMembers.Count;
            if (CharacterSwitchPolicy.CanSelectCharacter(SquadMembers[nextIndex], requireCombatReady: true))
            {
                return SwitchToCharacter(nextIndex);
            }
        }
        return false;
    }

    public bool SwitchToPreviousCombatCharacter()
    {
        for (int i = 1; i <= SquadMembers.Count; i++)
        {
            int prevIndex = (ActiveCharacterIndex - i + SquadMembers.Count) % SquadMembers.Count;
            if (CharacterSwitchPolicy.CanSelectCharacter(SquadMembers[prevIndex], requireCombatReady: true))
            {
                return SwitchToCharacter(prevIndex);
            }
        }

        return false;
    }

    /// <summary>
    /// 切换到上一个存活角色（用于地图界面反向切换）
    /// </summary>
    public bool SwitchToPreviousAliveCharacter()
    {
        for (int i = 1; i <= SquadMembers.Count; i++)
        {
            int prevIndex = (ActiveCharacterIndex - i + SquadMembers.Count) % SquadMembers.Count;
            if (SquadMembers[prevIndex].IsAlive)
            {
                return SwitchToCharacter(prevIndex);
            }
        }

        return false;
    }

    /// <summary>
    /// 切换角色控制模式
    /// </summary>
    public void SetControlMode(int characterIndex, ControlMode mode)
    {
        if (characterIndex < 0 || characterIndex >= SquadMembers.Count)
            return;

        var oldMode = SquadMembers[characterIndex].ControlMode;
        SquadMembers[characterIndex].ControlMode = mode;

        SingleDog.MainFile.Logger.Info($"角色 {characterIndex} 控制模式: {oldMode} -> {mode}");
    }

    /// <summary>
    /// 结束当前角色回合
    /// </summary>
    public void EndCharacterTurn(int characterIndex)
    {
        if (characterIndex < 0 || characterIndex >= SquadMembers.Count)
            return;

        SquadMembers[characterIndex].HasEndedTurn = true;
        SingleDog.MainFile.Logger.Info($"角色 {characterIndex} 结束回合");

        // 检查是否所有存活角色都已结束回合
        if (AreAllAliveCharactersTurnEnded())
        {
            OnSquadTurnEnded?.Invoke();
        }
    }

    /// <summary>
    /// 检查所有存活角色是否都已结束回合
    /// </summary>
    public bool AreAllAliveCharactersTurnEnded()
    {
        return CharacterSwitchPolicy.AreAllAliveCharactersTurnEnded(SquadMembers);
    }

    /// <summary>
    /// 检查小队是否全灭
    /// </summary>
    public bool IsSquadWiped()
    {
        return SquadMembers.All(m => !m.IsAlive);
    }

    /// <summary>
    /// 获取存活角色数量
    /// </summary>
    public int GetAliveCount()
    {
        return SquadMembers.Count(m => m.IsAlive);
    }

    /// <summary>
    /// 角色受到伤害
    /// </summary>
    public void ApplyDamageToCharacter(int characterIndex, int damage)
    {
        if (characterIndex < 0 || characterIndex >= SquadMembers.Count)
            return;

        var character = SquadMembers[characterIndex];
        if (!character.IsAlive)
            return;

        character.CurrentHealth -= damage;
        SingleDog.MainFile.Logger.Info($"角色 {character.DisplayName} 受到 {damage} 伤害，剩余 HP: {character.CurrentHealth}");

        if (character.CurrentHealth <= 0)
        {
            character.CurrentHealth = 0;
            OnCharacterDied?.Invoke(characterIndex, character);
            SingleDog.MainFile.Logger.Info($"角色 {character.DisplayName} 死亡！");
        }
    }

    /// <summary>
    /// 开始新回合 - 重置所有角色的回合状态
    /// </summary>
    public void StartNewRound()
    {
        foreach (var member in SquadMembers)
        {
            if (member.IsAlive)
            {
                member.ResetTurnState();
            }
        }

        // 每个玩家新回合默认切回第一个存活角色（便于固定回合顺序）
        bool switched = false;
        for (int i = 0; i < SquadMembers.Count; i++)
        {
            if (SquadMembers[i].IsAlive)
            {
                SwitchToCharacter(i);
                switched = true;
                break;
            }
        }

        if (!switched
            && (ActiveCharacterIndex < 0
            || ActiveCharacterIndex >= SquadMembers.Count
            || !SquadMembers[ActiveCharacterIndex].IsAlive))
        {
            for (int i = 0; i < SquadMembers.Count; i++)
            {
                if (SquadMembers[i].IsAlive)
                {
                    SwitchToCharacter(i);
                    break;
                }
            }
        }

        SingleDog.MainFile.Logger.Info("新回合开始，重置所有角色状态");
    }

    /// <summary>
    /// 战斗开始时初始化
    /// </summary>
    public void OnCombatStart()
    {
        IsInCombat = true;
        SingleDog.MainFile.Logger.Info("战斗开始");
    }

    /// <summary>
    /// 战斗结束时清理
    /// </summary>
    public void OnCombatEnd()
    {
        IsInCombat = false;
        SyncSlotHealthFromRuntimePlayers();
        foreach (var member in SquadMembers)
        {
            member.HasEndedTurn = false;
        }
        SingleDog.MainFile.Logger.Info("战斗结束，重置所有存活角色的回合状态和投票权限");
    }

    /// <summary>
    /// 清理所有数据 (新游戏或加载时)
    /// </summary>
    public void Clear()
    {
        SquadMembers.Clear();
        ActiveCharacterIndex = 0;
        IsInCombat = false;
        Gold = 99;
        CurrentAct = 1;
        _instance = null;
    }

    private void SyncSlotHealthFromRuntimePlayers()
    {
        foreach (var slot in SquadMembers)
        {
            if (slot.PlayerInstance is not Player player)
            {
                continue;
            }

            int? hp = TryReadCurrentHp(player);
            int? maxHp = TryReadMaxHp(player);
            if (!hp.HasValue && !maxHp.HasValue)
            {
                continue;
            }

            if (maxHp.HasValue && maxHp.Value > 0)
            {
                slot.MaxHealth = maxHp.Value;
            }

            if (hp.HasValue)
            {
                int clampedHp = Math.Max(0, hp.Value);
                slot.CurrentHealth = clampedHp;
                SingleDog.MainFile.Logger.Info($"[CombatEnd] slot={slot.SlotIndex}, netId={player.NetId}, synced HP={slot.CurrentHealth}/{slot.MaxHealth}");
            }
        }
    }

    private static int? TryReadCurrentHp(Player player)
    {
        try
        {
            var creature =
                player.GetType().GetProperty("Creature", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(player)
                ?? player.GetType().GetField("Creature", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(player);
            if (creature == null)
            {
                return null;
            }

            foreach (var name in new[] { "CurrentHp", "CurrentHealth", "Hp", "Health" })
            {
                var p = creature.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (p?.GetValue(creature) is int intValue)
                {
                    return intValue;
                }
            }

            foreach (var name in new[] { "_currentHp", "currentHp", "_hp", "hp" })
            {
                var f = creature.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (f?.GetValue(creature) is int intValue)
                {
                    return intValue;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private static int? TryReadMaxHp(Player player)
    {
        try
        {
            var creature =
                player.GetType().GetProperty("Creature", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(player)
                ?? player.GetType().GetField("Creature", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(player);
            if (creature == null)
            {
                return null;
            }

            foreach (var name in new[] { "MaxHp", "MaxHealth", "MaxHpBase" })
            {
                var p = creature.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (p?.GetValue(creature) is int intValue)
                {
                    return intValue;
                }
            }

            foreach (var name in new[] { "_maxHp", "maxHp", "_maxHealth", "maxHealth" })
            {
                var f = creature.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (f?.GetValue(creature) is int intValue)
                {
                    return intValue;
                }
            }
        }
        catch
        {
        }

        return null;
    }
}

/// <summary>
/// 角色配置
/// </summary>
public class CharacterConfig
{
    public string Class { get; set; } = "Ironclad";
    public ControlMode InitialControlMode { get; set; } = ControlMode.Manual;
    public bool IsPreferredStarter { get; set; } = false;
}
