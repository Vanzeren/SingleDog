using Godot;
using System;
using System.Collections.Generic;
using System.Reflection;
using SingleDog.Controllers;
using SingleDog.Data;
using SingleDog.Util;
using MegaCrit.Sts2.Core.Runs;

namespace SingleDog.UI;

public partial class CharacterSelectionPanel : Window
{
    private const float ContentWidth = 700f;

    private OptionButton? _squadSizeSelector;
    private OptionButton? _starterSelector;
    private OptionButton? _ascensionSelector;
    private CheckBox? _instantWinTestModeCheckbox;
    private bool _starterInitialized;
    private int _selectedAscension;
    private VBoxContainer? _characterSlotsContainer;
    private readonly List<CharacterConfigUI> _characterConfigUIs = new();

    private readonly IReadOnlyList<string> _availableClasses = CharacterRosterHelper.SupportedClasses;

    private readonly List<string> _controlModes = new()
    {
        "Manual"
    };

    public override void _Ready()
    {
        Title = "SingleDog - Squad Setup";
        Size = new Vector2I(900, 760);
        Exclusive = true;

        var rootMargin = new MarginContainer
        {
            AnchorRight = 1,
            AnchorBottom = 1
        };
        rootMargin.AddThemeConstantOverride("margin_left", 32);
        rootMargin.AddThemeConstantOverride("margin_top", 24);
        rootMargin.AddThemeConstantOverride("margin_right", 32);
        rootMargin.AddThemeConstantOverride("margin_bottom", 24);
        AddChild(rootMargin);

        var centerContainer = new CenterContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            SizeFlagsVertical = Control.SizeFlags.Fill
        };
        rootMargin.AddChild(centerContainer);

        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(760, 660),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        centerContainer.AddChild(panel);

        var panelMargin = new MarginContainer();
        panelMargin.AddThemeConstantOverride("margin_left", 28);
        panelMargin.AddThemeConstantOverride("margin_top", 24);
        panelMargin.AddThemeConstantOverride("margin_right", 28);
        panelMargin.AddThemeConstantOverride("margin_bottom", 24);
        panel.AddChild(panelMargin);

        var layoutRoot = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            SizeFlagsVertical = Control.SizeFlags.Fill,
            Alignment = BoxContainer.AlignmentMode.Center
        };
        panelMargin.AddChild(layoutRoot);

        var scrollContainer = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        layoutRoot.AddChild(scrollContainer);

        var mainContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            SizeFlagsVertical = Control.SizeFlags.Fill,
            Alignment = BoxContainer.AlignmentMode.Center,
            CustomMinimumSize = new Vector2(ContentWidth, 0)
        };
        scrollContainer.AddChild(mainContainer);

        var titleLabel = new Label
        {
            Text = "Configure Your Squad",
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 30);
        mainContainer.AddChild(titleLabel);

        var subtitleLabel = new Label
        {
            Text = "Set team size, starter, and each character's role before the run begins.",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        subtitleLabel.AddThemeColorOverride("font_color", new Color("c7cedb"));
        mainContainer.AddChild(subtitleLabel);

        mainContainer.AddChild(new Control { CustomMinimumSize = new Vector2(0, 18) });

        var setupSection = CreateSection(null);
        mainContainer.AddChild(setupSection);

        var setupContent = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            Alignment = BoxContainer.AlignmentMode.Center
        };
        setupSection.AddChild(setupContent);

        var sizeRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        sizeRow.AddChild(CreateFieldLabel("Squad Size"));
        _squadSizeSelector = new OptionButton();
        _squadSizeSelector.CustomMinimumSize = new Vector2(130, 0);
        _squadSizeSelector.AddItem("2", 2);
        _squadSizeSelector.AddItem("3", 3);
        _squadSizeSelector.AddItem("4", 4);
        _squadSizeSelector.Select(1);
        _squadSizeSelector.ItemSelected += (idx) => UpdateSlots((int)idx + 2);
        sizeRow.AddChild(_squadSizeSelector);
        sizeRow.AddChild(new Control { CustomMinimumSize = new Vector2(16, 0) });
        sizeRow.AddChild(CreateFieldLabel("Starter"));
        _starterSelector = new OptionButton();
        _starterSelector.CustomMinimumSize = new Vector2(180, 0);
        sizeRow.AddChild(_starterSelector);
        setupContent.AddChild(sizeRow);

        setupContent.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12) });

        var ascensionRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        ascensionRow.AddChild(CreateFieldLabel("Ascension"));
        _ascensionSelector = new OptionButton();
        _ascensionSelector.CustomMinimumSize = new Vector2(130, 0);
        PopulateAscensionSelector();
        ascensionRow.AddChild(_ascensionSelector);
        setupContent.AddChild(ascensionRow);

        setupContent.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12) });

        var testModeRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        _instantWinTestModeCheckbox = new CheckBox
        {
            Text = "Test Mode (instant win combat)"
        };
        _instantWinTestModeCheckbox.ButtonPressed = TestModeController.IsInstantWinEnabled;
        testModeRow.AddChild(_instantWinTestModeCheckbox);
        setupContent.AddChild(testModeRow);

        mainContainer.AddChild(new Control { CustomMinimumSize = new Vector2(0, 18) });

        var squadSection = CreateSection("Character Slots");
        mainContainer.AddChild(squadSection);

        _characterSlotsContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            Alignment = BoxContainer.AlignmentMode.Center
        };
        squadSection.AddChild(_characterSlotsContainer);

        layoutRoot.AddChild(new Control { CustomMinimumSize = new Vector2(0, 18) });

        var buttonRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttonRow.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        var startBtn = new Button { Text = "Start", CustomMinimumSize = new Vector2(120, 40) };
        startBtn.Pressed += OnStartGame;
        buttonRow.AddChild(startBtn);
        buttonRow.AddChild(new Control { CustomMinimumSize = new Vector2(20, 0) });
        var cancelBtn = new Button { Text = "Cancel", CustomMinimumSize = new Vector2(80, 40) };
        cancelBtn.Pressed += OnCancel;
        buttonRow.AddChild(cancelBtn);
        layoutRoot.AddChild(buttonRow);

        if (_squadSizeSelector != null)
        {
            _squadSizeSelector.Select(0);
        }
        UpdateSlots(2);
    }

    private void UpdateSlots(int count)
    {
        _characterConfigUIs.Clear();
        if (_characterSlotsContainer == null)
        {
            return;
        }

        foreach (var child in _characterSlotsContainer.GetChildren())
        {
            child.QueueFree();
        }

        for (int i = 0; i < count; i++)
        {
            var rowPanel = new PanelContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.Fill
            };
            rowPanel.AddThemeStyleboxOverride("panel", CreateSlotPanelStyle());

            var rowMargin = new MarginContainer();
            rowMargin.AddThemeConstantOverride("margin_left", 16);
            rowMargin.AddThemeConstantOverride("margin_top", 12);
            rowMargin.AddThemeConstantOverride("margin_right", 16);
            rowMargin.AddThemeConstantOverride("margin_bottom", 12);
            rowPanel.AddChild(rowMargin);

            var row = new HBoxContainer
            {
                Alignment = BoxContainer.AlignmentMode.Center,
                SizeFlagsHorizontal = Control.SizeFlags.Fill
            };
            rowMargin.AddChild(row);

            row.AddChild(CreateFieldLabel($"Character {i + 1}", 120));

            var classBtn = new OptionButton();
            classBtn.CustomMinimumSize = new Vector2(180, 0);
            classBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            foreach (var c in _availableClasses)
            {
                classBtn.AddItem(c);
            }
            classBtn.Select(i % _availableClasses.Count);
            row.AddChild(classBtn);

            row.AddChild(new Control { CustomMinimumSize = new Vector2(16, 0) });

            var modeBtn = new OptionButton();
            modeBtn.CustomMinimumSize = new Vector2(180, 0);
            modeBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            foreach (var m in _controlModes)
            {
                modeBtn.AddItem(m);
            }
            modeBtn.Select(0);
            row.AddChild(modeBtn);

            _characterSlotsContainer.AddChild(rowPanel);
            if (i < count - 1)
            {
                _characterSlotsContainer.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });
            }
            _characterConfigUIs.Add(new CharacterConfigUI
            {
                ClassSelector = classBtn,
                ModeSelector = modeBtn
            });
        }

        UpdateStarterSelector(count);
    }

    private void UpdateStarterSelector(int count)
    {
        if (_starterSelector == null)
        {
            return;
        }

        int oldSelected = _starterSelector.Selected;
        _starterSelector.Clear();
        for (int i = 0; i < count; i++)
        {
            _starterSelector.AddItem($"Character {i + 1}", i);
        }

        int clamped;
        if (!_starterInitialized)
        {
            clamped = 0;
            _starterInitialized = true;
        }
        else
        {
            clamped = Math.Clamp(oldSelected, 0, Math.Max(0, count - 1));
        }

        _starterSelector.Select(clamped);
    }

    private void OnStartGame()
    {
        SingleDog.MainFile.Logger.Info("[SingleDog] === 开始配置小队 ===");

        try
        {
            var configs = new List<CharacterConfig>();
            int starterIndex = _starterSelector?.Selected ?? 0;
            SingleDog.MainFile.Logger.Info($"[SingleDog] Starter character index: {starterIndex}");
            foreach (var ui in _characterConfigUIs)
            {
                int idx = configs.Count;
                configs.Add(new CharacterConfig
                {
                    Class = _availableClasses[ui.ClassSelector?.Selected ?? 0],
                    InitialControlMode = (ControlMode)(ui.ModeSelector?.Selected ?? 0),
                    IsPreferredStarter = idx == starterIndex
                });
            }

            SquadController.Instance.InitializeSquad(configs.Count, configs);
            SquadController.Instance.SwitchToCharacter(starterIndex);
            _selectedAscension = _ascensionSelector?.GetSelectedId() ?? 0;
            TestModeController.IsInstantWinEnabled = _instantWinTestModeCheckbox?.ButtonPressed == true;
            SingleDog.MainFile.Logger.Info($"[SingleDog] 开局前强制激活 starter 槽位: {SquadController.Instance.ActiveCharacterIndex}");
            SingleDog.MainFile.Logger.Info($"[SingleDog] 小队配置完成: {configs.Count}人");
            SingleDog.MainFile.Logger.Info($"[SingleDog] Ascension: {_selectedAscension}");
            SingleDog.MainFile.Logger.Info($"[SingleDog] 测试模式 InstantWinCombat: {TestModeController.IsInstantWinEnabled}");

            QueueFree();
            CallDeferred(nameof(StartGameDeferred));
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] 配置失败: {ex}");
        }
    }

    private void StartGameDeferred()
    {
        SingleDog.MainFile.Logger.Info("[SingleDog] === StartGameDeferred ===");

        try
        {
            var tree = GetTree();
            if (tree == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 场景树为空");
                return;
            }

            var root = tree.Root;
            SingleDog.MainFile.Logger.Info($"[SingleDog] 根节点子节点数: {root.GetChildCount()}");

            foreach (Node child in root.GetChildren())
            {
                SingleDog.MainFile.Logger.Info($"[SingleDog] 检查节点: {child.Name} ({child.GetType().Name})");

                if (child.GetType().Name == "NGame")
                {
                    TriggerStartByOfficialMultiplayerApi();
                    return;
                }
            }

            SingleDog.MainFile.Logger.Error("[SingleDog] 未找到 NGame 节点");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] StartGameDeferred失败: {ex}");
        }
    }

    private void TriggerStartByOfficialMultiplayerApi()
    {
        try
        {
            SingleDog.MainFile.Logger.Info("[SingleDog] 尝试通过官方多人 API 开始游戏");

            var gameType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.NGame");
            if (gameType == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法获取 NGame 类型");
                return;
            }

            var instanceProperty = gameType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            var ngame = instanceProperty?.GetValue(null);
            if (ngame == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] NGame.Instance 为空");
                return;
            }

            var squad = SquadController.Instance;
            if (squad.SquadMembers.Count <= 0)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 小队成员为空");
                return;
            }

            var lobby = CreateSingleControlMultiplayerLobby(squad);
            if (lobby == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法创建 StartRunLobby");
                return;
            }

            // Before entering official startup pipeline, pin local context to current starter.
            var active = squad.ActiveCharacter;
            if (active != null && active.RuntimeNetId != 0)
            {
                NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(active.RuntimeNetId);
                SingleDog.MainFile.Logger.Info(
                    $"[SingleDog] 开局前同步 LocalContext 到 starter: slot={squad.ActiveCharacterIndex}, netId={active.RuntimeNetId}");
            }

            var startMethod = FindStartNewMultiplayerRunMethod(gameType);
            if (startMethod == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法找到 StartNewMultiplayerRun");
                return;
            }

            var sts2Assembly = gameType.Assembly;
            var actModelType = sts2Assembly.GetType("MegaCrit.Sts2.Core.Models.ActModel");
            var modifierModelType = sts2Assembly.GetType("MegaCrit.Sts2.Core.Models.ModifierModel");
            if (actModelType == null || modifierModelType == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法获取 ActModel / ModifierModel 类型");
                return;
            }

            var getDefaultActs = actModelType.GetMethod("GetDefaultList", BindingFlags.Public | BindingFlags.Static);
            var acts = getDefaultActs?.Invoke(null, null);
            if (acts == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 获取默认 acts 失败");
                return;
            }

            var emptyModifiers = Array.CreateInstance(modifierModelType, 0);
            var seed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("X");

            _ = StartMultiplayerGameAsync(ngame, startMethod, lobby, acts, emptyModifiers, seed, _selectedAscension);
            SingleDog.MainFile.Logger.Info("[SingleDog] 已触发官方多人开局调用");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] TriggerStartByOfficialMultiplayerApi 失败: {ex}");
        }
    }

    private async System.Threading.Tasks.Task StartMultiplayerGameAsync(
        object ngame,
        MethodInfo startMethod,
        object lobby,
        object acts,
        object modifiers,
        string seed,
        int ascension)
    {
        try
        {
            var methodParams = startMethod.GetParameters();
            var parameters = methodParams.Length switch
            {
                7 => new object?[]
                {
                    lobby,
                    true,
                    acts,
                    modifiers,
                    seed,
                    ascension,
                    null // DateTimeOffset? dailyTimestampUtc
                },
                6 => new object?[]
                {
                    lobby,
                    true,
                    acts,
                    modifiers,
                    seed,
                    ascension
                },
                _ => throw new InvalidOperationException($"不支持的 StartNewMultiplayerRun 参数数量: {methodParams.Length}")
            };

            var task = startMethod.Invoke(ngame, parameters) as System.Threading.Tasks.Task;
            if (task != null)
            {
                await task;
                SingleDog.MainFile.Logger.Info("[SingleDog] 官方多人开局任务完成");
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] StartMultiplayerGameAsync 失败: {ex}");
        }
    }

    private MethodInfo? FindStartNewMultiplayerRunMethod(Type gameType)
    {
        try
        {
            foreach (var method in gameType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!string.Equals(method.Name, "StartNewMultiplayerRun", StringComparison.Ordinal))
                {
                    continue;
                }

                var p = method.GetParameters();
                if (p.Length != 7)
                {
                    continue;
                }

                // StartNewMultiplayerRun(StartRunLobby, bool, IReadOnlyList<ActModel>, IReadOnlyList<ModifierModel>, string, int, DateTimeOffset?)
                if (p[0].ParameterType.FullName != "MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby")
                {
                    continue;
                }
                if (p[1].ParameterType != typeof(bool))
                {
                    continue;
                }
                if (p[4].ParameterType != typeof(string))
                {
                    continue;
                }
                if (p[5].ParameterType != typeof(int))
                {
                    continue;
                }

                SingleDog.MainFile.Logger.Info($"[SingleDog] 命中开局方法签名: {method}");
                return method;
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] 查找 StartNewMultiplayerRun 签名失败: {ex}");
        }

        return null;
    }

    private object? CreateSingleControlMultiplayerLobby(SquadController squad)
    {
        try
        {
            var gameModeType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Runs.GameMode");
            var netServiceType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Multiplayer.NetSingleplayerGameService");
            var lobbyType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby");
            var lobbyPlayerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Entities.Multiplayer.LobbyPlayer");
            var saveManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Saves.SaveManager");

            if (gameModeType == null || netServiceType == null || lobbyType == null || lobbyPlayerType == null || saveManagerType == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 创建 Lobby 时缺少关键类型");
                return null;
            }

            var netService = Activator.CreateInstance(netServiceType);
            if (netService == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法创建 NetSingleplayerGameService");
                return null;
            }

            var standardMode = Enum.Parse(gameModeType, "Standard");
            var lobby = Activator.CreateInstance(lobbyType, new object?[] { standardMode, netService, null, Math.Max(2, squad.SquadMembers.Count) });
            if (lobby == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法创建 StartRunLobby 实例");
                return null;
            }

            var saveManagerInstance = saveManagerType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var unlockState = saveManagerType.GetMethod("GenerateUnlockStateFromProgress", BindingFlags.Public | BindingFlags.Instance)?.Invoke(saveManagerInstance, null);
            if (unlockState == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法获取 UnlockState");
                return null;
            }

            var serializableUnlock = unlockState.GetType().GetMethod("ToSerializable", BindingFlags.Public | BindingFlags.Instance)?.Invoke(unlockState, null);
            if (serializableUnlock == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法序列化 UnlockState");
                return null;
            }

            var playersList = lobbyType.GetProperty("Players", BindingFlags.Public | BindingFlags.Instance)?.GetValue(lobby);
            if (playersList == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法获取 Lobby.Players");
                return null;
            }

            var addMethod = playersList.GetType().GetMethod("Add");
            if (addMethod == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] Lobby.Players 不支持 Add");
                return null;
            }

            var fId = lobbyPlayerType.GetField("id");
            var fSlot = lobbyPlayerType.GetField("slotId");
            var fCharacter = lobbyPlayerType.GetField("character");
            var fUnlock = lobbyPlayerType.GetField("unlockState");
            var fMaxAsc = lobbyPlayerType.GetField("maxMultiplayerAscensionUnlocked");
            var fReady = lobbyPlayerType.GetField("isReady");

            if (fId == null || fSlot == null || fCharacter == null || fUnlock == null || fMaxAsc == null || fReady == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] LobbyPlayer 字段反射失败");
                return null;
            }

            int starterIndex = Math.Clamp(
                squad.ActiveCharacterIndex,
                0,
                Math.Max(0, squad.SquadMembers.Count - 1));

            ulong trueLocalNetId = ResolveLocalNetId(netService);

            for (int i = 0; i < squad.SquadMembers.Count; i++)
            {
                // Starter should use the true local net id so all local-player lookups keep working.
                int logicalSlot = (starterIndex + i) % squad.SquadMembers.Count;
                var member = squad.SquadMembers[logicalSlot];
                var characterModel = CreateCharacterModel(member.CharacterClass);
                if (characterModel == null)
                {
                    SingleDog.MainFile.Logger.Error($"[SingleDog] 角色模型创建失败: {member.CharacterClass}");
                    return null;
                }

                var lobbyPlayer = Activator.CreateInstance(lobbyPlayerType);
                if (lobbyPlayer == null)
                {
                    SingleDog.MainFile.Logger.Error("[SingleDog] 无法创建 LobbyPlayer");
                    return null;
                }

                ulong runtimeNetId = i == 0 ? trueLocalNetId : (ulong)(i + 1);
                if (i > 0 && runtimeNetId == trueLocalNetId)
                {
                    // Avoid duplicate IDs when fallback sequence happens to hit the real local id.
                    runtimeNetId = (ulong)(1000 + i);
                }
                member.RuntimeNetId = runtimeNetId;
                fId.SetValue(lobbyPlayer, runtimeNetId);
                fSlot.SetValue(lobbyPlayer, i);
                fCharacter.SetValue(lobbyPlayer, characterModel);
                fUnlock.SetValue(lobbyPlayer, serializableUnlock);
                fMaxAsc.SetValue(lobbyPlayer, 20);
                fReady.SetValue(lobbyPlayer, true);

                addMethod.Invoke(playersList, new[] { lobbyPlayer });
            }

            SingleDog.MainFile.Logger.Info($"[SingleDog] Lobby 构建完成，玩家数: {squad.SquadMembers.Count}，starterSlot={starterIndex}，ascension={Math.Clamp(_selectedAscension, 0, 10)}");
            return lobby;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] CreateSingleControlMultiplayerLobby 失败: {ex}");
            return null;
        }
    }

    private object? CreateCharacterModel(string characterClass)
    {
        try
        {
            var className = CharacterRosterHelper.NormalizeClassName(characterClass);

            var characterType = ReflectionHelper.FindType($"MegaCrit.Sts2.Core.Models.Characters.{className}");
            var modelDbType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Models.ModelDb");

            if (characterType == null || modelDbType == null)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法获取角色类型或 ModelDb");
                return null;
            }

            var characterMethod = modelDbType.GetMethod("Character", BindingFlags.Public | BindingFlags.Static);
            if (characterMethod == null || !characterMethod.IsGenericMethod)
            {
                SingleDog.MainFile.Logger.Error("[SingleDog] 无法获取 ModelDb.Character<T>");
                return null;
            }

            var genericMethod = characterMethod.MakeGenericMethod(characterType);
            var result = genericMethod.Invoke(null, null);
            if (result == null)
            {
                SingleDog.MainFile.Logger.Error($"[SingleDog] ModelDb.Character<{className}> 返回空");
                return null;
            }

            SingleDog.MainFile.Logger.Info($"[SingleDog] 角色模型创建成功: {className}");
            return result;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Error($"[SingleDog] CreateCharacterModel 失败: {ex}");
            return null;
        }
    }

    private static ulong ResolveLocalNetId(object netService)
    {
        try
        {
            var netServiceType = netService.GetType();
            var netIdProp = netServiceType.GetProperty("NetId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                           ?? netServiceType.GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (netIdProp?.GetValue(netService) is ulong netId && netId != 0)
            {
                return netId;
            }
        }
        catch
        {
            // Fall through to run manager / default fallback.
        }

        try
        {
            return RunManager.Instance?.NetService?.NetId ?? 1;
        }
        catch
        {
            return 1;
        }
    }

    private void OnCancel()
    {
        QueueFree();
    }

    private void PopulateAscensionSelector()
    {
        if (_ascensionSelector == null)
        {
            return;
        }

        _ascensionSelector.Clear();

        const int hardMaxAscension = 10;
        int preferredAscension = 0;

        try
        {
            var saveManagerType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Saves.SaveManager");
            var saveManager = saveManagerType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var progress = saveManager?.GetType().GetProperty("Progress", BindingFlags.Public | BindingFlags.Instance)?.GetValue(saveManager);
            if (progress != null)
            {
                object? preferredObj =
                    progress.GetType().GetProperty("PreferredMultiplayerAscension", BindingFlags.Public | BindingFlags.Instance)?.GetValue(progress)
                    ?? progress.GetType().GetField("PreferredMultiplayerAscension", BindingFlags.Public | BindingFlags.Instance)?.GetValue(progress);
                if (preferredObj is int preferred)
                {
                    preferredAscension = preferred;
                }
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[SingleDog] 读取 Ascension 偏好失败，使用默认值: {ex.Message}");
        }

        for (int i = 0; i <= hardMaxAscension; i++)
        {
            _ascensionSelector.AddItem(i == 0 ? "0 (Off)" : i.ToString(), i);
        }

        int selected = Math.Clamp(preferredAscension, 0, hardMaxAscension);
        _ascensionSelector.Select(selected);
        _selectedAscension = selected;
    }

    public static CharacterSelectionPanel ShowSelectionPanel(Node parent)
    {
        var panel = new CharacterSelectionPanel();
        parent.AddChild(panel);
        panel.Show();
        return panel;
    }

    private static PanelContainer CreateSection(string? title)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };

        var style = new StyleBoxFlat
        {
            BgColor = new Color("1b2330"),
            BorderColor = new Color("2f3a4f"),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 16,
            CornerRadiusTopRight = 16,
            CornerRadiusBottomRight = 16,
            CornerRadiusBottomLeft = 16,
            ContentMarginLeft = 18,
            ContentMarginTop = 18,
            ContentMarginRight = 18,
            ContentMarginBottom = 18
        };
        panel.AddThemeStyleboxOverride("panel", style);

        var content = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        panel.AddChild(content);

        if (!string.IsNullOrWhiteSpace(title))
        {
            var titleLabel = new Label
            {
                Text = title,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            titleLabel.AddThemeFontSizeOverride("font_size", 22);
            content.AddChild(titleLabel);
            content.AddChild(new Control { CustomMinimumSize = new Vector2(0, 14) });
        }

        return panel;
    }

    private static Label CreateFieldLabel(string text, float minWidth = 110)
    {
        return new Label
        {
            Text = $"{text}:",
            CustomMinimumSize = new Vector2(minWidth, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static StyleBoxFlat CreateSlotPanelStyle()
    {
        return new StyleBoxFlat
        {
            BgColor = new Color("243041"),
            BorderColor = new Color("3a4760"),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 12,
            CornerRadiusTopRight = 12,
            CornerRadiusBottomRight = 12,
            CornerRadiusBottomLeft = 12
        };
    }
}

public class CharacterConfigUI
{
    public OptionButton? ClassSelector { get; set; }
    public OptionButton? ModeSelector { get; set; }
}
