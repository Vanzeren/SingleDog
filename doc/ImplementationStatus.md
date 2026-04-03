# SingleDog Mod 实现状态文档

**最后更新**: 2026-03-31  
**当前阶段**: Milestone 1 (基础框架) - 开发中

---

## 1. 已完成的组件

### 1.1 核心数据结构

#### `Data/CharacterSlot.cs`
存储单个角色的完整状态：
- 角色ID、职业、显示名称
- 当前/最大生命值、能量
- 手牌、抽牌堆、弃牌堆
- 遗物列表、药水列表
- 状态效果（虚弱、易伤等）
- 回合结束标记 `HasEndedTurn`
- **控制模式** (Manual/Assist/Agent)

```csharp
public enum ControlMode
{
    Manual,  // 手动控制
    Assist,  // 协助模式 - AI提供建议
    Agent    // AI托管
}
```

#### `Data/CharacterConfig.cs`
角色配置数据：
- 职业选择 (Ironclad/Silent/Defect/Watcher)
- 初始控制模式

---

### 1.2 控制器

#### `Controllers/SquadController.cs`
小队总控制器 (单例模式)：

**核心功能：**
- 管理小队成员列表 `SquadMembers`
- 当前激活角色索引 `ActiveCharacterIndex`
- 战斗状态追踪 `IsInCombat`
- 全队共享金币 `Gold`

**方法：**
- `InitializeSquad(int squadSize, List<CharacterConfig> configs)` - 初始化小队
- `SwitchToCharacter(int index)` - 切换到指定角色
- `SwitchToNextAliveCharacter()` - 切换到下一个存活角色
- `EndCharacterTurn(int index)` - 标记角色回合结束
- `AreAllAliveCharactersTurnEnded()` - 检查所有存活角色是否已结束回合
- `ApplyDamageToCharacter(int index, int damage)` - 对角色造成伤害
- `StartNewRound()` - 新回合开始，重置所有角色状态
- `OnCombatStart/OnCombatEnd()` - 战斗开始/结束回调
- `IsSquadWiped()` - 检查小队是否全灭

**事件：**
- `OnCharacterSwitched` - 角色切换时触发
- `OnCharacterDied` - 角色死亡时触发
- `OnSquadTurnEnded` - 小队回合结束时触发

---

### 1.3 补丁系统 (Harmony)

#### `Patches/CombatManagerPatches.cs`
战斗管理器补丁：

**目标类**: `MegaCrit.Sts2.Core.Combat.CombatManager`

**补丁方法：**
1. `SetUpCombat` - 战斗设置时
   - Prefix: 记录日志
   - Postfix: 初始化小队战斗状态

2. `StartCombatInternal` - 战斗真正开始时
   - Prefix: 记录日志

3. `SetReadyToEndTurn(Player player, ...)` - 玩家准备结束回合时
   - Prefix: **拦截回合结束逻辑**
   - 标记当前角色已结束回合
   - 检查是否所有角色都已结束
   - 如果不是，阻止原方法执行（不进入敌人回合）
   - 如果是，允许进入敌人回合

4. `StartTurn` - 新回合开始时
   - Postfix: 重置小队所有角色状态

#### `Patches/DamageSystemPatches.cs`
伤害系统补丁（框架已创建，待完善）：

**目标类**: `MegaCrit.Sts2.Core.Commands.CreatureCmd`

**计划补丁：**
- `Damage(...)` - 当玩家受到伤害时，应用到全队所有角色
- `Heal(...)` - 当玩家受到治疗时，应用到全队所有角色

**当前状态**: 类型查找已实现，具体补丁逻辑待测试后完善

---

### 1.4 UI 系统

#### `UI/CharacterSelectionPanel.cs`
角色选择面板（Godot UI）：

**功能：**
- 选择小队规模 (2/3/4人)
- 为每个角色选择职业（下拉菜单）
- 为每个角色选择控制模式（手动/AI托管/协助模式）
- 开始游戏/取消按钮

**使用方式：**
```csharp
// 在游戏开始时显示
MainFile.ShowCharacterSelection();
```

**界面布局：**
```
┌─────────────────────────────────────────┐
│  单人军团模式 - 小队配置                  │
├─────────────────────────────────────────┤
│  小队规模: [2] [3] [4]                  │
│                                         │
│  角色1: 职业 [Ironclad▼] 控制 [手动▼]    │
│  角色2: 职业 [Silent▼]   控制 [AI托管▼]  │
│  角色3: 职业 [Defect▼]   控制 [手动▼]    │
│                                         │
│  [开始游戏]  [取消]                      │
└─────────────────────────────────────────┘
```

---

### 1.5 工具类

#### `Util/ReflectionHelper.cs`
反射辅助工具：
- `GetFieldValue<T>()` / `SetFieldValue()` - 获取/设置字段值
- `GetStaticFieldValue<T>()` - 获取静态字段值
- `InvokeMethod<T>()` - 调用方法
- `FindType(string typeName)` - 在已加载程序集中查找类型
- `FindTypeWithMethod(string methodName)` - 查找包含指定方法的类型

---

### 1.6 Mod 入口

#### `MainFile.cs`
Mod 初始化入口：

**功能：**
- 创建 Harmony 实例
- 初始化所有补丁系统
- 提供 `ShowCharacterSelection()` 方法显示角色选择面板
- 提供 `IsSquadConfigured()` 检查小队是否已配置
- 单例模式 `Instance` 用于访问

**注意：** 小队不再在初始化时自动创建，需要玩家通过 UI 配置

---

## 2. 设计决策确认

| 问题 | 决策 |
|------|------|
| **初始卡组** | 使用职业默认卡组（如战士：5打击+5防御+1痛击） |
| **卡牌奖励** | 战斗结束后每个角色都有一次选卡机会 |
| **遗物效果** | 只影响持有者自己 |
| **药水系统** | 每个角色有自己的药水栏（3格） |
| **商店/事件** | 全队都可以参与交互 |
| **角色数量** | 可选择配置 2-4 个角色 |
| **角色切换** | 战斗中无限制，随时可以切换控制的角色 |
| **角色死亡** | 死亡角色退场，幸存者继续游戏 |
| **篝火休息** | 每个角色单独抉择，恢复量与单人模式一致 |
| **控制模式** | 可随时切换（手动/协助/AI托管） |

---

## 3. 关键技术发现

### StS2 原生支持多玩家！

通过解包代码分析发现：`CombatManager` 本身就设计有多玩家支持：

```csharp
// CombatManager 中的多玩家相关字段
private readonly HashSet<Player> _playersReadyToEndTurn;
private readonly HashSet<Player> _playersReadyToBeginEnemyTurn;
private readonly List<Player> _playersTakingExtraTurn;

// 关键方法
public void SetReadyToEndTurn(Player player, bool canBackOut, ...)
public bool AllPlayersReadyToEndTurn()
```

这意味着：
1. StS2 可能原本就有联机模式的规划
2. 我们可以利用现有的多玩家逻辑
3. 主要工作变为：**创建多个 Player 实例** 和 **管理它们的状态**

---

## 4. 待完成的工作

### 4.1 紧急/高优先级

1. **创建多个 Player 实例**
   - 在 `SetUpCombat` 时创建额外的 Player
   - 需要调用 `Player.CreateForNewRun<T>()` 或类似方法
   - 将新创建的 Player 添加到 `CombatState.Players`

2. **伤害系统补丁完善**
   - 实际实现 `CreatureCmd.Damage` 的补丁
   - 当玩家的 Creature 受到伤害时，应用到全队所有角色的 Creature
   - 测试并验证

3. **角色引用关联**
   - `CharacterSlot` 需要持有对 StS2 `Player` 实例的引用
   - 在初始化时建立关联

### 4.2 UI 开发

1. **战斗中的角色头像栏**
   - 显示所有角色的头像、血量、能量
   - 点击切换当前控制角色
   - 显示控制模式标识（手动/AI）

2. **控制模式切换**
   - 点击头像切换控制模式
   - 弹出选择菜单（手动/协助/托管）

3. **Agent 决策显示**（第二阶段）
   - AI思考进度条
   - 推荐行动列表
   - 置信度显示

### 4.3 Agent 系统（第二阶段）

1. **Agent 接口定义** (`ICharacterAgent`)
2. **规则型 AI** (`RuleBasedAgent`)
3. **游戏状态提取** (`GameStateSnapshot`)
4. **决策执行系统**

### 4.4 测试与调试

1. 基础功能测试（2人小队）
2. 3人、4人小队测试
3. 角色死亡场景测试
4. 存档/读档测试
5. 与其他 Mod 兼容性测试

---

## 5. 已知问题/风险

| 问题 | 风险等级 | 说明 |
|------|----------|------|
| StS2 类型名称不正确 | 中 | 需要通过实际测试验证补丁是否能找到目标方法 |
| 多玩家逻辑冲突 | 高 | StS2 的多玩家逻辑可能假设是联机而非本地多角色 |
| UI 遮挡 | 低 | 多角色头像栏可能与原版 UI 冲突 |
| 性能问题 | 低 | 4个角色可能导致性能下降（待测试） |
| 存档兼容性 | 中 | 需要确保存档能正确保存/读取多角色状态 |

---

## 6. 文件结构

```
SingleDog/
├── SingleDogCode/
│   ├── Controllers/
│   │   └── SquadController.cs      # 小队总控制器 ✅
│   ├── Data/
│   │   └── CharacterSlot.cs         # 角色数据 ✅
│   ├── Patches/
│   │   ├── CombatManagerPatches.cs  # 战斗管理器补丁 ✅
│   │   └── DamageSystemPatches.cs   # 伤害系统补丁（待完善）⚠️
│   ├── UI/
│   │   └── CharacterSelectionPanel.cs # 角色选择面板 ✅
│   └── Util/
│       └── ReflectionHelper.cs      # 反射工具 ✅
├── MainFile.cs                      # Mod入口 ✅
├── doc/
│   ├── DesignDoc.md                 # 设计文档 ✅
│   └── ImplementationStatus.md      # 本文档 ✅
└── slay the spire2/                 # StS2解包代码（参考用）
    └── ...
```

---

## 7. 下一步行动计划

### 方案 A：先测试当前补丁
1. 在游戏中测试 Mod 是否能正常加载
2. 检查日志输出确认补丁是否成功应用
3. 根据测试结果调整类名/方法名

### 方案 B：继续开发
1. 实现创建多个 Player 实例的逻辑
2. 完善伤害系统补丁
3. 开发战斗中角色切换 UI

**建议**: 先执行方案 A，确认基础补丁系统工作正常后再继续开发。

---

## 8. 关键代码示例

### 初始化小队
```csharp
var configs = new List<CharacterConfig>
{
    new() { Class = "Ironclad", InitialControlMode = ControlMode.Manual },
    new() { Class = "Silent", InitialControlMode = ControlMode.Agent },
    new() { Class = "Defect", InitialControlMode = ControlMode.Manual }
};
SquadController.Instance.InitializeSquad(3, configs);
```

### 切换角色
```csharp
// 切换到下一个角色
SquadController.Instance.SwitchToNextAliveCharacter();

// 切换到指定角色
SquadController.Instance.SwitchToCharacter(1);
```

### 修改控制模式
```csharp
SquadController.Instance.SetControlMode(0, ControlMode.Agent);
```

---

**文档版本**: v1.0  
**维护者**: Claude Code
