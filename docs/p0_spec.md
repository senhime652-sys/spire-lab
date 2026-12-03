# Spire Lab P0（Milestone 0）实施方案

> **定位**：验证独立战斗沙盒、克苏恩纯外部反射适配、同种子重试清理、以及正式存档/进度/历史/录像/遥测零污染（对应调研报告中的 **实验 A、B、C、H**）。
> **硬约束**：
> 1. 所有代码与工程文件全部建在 `D:\antigravity\cthun\spire_lab\` 下（自包含，后续可整体迁出为独立项目）。
> 2. **严禁修改** `D:\antigravity\cthun\CthunMod\`、`CthunMod.Tests\` 或原版游戏目录中的任何文件。
> 3. **禁止重复造轮子**：直接按 **MIT 协议**复用/适配已克隆到本地的 `STS2Dojo` 与 `STS2-KitLib` 核心文件，并在 `spire_lab/THIRD_PARTY_NOTICES.md` 保留两者的完整 MIT 版权声明；**严禁复制** GPL v3 的 `StS2-Quick-Restart` 任何代码。
> 4. 对 `CthunMod` 一律采用 **纯外部反射 + 启动自检**，无编译期依赖。

---

## 1. 参考源码与依赖路径

- **本地 STS2 游戏程序集（`v0.114.0`）**：`D:\game\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64\`（`sts2.dll`、`0Harmony.dll`、`GodotSharp.dll`）
- **本地反编译参考**：`D:\antigravity\cthun\decompiled_sts2\`
- **本地克苏恩源码（只读参考，禁止修改）**：`D:\antigravity\cthun\CthunMod\`
- **MIT 开源复用源（本地已克隆）**：
  - `STS2Dojo`（commit `f13dd9b`, MIT）：`C:\Users\ASUS\.gemini\antigravity-cli\brain\e8c522f3-09c1-47a1-9303-7ac1ae120918\scratch\repos\STS2Dojo`
  - `STS2-KitLib`（commit `ef7b843`, MIT）：`C:\Users\ASUS\.gemini\antigravity-cli\brain\e8c522f3-09c1-47a1-9303-7ac1ae120918\scratch\repos\STS2-KitLib`

---

## 2. 工程结构（全部位于 `D:\antigravity\cthun\spire_lab\`）

```text
spire_lab/
├── README.md
├── THIRD_PARTY_NOTICES.md          # 保留 STS2Dojo 与 STS2-KitLib 的完整 MIT 许可证声明
├── docs/
│   ├── phase1_research_report.md
│   └── p0_spec.md
├── src/SpireLab/
│   ├── SpireLab.csproj             # net9.0, 引用 sts2.dll / 0Harmony.dll / GodotSharp.dll
│   ├── SpireLab.json               # id: SpireLab, min_game_version: 0.114.0, has_dll: true, has_pck: false
│   ├── ModEntry.cs                 # [ModInitializer], Harmony PatchAll, 启动 CthunReflectionAdapter 自检
│   ├── Core/
│   │   ├── SpireLabRunRegistry.cs          # 复用适配 STS2Dojo/DojoRunRegistry.cs
│   │   ├── SpireLabIsolationPatches.cs     # 合并适配 STS2Dojo/DojoCombatEndPatches.cs + KitLib/SuppressReplayRunHistoryPatch.cs
│   │   ├── SpireLabContentEligibility.cs   # 复用适配 STS2Dojo/DojoContentEligibility.cs + LiveDojoContentResolver.cs
│   │   ├── SpireLabLoadoutApplier.cs       # 复用适配 STS2Dojo/DojoLoadoutApplier.cs
│   │   ├── SpireLabLauncher.cs             # 复用适配 STS2Dojo/DojoLaunch.cs（支持同种子/换种子重试与快照抓取）
│   │   └── SpireLabLoadoutPreset.cs        # 轻量 JSON 构筑配置模型 + 内置 Exp A / Exp B 预设
│   ├── Adapters/
│   │   └── CthunReflectionAdapter.cs       # 纯外部反射 + 启动自检 + 沙盒期 TelemetryOutput 分流/屏蔽
│   └── Console/
│       └── SpireLabConsoleCommands.cs      # 参考 STS2Dojo/DojoConsoleCmd.cs 实现控制台命令
└── tests/SpireLab.Tests/
    ├── SpireLab.Tests.csproj               # xUnit/MSTest 或轻量测试工程
    └── P0ContractTests.cs                  # 验证预设解析、内容缺失校验、反射目标符号对齐
```

---

## 3. 各模块具体要求

### 3.1 MIT 复用与 `v0.114.0` 适配（`Core/`）
- **`SpireLabRunRegistry`**：直接基于 `STS2DojoCode/DojoRunRegistry.cs` 适配，管理 `HashSet<RunState>` 并在 `RunManager.CleanUp` Prefix 自动注销。
- **`SpireLabIsolationPatches`**：合并 `STS2DojoCode/DojoCombatEndPatches.cs`（拦截 `NCombatUi.OnCombatWon`、`NRun.ShowGameOverScreen`、`SaveManager.SaveProgressFile`、`SaveManager.UpdateProgressAfterCombatWon`、`RunManager.CheckUpdateEnemyDiscoveryAfterLoss`）与 `STS2-KitLib/.../SuppressReplayRunHistoryPatch.cs`（拦截 `RunHistoryUtilities.CreateRunHistoryEntry`），全部由 `SpireLabRunRegistry.IsCurrentRunLab()` 门控。
  - 胜/败拦截后在 P0 阶段直接打明确日志并提示可用 `lab_retry` 重试或返回主菜单（P0 不需要复杂结算 UI）。
- **`SpireLabLauncher` & `SpireLabLoadoutApplier` & `SpireLabContentEligibility`**：直接基于 `DojoLaunch.cs`、`DojoLoadoutApplier.cs`、`DojoContentEligibility.cs`、`LiveDojoContentResolver.cs` 适配到 `v0.114.0`，保留：
  - `SetUpNewSingleplayer(runState, shouldSave: false)`
  - `FixActForEncounter`
  - `CombatReplayWriter.IsEnabled = false`
  - `UnlockState.all`
  - `NRun.Create` 之前执行 `mutate`（通过 `RunState.LoadCard` 与跳过 `AfterObtained` 的 `AddRelicInternal`）
  - `TryAgain(bool freshSeed = false)`：默认沿用上次 `SeedOverride + RunRngCounters + PlayerRngCounters` 实现同种子复现，传 `freshSeed: true` 时换新种子。
- **`SpireLabLoadoutPreset`**：支持从 JSON 文件加载构筑配置（角色 ID、进阶、遭遇 ID、种子、HP/MaxHP、金币、药水上限、卡组含升级等级与附魔、遗物含 `SavedProperties`、药水），并内置两个开箱即用的测试预设：
  - `vanilla_basic`（实验 A：原版角色 `IRONCLAD` + 明确指定牌组/升级卡/遗物/药水）
  - `cthun_mechanics`（实验 B：`CthunCharacter` + 覆盖召唤/驱使/献祭/殉道/觉醒阈值的指定克苏恩牌组与初始遗物 `AltarOfAThousandEyes`；具体卡牌/遗物内部 `ModelId` 请直接核对 `D:\antigravity\cthun\CthunMod` 源码，不要猜测）

### 3.2 克苏恩纯外部反射适配（`Adapters/CthunReflectionAdapter.cs`）
- **零编译依赖**：仅在运行时扫描 `AppDomain.CurrentDomain.GetAssemblies()` 查找 `CthunMod` 程序集。
- **启动自检（`InitializeAndSelfCheck()`）**：
  - 未加载 `CthunMod` 时：记录 `CthunMod not loaded; CthunLabAdapter disabled.` 并优雅降级；
  - 已加载 `CthunMod` 时：一次性解析并缓存以下目标成员，任何一项找不到立即打 `Error` 日志（绝不静默失败）：
    1. `CthunMod.Combat.CultistFormationManager`：`Get(Player)`、`Awakening(Player)`、`Clear()`、`AddDirectAwakeningAsync(...)`、`SummonCultistsAsync<TPet>(...)`（以及 `CthunMod.Entities.BaseCultistPet` 类型）
    2. `CthunMod.Telemetry.CombatTelemetryLogger`：`StartRun(RunState, long)`（用于在 `SpireLabRunRegistry.IsCurrentRunLab()` 为 true 时隔离/重定向，防止沙盒实验写入 `D:\antigravity\cthun\run_logs\`！）
- **遥测隔离（实验 H 关键点）**：
  - 通过动态 Harmony Patch（`harmony.Patch(...)`）拦截 `CthunMod.Telemetry.CombatTelemetryLogger.StartRun`（或 `TelemetryOutput` 的目录选择）：当 `SpireLabRunRegistry.IsCurrentRunLab()` 为 `true` 时，**阻止写入正式 `run_logs/`**（P0 可先拦截 `StartRun` 或将输出重定向到 `%AppData%/SlayTheSpire2/spire_lab/experiments/`，并在日志中明确输出隔离生效提示）。
- **战中检查/辅助方法**：提供 `GetStatusSummary(Player)`（读取觉醒层数、场上信徒数）、`TryAddAwakeningAsync(Player, int)`、`TrySummonBaseCultistsAsync(Player, int, bool ready)`。

### 3.3 控制台命令（`Console/SpireLabConsoleCommands.cs`）
参考 `STS2DojoCode/DojoConsoleCmd.cs` 与 `decompiled_sts2/MegaCrit.Sts2.Core.DevConsole.ConsoleCommands/` 实现：
- `lab_fight <preset_or_json_path> [encounterId] [seed] [ascension]`：加载内置预设（`vanilla_basic` / `cthun_mechanics`）或外部 JSON 构筑直进真实战斗。
- `lab_retry [fresh]`：无参同种子原地重试（实验 C），带 `fresh` 换新种子重试。
- `lab_cthun <status|awaken <n>|summon <n>>`：通过外部反射查看/测试克苏恩信徒与觉醒状态。
- `lab_check`：输出 `SpireLab` 版本、隔离 Patch 状态及 `CthunReflectionAdapter` 自检结果。

---

## 4. 验收标准（Codex 自测必须完成）
1. `dotnet build spire_lab/src/SpireLab/SpireLab.csproj -c Release` **0 Error** 通过（指向本地 `v0.114.0` `sts2.dll`）。
2. `dotnet test spire_lab/tests/SpireLab.Tests/SpireLab.Tests.csproj` 全部通过（至少覆盖：预设 JSON 序列化/反序列化、缺失内容校验拒载、以及针对 `CthunMod` 反射目标符号的契约校验）。
3. `git status` 确认 `CthunMod/`、`CthunMod.Tests/` 没有任何改动；所有新增文件均在 `spire_lab/` 内。
4. 交付清晰的实机验证命令清单（供用户在游戏内执行实验 A、B、C、H）。
