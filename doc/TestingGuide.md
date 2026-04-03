# SingleDog Mod 测试指南

## 1. 测试前准备

### 1.1 确认文件已正确部署

构建成功后，以下文件应该已经被复制到 StS2 的 mods 文件夹：

```
SteamLibrary/steamapps/common/Slay the Spire 2/mods/
├── SingleDog/
│   ├── SingleDog.dll              # 主程序
│   ├── SingleDog.json             # Mod 清单
│   └── SingleDog.pck              # Godot 资源包（如果有）
└── BaseLib/
    ├── BaseLib.dll
    ├── BaseLib.pck
    └── BaseLib.json
```

### 1.2 确认 Mod 清单

检查 `SingleDog.json` 内容：

```json
{
  "id": "SingleDog",
  "name": "SingleDog",
  "author": "adaxi",
  "description": "Slay the Spire 2 mod created from a template for use with BaseLib",
  "version": "v0.0.0",
  "has_pck": true,
  "has_dll": true,
  "dependencies": ["BaseLib"],
  "affects_gameplay": true
}
```

---

## 2. 启动游戏测试

### 2.1 启动 StS2

1. 通过 Steam 启动 Slay the Spire 2
2. 进入主菜单
3. 观察是否有 Mod 加载提示（通常没有明显提示）

### 2.2 查看日志

**日志文件位置：**
```
C:\Users\[你的用户名]\AppData\Roaming\MegaCrit\SlayTheSpire2\logs\
```

**查看最新日志文件**，搜索以下内容：

```
======================================
SingleDog Mod 初始化开始...
======================================
找到 CombatManager 类型: MegaCrit.Sts2.Core.Combat.CombatManager
已补丁 CombatManager.SetUpCombat
已补丁 CombatManager.StartCombatInternal
已补丁 CombatManager.SetReadyToEndTurn
已补丁 CombatManager.StartTurn
SingleDog Mod 初始化完成！
======================================
```

### 2.3 测试步骤

#### 测试 1：基础加载测试
1. 启动游戏
2. 进入主菜单
3. 查看日志确认 Mod 已加载
4. **预期结果**：日志中出现 "SingleDog Mod 初始化完成"

#### 测试 2：补丁应用测试
1. 开始新游戏（任意角色）
2. 进入第一场战斗
3. 查看日志
4. **预期结果**：
   ```
   战斗设置中...
   战斗设置完成
   战斗开始！
   ```

#### 测试 3：回合结束测试
1. 在战斗中打出一些卡牌
2. 点击 "结束回合"
3. 查看日志
4. **预期结果**：
   ```
   玩家 0 准备结束回合
   所有角色都已结束回合，进入敌人回合
   ```
   或者（如果有多角色逻辑）：
   ```
   玩家 0 准备结束回合
   还有角色未结束回合，继续等待
   ```

#### 测试 4：新回合测试
1. 等待敌人回合结束
2. 玩家新回合开始
3. 查看日志
4. **预期结果**：
   ```
   新回合开始，重置小队状态
   ```

---

## 3. 常见问题排查

### 问题 1：Mod 未加载

**症状**：日志中没有 SingleDog 相关输出

**排查步骤**：
1. 检查 `mods/SingleDog/SingleDog.dll` 是否存在
2. 检查 `mods/SingleDog/SingleDog.json` 是否存在且格式正确
3. 检查是否已安装 BaseLib（依赖项）

### 问题 2：找不到 CombatManager 类型

**症状**：日志中出现 "无法找到 CombatManager 类型"

**原因**：类型名称不正确

**解决**：需要调整 `CombatManagerPatches.cs` 中的类型名称

```csharp
// 当前代码
_combatManagerType = Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, sts2");

// 可能需要改为
_combatManagerType = Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager");
```

### 问题 3：补丁应用失败

**症状**：日志中出现异常或没有 "已补丁..." 输出

**排查**：
1. 检查方法名称是否正确（区分大小写）
2. 检查方法参数是否匹配
3. 查看详细错误信息

### 问题 4：游戏崩溃

**症状**：游戏启动时或战斗中崩溃

**可能原因**：
1. Harmony 补丁冲突
2. 方法签名不匹配
3. 空引用异常

**排查**：
1. 移除 Mod 看是否正常
2. 逐个禁用补丁定位问题
3. 查看崩溃日志

---

## 4. 收集测试信息

如果测试发现问题，请收集以下信息：

### 4.1 日志文件
复制整个日志文件或相关片段

### 4.2 Mod 列表
列出所有已安装的 Mod：
```
mods/
├── SingleDog/
├── BaseLib/
└── 其他 Mod...
```

### 4.3 游戏版本
查看游戏版本号（主菜单或 Steam 库）

### 4.4 测试步骤
详细描述：
1. 做了什么操作
2. 预期结果
3. 实际结果
4. 错误信息（如有）

---

## 5. 调试模式

### 5.1 启用详细日志

在 `MainFile.cs` 中添加更多日志：

```csharp
public static void Initialize()
{
    Logger.Info("======================================");
    Logger.Info("SingleDog Mod 初始化开始...");
    Logger.Info($"游戏版本: [可以在这里添加版本检测]");
    Logger.Info($"Harmony 版本: {Harmony.Version}");
    
    // 列出所有已加载的程序集
    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
    {
        if (assembly.GetName().Name.Contains("Sts2"))
        {
            Logger.Info($"已加载: {assembly.FullName}");
        }
    }
    
    // ... 其余代码
}
```

### 5.2 临时禁用补丁

如果某个补丁导致问题，可以临时禁用：

```csharp
// 在 CombatManagerPatches.Initialize 中注释掉有问题的补丁
// harmony.Patch(setReadyToEndTurnMethod, ...);
```

---

## 6. 预期行为

### 当前版本（Milestone 1）

由于我们还没有实现创建多个 Player 实例，当前行为应该是：

1. **Mod 加载成功** - 日志显示初始化完成
2. **补丁应用成功** - 日志显示各个方法已补丁
3. **战斗正常进行** - 单人模式不受影响（因为我们还没有添加额外角色）
4. **回合结束逻辑** - 可能需要调整，因为目前只有一个角色

### 下个阶段（Milestone 2）

实现创建多个 Player 实例后：
1. 战斗开始时创建配置数量的角色
2. 需要依次控制每个角色行动
3. 全队承伤生效

---

## 7. 测试检查清单

- [ ] 游戏能正常启动
- [ ] 日志显示 Mod 加载成功
- [ ] 补丁应用成功（无错误）
- [ ] 能正常开始新游戏
- [ ] 能正常进入战斗
- [ ] 战斗能正常进行（回合切换正常）
- [ ] 游戏能正常结束/退出

**如果以上检查项都通过，说明基础框架工作正常！**

---

## 8. 反馈模板

```markdown
**测试环境**
- 游戏版本: [例如 v1.0]
- Mod 版本: [当前开发版本]
- 其他 Mod: [列表]

**测试步骤**
1. [步骤1]
2. [步骤2]
3. ...

**预期结果**
[描述]

**实际结果**
[描述]

**日志片段**
```
[粘贴相关日志]
```

**截图/录屏**
[如有]
```

---

**测试日期**: 2026-03-31  
**文档版本**: v1.0
