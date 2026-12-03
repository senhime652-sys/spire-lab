# Spire Lab（尖塔实验室）第一阶段技术调研与最小可行性方案报告

> **调研范围**：本地安装版 STS2 `v0.114.0` 与反编译源码（[decompiled_sts2](file:///D:/antigravity/cthun/decompiled_sts2)）、克苏恩 MOD 现行工程（[CthunMod](file:///D:/antigravity/cthun/CthunMod) `v0.8.0-sp87`）、以及浅克隆到本地沙盒核查源码的开源 MOD（`STS2Dojo`、`STS2-KitLib`、`StS2-Quick-Restart`）与生态检索。
> **证据分级约定**：全文严格区分 **`[源码证实]`**、**`[实机验证]`**（本轮未启动游戏客户端，无实机验证项）、**`[合理推测]`**、**`[尚未调查]`**。

---

## 一、环境与版本基线（源码证实）

| 项目 | 实际版本 / 标识 | 位置 / 来源 | 备注 |
| --- | --- | --- | --- |
| 本地安装版 STS2 | **`v0.114.0`**（commit `a7b9a9c0`，2026-11-25） | [release_info.json](file:///D:/game/steamapps/common/Slay%20the%20Spire%202/release_info.json) | 运行与开发引用 `sts2.dll` 均来自此目录 |
| 本地反编译源码 | **`v0.114.0`**（`0.1.0+d09d48e5...`，2026-11-25） | [decompiled_sts2/sts2.csproj](file:///D:/antigravity/cthun/decompiled_sts2/sts2.csproj) | 与本地运行版一致，无版本漂移 |
| CthunMod | **`0.8.0-sp87`**（`min_game_version: 0.114.0`） | [CthunMod.json](file:///D:/antigravity/cthun/CthunMod/CthunMod.json) | `net9.0`，依赖 `BaseLib >= 3.4.8` |
| STS2Dojo | `v0.1.0` / commit **`f13dd9b`**（`min_game_version: 0.107.0`） | `carlineng/STS2Dojo` | **MIT License** |
| STS2-KitLib | `v0.53.0` / commit **`ef7b843`**（`min_game_version: 0.107.1`） | `WRXinYue/STS2-KitLib` | **MIT License** |
| StS2-Quick-Restart | `v2.0.0` / commit **`25b0ef2`**（`min_game_version: 0.107.0`） | `erasels/StS2-Quick-Restart` | **GPL v3（强传染性，禁止复制源码）** |

其他生态检索（仅 README/社区公开资料，未克隆源码，标注 `[尚未调查]`）：
- `BaseLib`（`Alchyr/BaseLib-StS2`）与 `RitsuLib`（`BAKAOLC/STS2-RitsuLib`）：STS2 内容注册与通用扩展框架（CthunMod 已依赖 BaseLib）。
- `Houssemamor/STS2-Save-Editor` / `Kelevrust/sts2-save-editor`：外部存档编辑器，无局内战斗沙盒能力。
- `Gennadiyev/STS2MCP` / `CharTyr/STS2-Agent`：通过 HTTP/MCP 暴露局内状态供外部 AI 驱动，偏向自动化 Agent。
- `NoTimeToDie`（NexusMods）：提供 0.1×–10× 变速与快速重读。

---

## 二、开源项目复用评估（方案 A / B / C 对比）

| 评估维度 | 方案 A：直接使用现有 MOD（Dojo + KitLib） | 方案 B：在 Dojo 或 KitLib 上开发轻量扩展/兼容层 | **方案 C：参考 MIT 实现，独立开发 Spire Lab（推荐）** |
| --- | --- | --- | --- |
| **功能覆盖度** | 覆盖单场战斗重放、RNG 锁定、变速/跳动画、基础战斗统计；**完全缺失**战前主动快照、卡牌实例血缘追踪、历史决策分叉、原版随机选秀 | 需同时耦合 Dojo（无外部扩展 API）与 KitLib（体量庞大、含大量 Replay/MCP/伪联机代码），改造成本高 | 100% 精准覆盖 P0–P2 五大模块与三大闭环 |
| **v0.114.0 兼容性** | Dojo/KitLib 目标为 `0.107.x`，部分 Patch（如 `NGame.StartNewSingleplayerRun` 签名）随游戏更新频繁漂移 | 受上游更新节奏与签名变更双重牵制 | 直接面向本地 `v0.114.0` `sts2.dll` 编译，零上游阻塞 |
| **自定义角色 & 克苏恩兼容** | Dojo 支持 `ModelDb` 自定义角色，但**无法隔离** `CthunMod` 的 `CombatTelemetryLogger`（会污染 `run_logs`），也无克苏恩专属状态注入（信徒/觉醒） | 仍需另写克苏恩适配层与遥测分流 | 原生设计通用测试层 + 薄角色适配层，一等公民支持克苏恩 |
| **开发与维护成本** | 最低（但无法满足核心需求） | 中高（理解并维护两个大型外部仓库的内部约定） | **中（参考 Dojo 约 400 行核心启动/隔离模式 + KitLib 的 `CombatHistoryTailer`/`InstantMode` 思路，自研代码干净可控）** |
| **存档隔离能力** | Dojo 隔离极佳（5 个 Patch + `CombatReplayWriter`）；KitLib 侧重 Replay 历史屏蔽 | 需自行合并两者的隔离点 | 一次性集成最完整的 6 点隔离（存档/进度/敌人图鉴/录像/历史/遥测） |
| **开源许可证限制** | Dojo、KitLib 均为 **MIT**；Quick-Restart 为 **GPL v3** | 若基于 MIT 仓库衍生需保留版权声明；严禁混入 GPL v3 代码 | **MIT 允许学习、参考与按需复用片段（保留 MIT 版权声明即可）**；完全规避 GPL v3 |

> [!IMPORTANT]
> **结论**：推荐采用 **方案 C（独立开发 `SpireLab` MOD，合法借鉴 MIT 协议的 `STS2Dojo` 与 `STS2-KitLib` 已验证的底层调用序列）**。原因：`STS2Dojo` 解决的是“从历史文件重放战斗”，`STS2-KitLib` 解决的是“开发者面板/全流程录制回放/MCP”，二者均**不具备** Spire Lab 最核心的三大差异化能力——**战前主动快照采集、卡牌血缘追踪与历史决策分叉、原版规则随机选秀**；而它们最值钱的底层经验（非存档 `RunState` 启动时序、遗物/卡组注入顺序、6 处存档泄露封堵、`FastModeType.Instant` 解锁、`CombatHistory` 增量消费）本身代码量很小（合计 < 600 行），独立实现维护成本最低、对上游零依赖。

---

## 三、18.1 技术能力矩阵

| 调查能力 | STS2-KitLib (`ef7b843`) | STS2Dojo (`f13dd9b`) | 其他项目 | 原版接口 (`v0.114.0`) | 推荐实现方式 |
| --- | --- | --- | --- | --- | --- |
| **自定义角色加载** | 支持（走主菜单选人界面） | **支持**（`ModelDb.GetById<CharacterModel>`） | BaseLib 提供注册 | `ModelDb.GetById<CharacterModel>` + `Player.CreateForNewRun` | 复用原版 `ModelDb` 动态解析 + 缺失内容前置校验 `[源码证实]` |
| **独立战斗初始化** | 不支持跳过地图（`DevStartTestRunTool` 走主菜单） | **成熟支持**（跳过 `EnterAct`，直调 `EnterRoomDebug`） | — | `RunManager.SetUpNewSingleplayer(..., shouldSave: false)` + `EnterRoomDebug` | 复用 Dojo 验证的“预建 `RunState` → 注入配置 → `NRun.Create` → `EnterRoomDebug`”时序 `[源码证实]` |
| **自定义牌组** | 局内 MCP 增删卡（`DevAddCardTool`） | **成熟支持**（`Deck.Clear` + `RunState.LoadCard` + `InvokeCardAddFinished`） | Save Editor 改存档文件 | `RunState.LoadCard(SerializableCard, Player)` | 复用 `SerializableCard` + `RunState.LoadCard`（在 `NRun.Create` 前批量注入） `[源码证实]` |
| **遗物及药水配置** | 局内 MCP 增删遗物 | **成熟支持**（跳过 `AfterObtained` 防重复触发拾取效果 + 显式对齐药水上限） | Save Editor | `AddRelicInternal` / `AddPotionInternal` / `AddToMaxPotionCount` / `SavedProperties` | 复用 `DojoLoadoutApplier` 顺序；主动快照直接保留 `Relic.ToSerializable().Props` `[源码证实]` |
| **快速战斗重试** | 无一键无存档重开 | **成熟支持**（`RunManager.CleanUp()` 后按上次请求原地重建） | QuickRestart（重读 `current_run.save`，GPL v3） | `RunManager.CleanUp()` + 重建 `RunState` | 复用 `CleanUp()` + 重跑启动序列，支持“同种子重试”与“换种子重试” `[源码证实]` |
| **随机状态控制** | 录制/回放种子覆写与 RNG 检查点日志 | **成熟支持**（`SeedOverride` + `RunRng`/`PlayerRng` 计数器序列化与恢复） | — | `RunRngSet`（12 条流）+ `PlayerRngSet`（4 条流）`ToSerializable`/`LoadFromSerializable` | 直接序列化/恢复 `RunRngSet` 与 `PlayerRngSet`；`UnlockState.all` 保证池子一致 `[源码证实]` |
| **构筑快照** | 无战前主动构筑快照 | **仅事后从 `RunHistory` 推演**（缺失战前精确遗物计数器/成长牌实时值） | — | `SerializablePlayer` / `SerializableCard` / `SerializableRelic` / `SerializablePotion` | **自研主动战前采集**：在进入战斗房前抓取完整 `SerializablePlayer` + `RunRng` + `PlayerOdds` + 血缘表 `[源码证实]` |
| **历史奖励记录** | Replay 模块录制选牌操作 | 仅读取原版 `RunHistory.CardChoices` | — | `CardReward.OnSelect` / `OnSkipped` 写入 `PlayerMapPointHistoryEntry.CardChoices` | Hook `CardReward.Populate` / `OnSelect` / `OnSkipped` 完整采集节点 ID、候选、选择/跳过 `[源码证实]` |
| **卡牌来源追踪** | 无 | 无（`RunReconstructor` 仅靠同名/升级状态模糊匹配） | — | **原版无唯一实例 ID**（`SerializableCard` 仅有 `Id`/`Upgrade`/`Enchant`/`Props`/`FloorAddedToDeck`） | **自研运行时血缘表**：`ConditionalWeakTable<CardModel, CardLineage>` 追踪唯一 `Guid` 与事件链 `[源码证实]` |
| **历史决策分叉** | 无 | 无 | — | 无 | **自研分叉引擎**：基于快照 + 奖励日志 + 血缘图，支持无冲突替换/跳过与冲突检测 `[源码证实]` |
| **原版随机选秀** | 无 | 无 | — | **`CardFactory.CreateForReward`** + **`CardReward.Populate`** + **`NCardRewardSelectionScreen`** | 脱离战斗创建非存档 `RunState`，直接循环调用原版 `CardReward` 与选牌界面 `[源码证实]` |
| **战斗加速** | **成熟支持**（`Engine.TimeScale` 1×–5× + 解锁 `FastModeType.Instant`） | 无 | NoTimeToDie（0.1×–10×） | **`FastModeType.Instant`**（`Cmd.Wait`/`CustomScaledWait` 直接跳过）+ Godot `Engine.TimeScale` | 组合 `FastModeType.Instant` 解锁 + 可选 `Engine.TimeScale`（优先推荐 `Instant` 或 2×–3×） `[源码证实]` |
| **遥测接入** | **成熟支持**（`CombatHistoryTailer` 消费 `CombatHistory.Changed`） | 无 | CthunMod 已有 `CombatTelemetryLogger` | `CombatHistory.Changed` + `Hook.*` | 通用层消费 `CombatHistory`；克苏恩直接复用/桥接 `CombatTelemetryLogger` 并加实验元数据分流 `[源码证实]` |
| **存档隔离** | 屏蔽 `RunHistoryUtilities.CreateRunHistoryEntry` | **极成熟**（`shouldSave: false` + 禁录像 + 3 处进度 Patch） | — | `SetUpNewSingleplayer(..., shouldSave: false)` + `CombatReplayWriter.IsEnabled = false` | 合并 Dojo 与 KitLib 全部隔离点（存档、进度、图鉴、历史、录像、遥测目录） `[源码证实]` |
| **克苏恩兼容性** | 未适配 | 理论上可加载角色，但无状态注入且遥测会混入 `run_logs` | — | 全部走标准 `ModelDb` 与 `CombatManager` 事件 | **高度兼容**（无跨战斗 `SavedProperty`，战斗结束自动 `Clear()`，全仓仅 1 处 `Cmd.Wait(0.08f)`） `[源码证实]` |

---

## 四、18.2 关键源码证据

### 1. 独立战斗初始化与时序约束 `[源码证实]`
- **原版源码**（`decompiled_sts2` v0.114.0）：
  - [RunManager.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Runs/RunManager.cs#L349) `RunManager.SetUpNewSingleplayer(RunState state, bool shouldSave, DateTimeOffset? dailyTime = null)`：设置 `ShouldSave = shouldSave`。
  - [RunManager.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Runs/RunManager.cs#L1192) `RunManager.EnterRoomDebug(RoomType roomType, MapPointType pointType, AbstractModel? model, bool showTransition)`：传入具体 `EncounterModel` 时短路地图与幕数查找，直接进入战斗房。
- **STS2Dojo 源码**（commit `f13dd9b`）：
  - `STS2DojoCode/DojoLaunch.cs`：`LaunchInternal()` 完整链路为：`RunManager.CleanUp()` → `RunState.CreateForNewRun(..., UnlockState.all, seed)` → `SetUpNewSingleplayer(runState, shouldSave: false)` → `FixActForEncounter`（修正 `CurrentActIndex` 与幕变体，否则 Act 2/3 Boss BGM 静默失败且 `_rooms` 为空会抛异常）→ `CombatReplayWriter.IsEnabled = false` → `PreloadManager.LoadRunAssets / LoadActAssets` → `FinalizeStartingRelics()` → `RunManager.Launch()` → **`mutate(runState)`（必须在 `NRun.Create` 之前执行，否则 `NRelicInventory` 后加的遗物 `alpha=0` 不可见）** → `RestoreRngCounters` → `SetCurrentScene(NRun.Create(runState))` → `EnterRoomDebug(...)`。
  - `STS2DojoCode/DojoLoadoutApplier.cs`：`Apply()` 中明确注释：**加载卡牌必须走 `runState.LoadCard(card, player)`**（直接 `CardModel.FromSerializable` 会导致 `CardModel.Owner == null` 引发 NRE）；加载遗物走 `player.AddRelicInternal(RelicModel.FromSerializable(relic), -1, silent: true)` 且**刻意不调用 `AfterObtained()`**（防止重复加血上限、重复升级或弹选牌窗），随后显式通过 `AddToMaxPotionCount` / `SubtractFromMaxPotionCount` 对齐药水上限。

### 2. 存档、进度、历史与录像隔离 `[源码证实]`
即便传入 `shouldSave: false`，原版仍有 **4 处绕过 `ShouldSave` 的泄露点**：
1. `CombatReplayWriter` 写 `replays/latest.mcr` → 启动后立即置 `RunManager.Instance.CombatReplayWriter.IsEnabled = false`（Dojo `DojoLaunch.cs:175`）。
2. `SaveManager.SaveProgressFile()` 与 `SaveManager.UpdateProgressAfterCombatWon(...)` 在胜利时无条件写入进度文件与内存进度（Dojo `DojoCombatEndPatches.cs:61-76`）。
3. `RunManager.CheckUpdateEnemyDiscoveryAfterLoss(...)`（[RunManager.cs:1842,1901](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Runs/RunManager.cs#L1842)）在战败时无条件更新敌人图鉴（Dojo `DojoCombatEndPatches.cs:80-85`）。
4. `RunHistoryUtilities.CreateRunHistoryEntry(...)` 写爬塔历史文件（KitLib `SuppressReplayRunHistoryPatch.cs:18-27`）。
5. 额外：`NCombatUi.OnCombatWon` 与 `NRun.ShowGameOverScreen` 需按实验标记拦截（Dojo `DojoCombatEndPatches.cs:25-57`），避免胜负后流向普通奖励界面或结算页；`AchievementsHelper`（[AchievementsHelper.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Achievements/AchievementsHelper.cs)）在 v0.114.0 中当前为空方法，但仍应在隔离层预留防护。

### 3. 序列化模型与卡牌唯一身份缺口 `[源码证实]`
- [SerializablePlayer.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Saves.Runs/SerializablePlayer.cs#L10-L90)：完整包含 `CharacterId`、`CurrentHp`、`MaxHp`、`MaxEnergy`、`MaxPotionSlotCount`、`Gold`、`BaseOrbSlotCount`、`Deck`、`Relics`、`Potions`、`Rng`、`Odds`、`RelicGrabBag`、`ExtraFields`、`UnlockState`。
- [SerializableCard.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Saves.Runs/SerializableCard.cs#L13-L33)：仅包含 `Id`、`CurrentUpgradeLevel`、`Enchantment`、`Props`（`SavedProperties`）、`FloorAddedToDeck`。**确认原版不存在稳定的卡牌实例 UUID**。
- [CardReward.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Rewards/CardReward.cs#L301-L327)：`OnSelect()` 与 `OnSkipped()` 均将全部候选项以 `CardChoiceHistoryEntry(card, wasPicked)` 写入 `CurrentMapPointHistoryEntry.GetEntry(player.NetId).CardChoices`。

### 4. 原版随机选秀与概率状态 `[源码证实]`
- [CardFactory.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Factories/CardFactory.cs#L91-L111) `CreateForReward(Player, int cardCount, CardCreationOptions)`：
  - 调用 `Hook.ModifyCardRewardCreationOptions`（遗物修改选项）；
  - 通过 `options.GetPossibleCards(player)` + `FilterForRun(player.RunState, ...)` 过滤解锁状态与联机牌约束；
  - 通过 `RollForRarity` 调用 `player.PlayerOdds.CardRarity.Roll(...)`（[CardRarityOdds.cs:82-94](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Odds/CardRarityOdds.cs#L82-L94)，动态偏移从 `-0.05` 起步，未出稀有每次 `+0.01`/高进阶 `+0.005` 上限 `0.40`，出稀有重置 `-0.05`；区分 `RegularEncounter`/`EliteEncounter`/`BossEncounter`/`Shop`）；
  - 调用 `RollForUpgrade`（[CardFactory.cs:293-310](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Factories/CardFactory.cs#L293-L310)，按 `CurrentActIndex * UpgradedCardOddScaling` 与 `Hook.ModifyCardRewardUpgradeOdds` 判定升级）；
  - 调用 `Hook.TryModifyCardRewardOptions`（遗物二次修改）。
- [CardReward.cs:115-201](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Rewards/CardReward.cs#L115-L201)：支持传入任意 `CardCreationOptions`、`cardCount` 与 `Player`，调用 `Populate()` 即可脱离战斗生成原版奖励，并直接调 `NCardRewardSelectionScreen.ShowScreen(_cards, cardRewardOption)` 复用原版选牌界面。

### 5. 随机种子与多条独立 RNG 流 `[源码证实]`
- [RunRngSet.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Runs/RunRngSet.cs#L11-L180)：包含 **12 条独立流**：`UpFront`、`Shuffle`、`UnknownMapPoint`、`CombatCardGeneration`、`CombatPotionGeneration`、`CombatCardSelection`、`CombatEnergyCosts`、`CombatTargets`、`MonsterAi`、`Niche`、`CombatOrbs`、`TreasureRoomRelics`。
- [PlayerRngSet.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Random/PlayerRngSet.cs#L9-L101)：包含 **4 条独立流**：`Rewards`、`Shops`、`Transformations`、`NonCombatGeneration`。
- 两者均原生实现 `ToSerializable()` / `LoadFromSerializable()`。
- **关键确定性边界**：
  - 洗牌（`Shuffle`）与敌人 AI（`MonsterAi`）互相隔离，但**修改卡牌数值/效果后，若改变了抽牌次数、随机目标次数或衍生牌次数，会改变对应流（如 `Shuffle` / `CombatTargets` / `CombatCardGeneration`）的消耗步数**，从而使后续随机序列分叉（这是算法本质，必须在报告和 UI 中明确标注，不能宣称改牌后全程 100% 同序列）。
  - 遭遇怪物编组 RNG：若不调用 `encounter.DebugRandomizeRng()`，原版由 `runState.Rng.Seed + TotalFloor + hash(encounterId)` 确定性派生（Dojo `DojoLaunch.cs:130-137`）。

### 6. 游戏加速机制 `[源码证实]`
- [Cmd.cs](file:///D:/antigravity/cthun/decompiled_sts2/MegaCrit.Sts2.Core.Commands/Cmd.cs#L36-L87)：
  - `Cmd.Wait(seconds)` 与 `Cmd.CustomScaledWait(fastSeconds, standardSeconds)` 均检查 `SaveManager.Instance.PrefsSave.FastMode != FastModeType.Instant`；在 `Instant` 模式下**直接跳过等待返回已完成 Task**，不改变 `await` 链路顺序与 RNG 调用次数；
  - 非 `Instant` 模式下使用 Godot `SceneTree.CreateTimer(seconds)`，原生受 `Engine.TimeScale` 倍率缩放。
- KitLib `InstantModeUnlockPatch.cs`：通过 Harmony Transpiler 移除 `NGame.GameStartup` 中非编辑器构建将 `FastModeType.Instant` 强制降级为 `Fast` 的分支。

### 7. 克苏恩 MOD 现行源码核查 `[源码证实]`
- **角色与基础配置**（[CthunCharacter.cs](file:///D:/antigravity/cthun/CthunMod/Character/CthunCharacter.cs)）：继承 `BaseLib.Abstracts.PlaceholderCharacterModel`，75 血 / 3 费 / 10 张初始牌 / 初始遗物 `AltarOfAThousandEyes`；专属池为 `CthunCardPool`、`CthunRelicPool`、`CthunPotionPool`。
- **战斗状态与清理**（[ModEntry.cs](file:///D:/antigravity/cthun/CthunMod/ModEntry.cs)、[CultistFormationManager.cs](file:///D:/antigravity/cthun/CthunMod/Combat/CultistFormationManager.cs)、[CultistFormationEffects.cs](file:///D:/antigravity/cthun/CthunMod/Combat/CultistFormationEffects.cs)）：
  - 信徒阵型、行动权限、觉醒层数（`Awakening`）、预兆部署（`OmenDeployments`）、延迟召唤队列（`DelayedSummons`）全部保存在 `CultistFormationManager.Formations`（`Dictionary<Player, CultistFormationState>`，校验 `state.Combat == player.Creature.CombatState`）；
  - `ModEntry.Initialize()` 已注册 `CombatManager.Instance.CombatEnded += _ => CultistFormationManager.Clear()`；
  - **跨战斗持久状态检查**：全仓 0 个 `[SavedProperty]`；所有专属遗物（[AltarOfAThousandEyes.cs](file:///D:/antigravity/cthun/CthunMod/Relics/AltarOfAThousandEyes.cs)、[CthunRelics.cs](file:///D:/antigravity/cthun/CthunMod/Relics/CthunRelics.cs)）的内部追踪器均在 `BeforeCombatStart` / `AfterCombatEnd` 重置。
  - **异步等待检查**：全仓战斗逻辑仅 [CultistFormationManager.cs:501](file:///D:/antigravity/cthun/CthunMod/Combat/CultistFormationManager.cs#L501) 有一处 `await Cmd.Wait(0.08f)`（多段攻击间隔），**无任何依赖动画信号回调阻塞结算的逻辑**。
  - **录像暂停副作用检查**（[DriveCultistsAction.cs:73-90](file:///D:/antigravity/cthun/CthunMod/Combat/DriveCultistsAction.cs#L73-L90)）：仅当 `CombatReplayWriter.IsEnabled == true` 时记录 `_pausedReplay` 并在 `RoomExited`/`CleanUp` 恢复。沙盒启动即设 `IsEnabled = false`，不会误触发恢复。
- **现有遥测系统**（[CombatTelemetryLogger.cs](file:///D:/antigravity/cthun/CthunMod/Telemetry/CombatTelemetryLogger.cs)、[CombatTelemetryPatch.cs](file:///D:/antigravity/cthun/CthunMod/Patches/CombatTelemetryPatch.cs)、[TelemetryOutput.cs](file:///D:/antigravity/cthun/CthunMod/Telemetry/TelemetryOutput.cs)）：
  - 已通过 `RunManager.Launch` / `OnEnded` / `CleanUp` 与 15+ 个 `Hook.*` Patch 完整记录回合、出牌、实际支付费用、觉醒阈值达成回合、信徒召唤/溢出/死亡/分型伤害、献祭与未利用生命、敌人剩余血量、药水与卡牌奖励；
  - 输出至 `D:\antigravity\cthun\run_logs\cthun_telemetry_<seed>_<ts>.jsonl` 与 `.md`。
  - **隔离注意点**：该日志器会监听**所有**单人克苏恩对局，因此 Spire Lab 必须对沙盒实验提供输出目录重定向与实验元数据注入（否则实验战斗会混入正常爬塔日志）。

---

## 五、18.3 技术风险清单

| 风险分类 | 具体项目 | 证据等级 | 说明与缓解策略 |
| --- | --- | --- | --- |
| **已有成熟实现（MIT 可参考）** | 非存档独立战斗启动（`SetUpNewSingleplayer` + `EnterRoomDebug` + `NRun.Create` 前置注入） | `[源码证实]` | 直接复用 STS2Dojo 验证过的时序与 `FixActForEncounter` |
| **已有成熟实现（MIT 可参考）** | 存档/进度/图鉴/历史/录像 5 点隔离 | `[源码证实]` | 合并 Dojo + KitLib 隔离 Patch，以 `SpireLabRunRegistry` 精确门控 |
| **已有成熟实现（MIT 可参考）** | 通用战斗指标采集（`CombatHistory.Changed`） | `[源码证实]` | 参考 KitLib `CombatHistoryTailer`，并补充未利用格挡/前 3 回合失血统计 |
| **可直接复用原版接口** | 随机选秀生成与选牌 UI（`CardFactory.CreateForReward` + `CardReward` + `NCardRewardSelectionScreen`） | `[源码证实]` | 脱离战斗创建非存档 `RunState` 后直接驱动原版奖励管线 |
| **可直接复用原版接口** | 多流 RNG 序列化/恢复（`RunRngSet` + `PlayerRngSet`） | `[源码证实]` | 直接保存/恢复 `SerializableRunRngSet` 与 `SerializablePlayerRngSet` |
| **需要轻量 Patch 或扩展** | 解锁 `FastModeType.Instant` + `Engine.TimeScale` 倍速 | `[源码证实]` + 需 `[实机验证]` | 参考 KitLib `InstantModeUnlockPatch`；退出实验/回主菜单时强制复原 `TimeScale = 1f` 与原 `FastMode` |
| **需要轻量 Patch 或扩展** | 克苏恩遥测分流与实验元数据注入 | `[源码证实]` | 在 Spire Lab 侧通过轻量 Harmony Patch 重定向 `TelemetryOutput` 路径/文件名，或与 `CthunMod` 约定一个极简可选回调接口（不污染业务代码） |
| **需要自行开发** | 战前主动构筑快照采集与样本库管理 | `[源码证实]` | 在 `RunManager` 进入战斗房前抓取 `SerializablePlayer` + `RunRng` + `PlayerOdds` + 血缘表，版本化 JSON 存储 |
| **需要自行开发** | 卡牌实例血缘追踪（`CardLineage`）与历史决策分叉引擎 | `[源码证实]` | 用 `ConditionalWeakTable<CardModel, Guid>` 挂接 `CardPileCmd.Add` / `CardCmd.Upgrade` / 删牌 / 复制 / 变化 / 附魔；首版优先支持无冲突替换与跳过，复杂冲突（如已升级/复制/删牌）显式检测并阻断或提示 |
| **需要自行开发** | 战中机制测试辅助（设能量/手牌/敌血/能力/克苏恩信徒与觉醒） | `[源码证实]` | 通用项走原版 `PlayerCmd`/`CardPileCmd`/`PowerCmd`/`CreatureCmd`；克苏恩项通过适配层调用 `CultistFormationManager`（因后者为 `internal`，可经反射或 `InternalsVisibleTo("SpireLab")` 访问） |
| **需要实机验证** | 连续重复战斗（10+ 次 `CleanUp` → 重建）是否出现 Godot 节点泄漏、音频残留或 `CthunMod` 视觉 Patch 缓存异常 | `[合理推测]` | 实验 C 重点验证 `CultistVisualPatch`、`FormationLayoutPatch`、`DriveButtonVisual` 在多次原地重启后的状态 |
| **需要实机验证** | `FastModeType.Instant` + 高倍 `Engine.TimeScale` 下克苏恩集体驱使、多段攻击、殉道连锁与死亡事件一致性 | `[合理推测]` | 实验 G 通过同种子 1× vs Instant/3× 配对出牌校验遥测完全一致 |
| **暂时无法可靠实现（P0–P1 不承诺）** | 跨版本自动语义迁移（卡牌 ID 改名/机制大改后自动转换） | `[源码证实]` | 仅做严格校验（参考 `DojoContentEligibility`）：缺失 ID 明确报错/高亮，**严禁静默删除** |
| **暂时无法可靠实现（P0–P1 不承诺）** | 修改卡牌效果后的跨版本 100% RNG 同序列 | `[源码证实]` | 仅能保证初始 RNG 状态一致；后续消费步数变化导致的分叉须在报告中明示 |

---

## 六、18.4 推荐架构设计

### 1. 工程形态与依赖
- **独立 MOD 工程**：`SpireLab`（`net9.0`，`has_dll: true`，`affects_gameplay: false` 或按需标记），直接引用 `sts2.dll`、`0Harmony.dll`、`GodotSharp.dll`；**不强依赖 `STS2Dojo` 或 `STS2-KitLib`**，对 `CthunMod` 保持**软依赖（运行时检测加载）**，保证兼容原版角色与其他自定义角色。

### 2. 分层模块边界
```mermaid
flowchart TD
    UI["实验交互层（控制台命令 + 轻量 Godot 面板）"] --> Core
    subgraph Core["SpireLab 通用测试层（角色无关）"]
        Sandbox["CombatSandboxRunner\n(非存档 RunState 启动 / Loadout 注入 / 重试)"]
        Isolation["IsolationGuard\n(6 点存档/进度/图鉴/历史/录像/遥测隔离)"]
        Snapshot["SnapshotStore & Collector\n(战前自动采集 / 版本校验 / 样本库检索)"]
        Lineage["CardLineageTracker & BranchEngine\n(实例 UUID 追踪 / 奖励记录 / 局部反事实分叉)"]
        Draft["DraftLabRunner\n(复用 CardFactory + CardReward + 原版选牌 UI)"]
        Speed["SpeedController\n(FastModeType.Instant + Engine.TimeScale)"]
        Telemetry["UnifiedTelemetryHub\n(CombatHistory 通用指标 + JSON/MD 导出)"]
    end
    Core --> Adapter["ICharacterLabAdapter（角色适配接口）"]
    Adapter --> Vanilla["VanillaAdapter（默认实现）"]
    Adapter --> Cthun["CthunLabAdapter（运行时探测 CthunMod）"]
```

### 3. 核心机制设计要点
- **数据存储方案**（独立目录，与正式存档完全隔离）：
  - 根目录：`%AppData%/SlayTheSpire2/spire_lab/`（或开发期配置重定向到 `D:\antigravity\cthun\spire_lab_data\`）：
    - `snapshots/<run_id>/<snapshot_id>.json`（原始快照，**只读不可覆盖**）
    - `branches/<snapshot_id>/<branch_id>.json`（派生分叉构筑，记录 `parent_snapshot_id` 与 `diff`）
    - `drafts/<draft_id>.json`（随机选秀样本，标记 `blind` 自然选秀 / `targeted` 针对性选秀）
    - `experiments/<experiment_id>.jsonl` & `.md`（遥测结果，绑定 `snapshot_id`/`branch_id`/`mod_version`/`game_version`/`seed`）
- **战前快照采集与恢复**：
  - 正常爬塔时，在 `RunManager.EnterRoom` 进入 `CombatRoom` 之前（`CombatSetUp` 前一拍）抓取：`SerializablePlayer`（含 `Deck`/`Relics.Props`/`Potions`/`Odds`/`Rng`）、`RunRngSet`、当前幕/层/遭遇 ID、`CardLineage` 映射、截至本层的全部 `RewardRecord`；
  - 恢复时先跑 `ContentEligibilityValidator`（校验角色/遭遇/牌/遗物/药水是否全部可在 `ModelDb` 解析），缺项直接弹窗/日志拒绝，**绝不静默丢弃**；随后经 `SandboxRunner` 在 `NRun.Create` 前注入状态。
- **卡牌血缘追踪与历史决策分叉**：
  - 局内用 `ConditionalWeakTable<CardModel, Guid>` 给每张进入 `Deck` 的 `CardModel` 绑定 `instance_uid`；Hook 选牌（`CardReward.OnSelect`）、升级（`CardCmd.Upgrade`）、删牌（`CardPileCmd.RemoveFromDeck`）、变化（`CardCmd.Transform`）、附魔（`CardCmd.Enchant`）记录事件链；
  - 分叉时定位目标 `reward_node_id` 对应的 `picked_instance_uid`：
    - 若该 `instance_uid` 后续**无升级/复制/变化/附魔/删除事件**：直接替换为该次奖励的另一候选卡或删除（跳过），生成新 `branch_id`；
    - 若存在后续依赖事件：P1 阶段**明确列出冲突事件链并拒绝静默修改**；P2 阶段提供“合法继承升级 / 取消后续操作 / 重新指定目标”三种显式策略。
- **随机选秀（Draft Lab）**：
  - 创建隔离非存档 `RunState`（选定角色、进阶、种子、目标幕数 `CurrentActIndex` 以复现升级率），不进入地图；
  - 按配置的奖励序列（如普通/精英/Boss 序列）循环构造 `new CardReward(options, 3, player)` → `Populate()` → `NCardRewardSelectionScreen.ShowScreen`；
  - 选秀结束后按预设预算开放升级/删牌/加遗物步骤，保存为 `source = "draft"` 的构筑快照，一键导入战斗沙盒或进入历史分叉。
- **克苏恩适配层（`CthunLabAdapter`）**：
  - **状态读取/注入**：通过极简反射（或在 `CthunMod.csproj` 仅加一行 `InternalsVisibleTo("SpireLab")`）访问 `CultistFormationManager`（召唤指定信徒、设信徒血量/就绪状态、直接增减 `Awakening`）；
  - **遥测桥接**：实验局期间拦截/重定向 `CthunMod.Telemetry.TelemetryOutput` 输出到 `spire_lab_data/experiments/` 并附加 `experiment_id`、`snapshot_id`、`branch_id`、`sample_source` 头信息，**零侵入修改克苏恩核心战斗逻辑**。

---

## 七、18.5 最小可行性验证计划（实验 A–H）

> **说明**：本轮为纯技术调研与方案设计阶段，未启动游戏客户端，以下 8 项实验均已明确实施路径、通过标准与观测风险，待进入 P0 开发后按序执行实机验证。

| 实验 | 目标 | 具体实施路径 | 通过标准（可量化） | 重点风险 |
| --- | --- | --- | --- | --- |
| **实验 A** | 原版角色 + 指定牌组直进独立真实战斗 | 控制台命令 `lab fight IRONCLAD <encounter> <preset>`，走 `SetUpNewSingleplayer(..., false)` → `NRun.Create` 前注入指定 12 张牌（含升级/附魔）+ 2 个遗物 + 1 瓶药水 → `EnterRoomDebug` | 成功进入战斗，牌组/遗物图标（alpha=1）/药水/血量/敌人完全匹配，正常打完 1 场无异常 | `NRelicInventory` 图标不可见、`LoadCard` 漏设 `Owner` |
| **实验 B** | 克苏恩独立战斗核心机制闭环 | 同路径加载 `CthunCharacter` + 指定含召唤/驱使/献祭/殉道/觉醒牌的构筑进入战斗 | `AltarOfAThousandEyes` 战前自动召 1 就绪仆从；驱使按钮/阵型/献祭/殉道/觉醒 4/8/12 阈值触发与正常爬塔完全一致 | `PlaceholderCharacterModel` 资源预加载、视觉 Patch 在跳过地图时的空引用 |
| **实验 C** | 同种子连续重试与状态清理 | 固定 `seed` 与 `RunRng`/`PlayerRng` 计数器，连续执行 5 次“开战 → 召唤/驱使/叠觉醒 → `lab retry`” | 5 次开局起手 5 张牌、敌人首回合意图完全一致；无上一局残留信徒、觉醒归 0、无重复音乐/报错 | `CultistFormationManager` / `DriveCultistsAction._pausedReplay` / UI 节点残留 |
| **实验 D** | 正常爬塔自动采快照并导入沙盒 | 正常开局爬塔至第 3 层战斗，自动触发战前快照写入 JSON；退出后用 `lab load <snapshot_id>` 导入沙盒 | 快照含完整牌组/遗物 `Props`/药水/HP/金币/`RunRng`/`PlayerRng`/`PlayerOdds`；导入沙盒后起手牌与原战一致 | `EnterRoom` 钩子时机过晚导致已消耗战前 RNG |
| **实验 E** | 历史奖励记录与局部反事实分叉 | 在实验 D 中记录第 1 层 3 选 1 奖励及选牌 `instance_uid`；基于第 3 层快照执行 `lab branch <snap> <reward_id> <alt_or_skip>` | 原始快照文件 SHA256 不变；生成独立 `branch_id` 文件且仅替换目标牌；对已升级牌尝试替换时正确报冲突并拒绝 | 同名多张牌误删/误替换（验证 `CardLineage` 精确度） |
| **实验 F** | 脱离战斗连续调用原版随机选秀 | 创建非存档 `RunState`（克苏恩，固定种子），不进战斗连续生成 10 次原版 `CardReward`（含普通/精英/Boss） | 出现稀有度分布符合 `CardRarityOdds` 动态偏移规律；Act 2/3 出现升级牌；同种子重复运行生成完全一致的 10 组候选牌 | `CardReward` 内部依赖 `CurrentMapPointHistoryEntry` 为空时抛 NRE（需预建虚拟 HistoryEntry） |
| **实验 G** | 战斗加速一致性验证 | 固定种子 + 克苏恩多信徒构筑，分别在 `1× Normal` 与 `Instant + 3× TimeScale` 下执行完全相同的出牌与集体驱使序列 | 两局遥测 JSONL 中每回合伤害、格挡、信徒死亡数、觉醒变化、剩余血量 100% 一致；无卡死/丢事件 | `Cmd.Wait` 跳过后 UI 焦点或驱动按钮状态未及时刷新 |
| **实验 H** | 正式存档/统计/图鉴/日志零污染 | 实验前备份并记录正式 `current_run.save`、`progress.save`、`history/`、`replays/latest.mcr`、`run_logs/` 哈希；跑完实验 A–G 后比对 | 上述所有正式文件哈希与修改时间均未变化；仅 `spire_lab_data/` 新增实验文件 | 漏拦截的进度/历史写入点，或 `CthunMod` 遥测未重定向 |

---

## 八、18.6 开发工作量评估与实施顺序建议

> 以单名熟悉 STS2/C# 的开发者（或 AI 辅助开发）估算有效开发人日：

| 阶段 / 模块 | 预估工作量 | 技术复杂度 | 是否为瓶颈 | 核心难点说明 |
| --- | --- | --- | --- | --- |
| **P0：最小可行性验证（实验 A–H 骨架 + 隔离）** | 2–3 天 | 中 | 否 | 已有 Dojo/KitLib 源码证据，主要是 v0.114.0 适配与 8 项实机验证 |
| **P1-1：基础战斗沙盒（配置加载/同种子重试/战中状态注入）** | 3–4 天 | 中 | 否 | `SandboxRunner` + `LoadoutApplier` + 克苏恩信徒/觉醒注入命令 |
| **P1-2：战前快照采集与恢复 + 版本兼容校验** | 2–3 天 | 中 | 否 | `EnterRoom` 采集时机、`SerializablePlayer` 扩展封装与缺失 ID 强校验 |
| **P1-3：卡牌血缘追踪与历史决策分叉** | 4–6 天 | **高** | **核心瓶颈 1** | 需覆盖所有改牌路径（奖励/商店/事件/休息/遗物/变化/复制/附魔）才能保证血缘不断链；冲突检测规则要严谨 |
| **P1-4：原版随机选秀（Draft Lab）** | 2–3 天 | 中 | 否 | 需验证无地图房下 `CardReward` 对 `CurrentMapPointHistoryEntry` 的依赖并补齐最小上下文 |
| **P1-5：加速战斗与加速爬塔（Fast Run）** | 1.5–2 天 | 低中 | 否 | `InstantModeUnlock` + `Engine.TimeScale` + 异常退出强制复位 |
| **P1-6：统一遥测接入与样本库检索（JSON + MD）** | 3–4 天 | 中 | 否 | `CombatHistory` 通用指标 + `CthunMod` 现有遥测分流整合 + 样本元数据索引 |
| **P2：局内管理 UI（样本浏览器/分叉对比/选秀配置面板）** | 5–8 天 | **高** | **核心瓶颈 2** | Godot/STS2 原生 UI 节点构建繁琐、易随游戏版本变动；建议 **P0–P1 先用控制台命令 + 极简浮窗跑通三大闭环**，P2 再打磨图形界面 |
| **持续测试与跨游戏版本维护成本** | 每次 STS2 大更 0.5–1.5 天 | 中 | 长期项 | 主要集中在 Harmony Patch 签名校验（约 8–10 个 Patch 点） |

### 推荐开发顺序（最快跑通闭环）
1. **Milestone 0（2–3 天）**：搭建独立 `SpireLab` 工程 → 实现 6 点隔离 + `SandboxRunner` + 控制台命令 → 实机跑通 **实验 A、B、C、H**（闭环 A 雏形）。
2. **Milestone 1（4–5 天）**：接入战前快照采集 + 遥测分流（复用克苏恩遥测）+ 加速控制 → 实机跑通 **实验 D、G**（**闭环 A 完整交付**，立刻开始服务克苏恩平衡测试）。
3. **Milestone 2（5–7 天）**：实现 `CardLineageTracker` + 历史奖励记录 + 无冲突分叉引擎 → 实机跑通 **实验 E**（**闭环 B 交付**）。
4. **Milestone 3（3–4 天）**：实现 `DraftLabRunner` + 构筑预算预设 → 实机跑通 **实验 F**（**闭环 C 交付**）。
5. **Milestone 4（按需迭代）**：样本库检索 UI、冲突交互式处理、A/B 配对汇总报表、原版角色对照测试。
