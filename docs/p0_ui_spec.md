# Spire Lab P0.5：原版风格游戏内点击 UI 实施方案

> **目标**：让用户完全无需敲控制台命令，通过与《杀戮尖塔 2》原版一致的界面点击完成选角色、选构筑预设、预览卡组、选敌人/进阶/种子、开战、战中快捷测试（含克苏恩加觉醒/召仆从）以及战后同种子/换种子重试。
> **硬约束**：
> 1. 仅修改/新增 `D:\antigravity\cthun\spire_lab\` 内文件；**严禁修改** `CthunMod/` 与 `CthunMod.Tests/`。
> 2. **直接复用/适配 MIT 协议的 `STS2Dojo` 原生 UI 实现**（不造轮子，保留 MIT 文件头与 `THIRD_PARTY_NOTICES.md` 更新）。
> 3. 继续保持 `has_pck: false`（纯代码驱动原生节点与复用游戏内置 `.tscn` 场景），无额外 `.pck` 依赖；界面文案支持根据 `LocManager.Instance.Language is "zhs" or "zht"` 自动切换中英文。

---

## 1. MIT 复用源（本地已克隆）
`C:\Users\ASUS\.gemini\antigravity-cli\brain\e8c522f3-09c1-47a1-9303-7ac1ae120918\scratch\repos\STS2Dojo\STS2DojoCode\`
- `DojoMainMenuPatch.cs` + `DojoNodeDuplication.cs` → 主菜单原版风格按钮注入
- `DojoScreen.cs` → `NSubmenu` 原版暗石板 + 金色主题风格、芯片按钮、ESC 返回热键处理
- `DojoDeckViewer.cs` → 直接复用游戏原版 `screens/deck_view_screen`（`NDeckViewScreen`）展示卡组
- `DojoCompletionScreen.cs` → 借用游戏原版 `screens/rewards_screen` 石质面板与标题样式构建战后弹窗

---

## 2. 新增 UI 模块清单（`spire_lab/src/SpireLab/UI/`）

### 2.1 `SpireLabNodeDuplication.cs` & `SpireLabMainMenuPatch.cs`
- 复用 `DojoNodeDuplication.ReownRecursively` 与 `DojoMainMenuPatch` 逻辑：
  - Patch `NMainMenu._Ready`，克隆 `MainMenuTextButtons/SettingsButton`（不带 Signals），置于 Settings 上方；
  - 文本显示 `尖塔实验室`（中文） / `Spire Lab`（英文）；
  - 挂接原版 `MainMenuButtonFocused` / `MainMenuButtonUnfocused` 金色聚焦光效；
  - 点击后调用 `NSpireLabScreen.Open(NGame.Instance)`。

### 2.2 `SpireLabDeckViewer.cs`
- 复用 `DojoDeckViewer.cs`（含关闭 Patch `NCardsViewScreen.OnReturnButtonPressed` 仅拦截本 MOD 托管的实例，以及临时抬升 `%InspectionContainer` 层级以支持点击看卡牌大图）；
- 点击“查看卡组 / View Deck”即可用原版 STS2 卡牌网格查看当前预设的完整牌组（含升级与附魔）。

### 2.3 `NSpireLabScreen.cs`（主实验室子菜单，继承 `NSubmenu`）
采用原版暗石板 + 金色高亮视觉体系（复刻 `DojoScreen` 色彩与原版 `MegaLabel` 样式，压入 `mainMenu.SubmenuStack`，支持 ESC 返回）：
- **左侧配置栏**：
  1. **构筑预设列表**：内置 `vanilla_basic`（铁甲战士基础验证）、`cthun_mechanics`（克苏恩核心机制验证），并自动扫描 `%AppData%/SlayTheSpire2/spire_lab/presets/*.json` 里的自定义预设文件；选中预设自动填充角色、卡组、遗物、药水、血量、金币、默认遭遇。
  2. **角色筛选/覆盖**：列出 `ModelDb.AllCharacters`（自动包含已加载的 `CthunCharacter` 与原版角色）。
  3. **敌人遭遇选择**：搜索框 + 可点击遭遇列表（从 `ModelDb.AllEncounters` 读取，置顶常用测试遭遇如 `BOWLBUGS_WEAK`、`BOWLBUGS_NORMAL`，支持按名称/ID 模糊筛选）。
  4. **战斗参数调节**：进阶等级 `- / +`（0–20）、随机种子输入框（留空为随机，提供“随机”按钮）、当前血量 / 最大血量调整。
  5. **底部返回按钮**（绑定原版取消/ESC 热键）。
- **右侧构筑预览与操作区**：
  1. 构筑摘要卡：显示当前角色、遭遇、HP/MaxHP、金币、进阶、种子、牌组张数、遗物列表、药水列表。
  2. 系统状态条：显示 6 点隔离状态与 `CthunReflectionAdapter.Status` 自检结果。
  3. 操作按钮区：
     - **「查看卡组 / View Deck」**：调用 `SpireLabDeckViewer.TryOpen(...)` 打开原版卡组浏览界面；
     - **「保存为预设 / Save Preset」**：将当前调整后的参数与构筑存为 JSON 到 `%AppData%/SlayTheSpire2/spire_lab/presets/` 并刷新列表；
     - **「开始战斗 / Start Combat」**（金色主按钮）：调用 `SpireLabLauncher.LaunchPreset(...)` 直接进入真实战斗。

### 2.4 `SpireLabCompletionScreen.cs`（战后原版石板弹窗）
- 复用 `DojoCompletionScreen.cs` 的 `screens/rewards_screen` 原版石质面板提取与安全兜底（`TryBuildRewardScreenChrome` + `BuildPlainChrome`）以及 tooltip 防护结构；
- 在 `SpireLabIsolationPatches.cs` 的 `LabSkipRewardsPatch`（胜）与 `LabSkipGameOverPatch`（负）中自动弹出 `SpireLabCompletionScreen.Show(won: true/false)`；
- 提供 4 个原版风格大按钮：
  1. **同种子重试 / Retry (Same Seed)** → `SpireLabLauncher.TryAgain(freshSeed: false)`
  2. **换种子重试 / Retry (New Seed)** → `SpireLabLauncher.TryAgain(freshSeed: true)`
  3. **返回实验室 / Return to Spire Lab** → 返回主菜单后自动打开 `NSpireLabScreen`
  4. **返回主菜单 / Main Menu** → 返回主菜单

### 2.5 `SpireLabInCombatBar.cs`（战中可折叠快捷条）
- 仅在 `SpireLabRunRegistry.IsCurrentRunLab()` 为 `true` 时挂载到战斗场景右上/左上角（默认紧凑折叠或单行小条，不遮挡手牌、能量与敌人）；
- 提供一键点击按钮：
  - **同种子重试**、**换种子重试**、**返回实验室**；
  - 若当前为克苏恩且 `CthunReflectionAdapter` 自检通过，额外显示实时状态（`觉醒 X | 仆从 Y`）以及 **「+1 仆从」**、**「+4 觉醒」** 按钮（直接调用 `CthunReflectionAdapter`）。

---

## 3. 验收标准
1. `dotnet build D:\antigravity\cthun\spire_lab\src\SpireLab\SpireLab.csproj -c Release` **0 Warning / 0 Error**。
2. `dotnet test D:\antigravity\cthun\spire_lab\tests\SpireLab.Tests\SpireLab.Tests.csproj` 全部通过（补充预设目录扫描/保存与 UI 辅助纯逻辑测试）。
3. 确认 `CthunMod/` 与 `CthunMod.Tests/` 零改动。
4. 更新 `spire_lab/README.md` 与 `spire_lab/THIRD_PARTY_NOTICES.md`，说明可视化 UI 使用路径。
