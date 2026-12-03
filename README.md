# Spire Lab（尖塔实验室）

**[中文](#中文说明) | [English](#english)**

- **Steam Workshop / 创意工坊**：https://steamcommunity.com/sharedfiles/filedetails/?id=3849983072
- **GitHub / Issues**：https://github.com/senhime652-sys/spire-lab/issues

---

## 中文说明

面向《杀戮尖塔 2》（Slay the Spire 2, `v0.114.0`）玩家与角色 MOD 开发者的**开源、独立、零 `.pck` 依赖**单人战斗沙盒与构筑研究工具。支持原版全角色与任意已加载的第三方 MOD 角色。

---

## 核心功能

1. **独立单人战斗沙盒（零污染正式存档）**
   - 主菜单直接进入「尖塔实验室」，支持按角色严格隔离构筑预设（每个角色默认首项均为自身初始构筑）。
   - 自选敌人遭遇（支持中英文名称/ID 模糊搜索）、进阶、种子、当前/最大血量，一键开战。
   - 支持战中与战后 **同种子重试**（复现开局洗牌与敌人意图）与 **换种子重试**。
   - **7 重核心隔离**：沙盒期间拦截胜利结算、失败结算、正式存档写入（`SaveRun`）、进度保存、胜利进度、失败图鉴发现与爬塔历史，并兼容 `QuickSL`（`S & L`）/ `QuickRestart`（`重启房间`）等暂停菜单 SL MOD（沙盒内点击自动重定向为同种子原地重开，不覆盖或误读正式存档）。

2. **局内自选构筑编辑器**
   - 直接在游戏内按角色卡池或全池搜索添加卡牌、遗物、药水与调整金币，支持单张卡牌升降级（`+`/`-`）、复制、删除，并可调用原版卡组界面预览或保存为角色专属预设。

3. **原版随机选秀模式（Native Draft Lab）**
   - 脱离战斗创建隔离 `RunState`，直接驱动原版 `CardFactory.CreateForReward`（保留真实稀有度动态偏移与升级率）及游戏原版战后选牌界面（`NCardRewardSelectionScreen`），连续三选一组建实战套牌。

4. **可选的战前自动快照与历史决策分叉**
   - **默认关闭，按需开启**：可在单人选人界面右上角青灰石板按钮、实验室主界面或局内右上角实时开关是否录制本局快照。
   - 开启期间，每次正常爬塔进战前自动记录完整快照（牌组及每张牌的独立 `instance_uid`、遗物属性、药水、血量、金币、`RunRng`/`PlayerRng` 计数器、历史三选一决策与升级/删牌/变化/附魔血缘）。
   - 可对历史上某次三选一生成**反事实分叉快照**（改选其他候选或改为跳过），原快照文件永不修改；若原选牌后续已有改牌依赖事件，会明确列出冲突链并拒绝静默篡改。

5. **通用第三方角色 MOD 映射（无需修改 Spire Lab 代码）**
   - 原生兼容所有已加载角色；如需扩展专属战中状态栏、快捷测试按钮、附带预设或遥测隔离，只需在自己的 MOD 目录下放置 `spire_lab_adapter.json`（或放入 `%AppData%\SlayTheSpire2\spire_lab\adapters\`），或在 C# 中调用 `SpireLabAdapterRegistry.Register(...)`。

---

## 使用边界、确定性声明与数据/隐私保护（重要）

> **请在订阅、安装或提交 Issue 前仔细阅读以下声明：**

1. **单人模式专用**：本 MOD 仅面向**单人离线测试与构筑研究**，不支持联机模式，也不会在联机大厅修改游戏逻辑。
2. **存档安全与隔离边界**：
   - 实验室沙盒战斗已通过 7 项 Harmony 钩子隔离正式存档、进度、图鉴、历史与录像，并阻止第三方 SL MOD 在沙盒内写入 `current_run.save`。
   - **免责提示**：由于《杀戮尖塔 2》仍处于抢先体验持续更新阶段且玩家可能混装多种第三方 MOD，**强烈建议在首次使用前自行备份 `%AppData%\SlayTheSpire2\` 存档目录**。作者不对因游戏版本更新或其他第三方 MOD 冲突导致的存档异常承担责任。
3. **快照录制与本地数据/隐私保护**：
   - 快照与决策录制**默认关闭**，仅在用户主动开启后生效。
   - 所有配置、预设、快照与分叉文件**100% 仅保存在本地** `%AppData%\SlayTheSpire2\spire_lab\` 目录，**不包含任何联网请求、远程遥测、账号信息采集或硬件指纹上传**；可随时手动删除该目录彻底清除所有数据。
   - 若一局正常爬塔中途才开启录制，开启之前发生的选牌与改牌事件不会被追溯补录。
4. **RNG 复现与反事实分叉的确定性边界**：
   - **未改动的原快照 / 同种子重试**：恢复战前保存的 `RunRng` 与 `PlayerRng` 计数器，可复现开局洗牌与敌人意图。
   - **反事实分叉或修改卡牌后**：即便从同一开局 RNG 计数器起步，牌组张数或卡牌构成变化会自然改变抽牌、衍生或随机目标的随机数消耗步数，导致后续随机序列分叉，这属于算法本质而非 Bug。
   - **血缘冲突拒绝**：当历史选中的某张牌在后续楼层被升级、删除、变化或附魔时，分叉引擎会明确拒绝静默修改并展示冲突事件链。
5. **版本兼容范围**：当前基于 STS2 `v0.114.0`（.NET 9）开发与测试；游戏更新后若出现接口变动，欢迎在 GitHub 提 Issue 附带 `godot.log` 反馈。

---

## 已知问题与潜在隐患（Known Issues & Risks）

> 本项目目前为 **v0.2.0 早期公开测试版**，以下为已知局限与潜在风险，欢迎在 GitHub 提交 Issue 协助改进：

1. **游戏版本更新易失效**：本 MOD 深度依赖 STS2 `v0.114.0` 内部非公开方法与 Harmony 补丁（如 `RunManager`、`SaveManager`、`NCardRewardSelectionScreen`、`NPauseMenu`），游戏小版本更新可能导致部分补丁失效、界面错位或启动报错。
2. **第三方 MOD 混装冲突风险**：
   - 虽已对 `QuickSL`（`S & L`）与 `QuickRestart`（`重启房间`）做了沙盒内重定向与 `SaveRun` 拦截，但其他修改暂停菜单、存档逻辑、结算界面或 `NMainMenu` 的 MOD 仍可能产生不可预期冲突。
   - 若第三方角色 MOD 的自定义卡牌/遗物依赖特定战斗外上下文（例如必须经过完整地图事件初始化），在跳过地图直进沙盒时可能出现空引用或特效缺失。
3. **仅支持单人模式**：
   - `SpireLab.json` 标记为 `affects_gameplay: true`，多人联机时游戏会校验双方 MOD 一致性；且目前未实现多人联机沙盒，不建议在联机大厅启用本 MOD。
4. **选秀模式与快照的已知局限**：
   - 原版随机选秀目前默认按 Act 1 升级率、`6 普通 + 2 精英 + 1 Boss` 连续生成，尚不支持在原生选牌界面内动态调整幕数与轮数。
   - 历史决策分叉仅追踪通过原版 `CardReward.OnSelect`/`OnSkipped` 与 `CardCmd.Upgrade`/`Transform`/`Enchant`/`CardPileCmd.RemoveFromDeck` 发生的改牌血缘；若第三方 MOD 绕过这些标准接口直接修改 `player.Deck`，分叉引擎可能无法识别全部依赖。
   - 修改卡牌或分叉后的战斗仅保证**开局 RNG 计数器一致**，牌组结构变化会自然导致后续抽牌与随机目标序列分叉。
5. **宽屏 / 特殊分辨率适配**：已针对 16:9 与 21:9 调整安全边距，但在极端低分辨率或超高 UI 缩放下部分子面板仍可能出现裁切。
6. **无自动更新与本地文件管理**：`%AppData%\SlayTheSpire2\spire_lab\` 下的快照、分叉与导出报告目前不会自动清理过期文件，长期高频录制需手动整理。

---

## 开源致谢与许可声明（Acknowledgements & Licenses）

本项目以 **MIT License** 开源（详见 [LICENSE](LICENSE)）。在开发过程中合法借鉴与适配了以下优秀开源项目的已验证底层方案，特此致谢并保留完整版权声明（详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)）：

- **[STS2Dojo](https://github.com/carlineng/STS2Dojo)**（MIT License, Copyright (c) 2026 carlineng）：参考并适配了非存档 `RunState` 启动时序、遗物/卡组注入顺序、战斗结束与进度隔离钩子、主菜单按钮克隆、原版卡组浏览托管及战后结算弹窗结构。
- **[STS2-KitLib](https://github.com/sts2-kitlib/STS2-KitLib)**（MIT License, Copyright (c) 2026 STS2-KitLib Contributors）：参考并适配了爬塔历史写入拦截补丁（`RunHistoryUtilities.CreateRunHistoryEntry`）与离线隔离思路。
- **Slay the Spire 2 / Mega Crit Games**：本工具为非官方社区 MOD，与 Mega Crit Games 无官方隶属关系。

---

## 构建与安装

需要 .NET 9 SDK。若游戏不在默认路径，请通过 `-p:Sts2AssemblyDir="你的路径"` 指定 `data_sts2_windows_x86_64` 目录：

```powershell
dotnet build src/SpireLab/SpireLab.csproj -c Release -p:Sts2AssemblyDir="D:\game\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64"
```

将构建产物 `src/SpireLab/bin/Release/net9.0/SpireLab.dll` 与 `SpireLab.json` 一起复制到游戏目录下的 `mods/SpireLab/` 即可。

---

## 接入任意自定义角色 MOD（`spire_lab_adapter.json`）

只需在你的 MOD 目录下放置 `spire_lab_adapter.json`（或放到 `%AppData%\SlayTheSpire2\spire_lab\adapters\`），即可通过外部反射为任意角色映射专属战中状态、测试按钮、遥测隔离与预设：

```json
{
  "adapter_id": "my_hero_mod",
  "display_name": "My Hero Mod",
  "assembly_name": "MyHeroMod",
  "character_id": "CHARACTER.MYHEROMOD-MY_HERO",
  "telemetry_hook": { "type_name": "MyHeroMod.Telemetry.RunLogger", "method_name": "StartRun" },
  "status_reader": { "type_name": "MyHeroMod.Combat.ResourceManager", "method_name": "GetStatusSummary" },
  "combat_actions": [
    {
      "id": "add_power",
      "label_zh": "+4 能量",
      "label_en": "+4 Power",
      "type_name": "MyHeroMod.Combat.ResourceManager",
      "method_name": "AddPowerAsync",
      "int_arg": 4
    }
  ],
  "presets": []
}
```

## 控制台命令速查

- `lab_fight <preset_or_json_path> [encounterId] [seed] [ascension]`：启动沙盒战斗
- `lab_retry [fresh]`：同种子 / 换种子重试
- `lab_record [on|off|status]`：控制或查看当前正常爬塔的快照录制状态
- `lab_load <snapshot_id_or_path>`：按快照 RNG 启动战斗
- `lab_branch <snapshot_id> <reward_node_id> <option_index|skip>`：生成历史决策反事实分叉
- `lab_check`：检查隔离补丁与扩展适配器自检状态

---

## English

**Spire Lab** is an open-source, lightweight, zero-`.pck` singleplayer combat sandbox, native draft lab, and deckbuilding research tool for **Slay the Spire 2 (`v0.114.0`)**. It works out of the box with all vanilla characters and any loaded third-party character mod.

### Key Features

1. **Disposable Singleplayer Combat Sandbox (Zero Save Pollution)**
   - Launch directly from the main menu with per-character isolated presets (every character starts with its own native starter loadout).
   - Pick any enemy encounter (searchable by name or ID), ascension, seed, and HP, then retry with the **same seed** (reproducing opening shuffle & enemy intents) or a **fresh seed**.
   - **7 Isolation Hooks + SL Mod Compatibility**: Suppresses victory/defeat progression, formal `SaveRun` writes, progress saves, enemy discovery, and run history during lab fights. Automatically redirects third-party pause-menu SL/QuickRestart buttons (`S & L`, `QuickRestart`, etc.) to same-seed lab retry during sandbox fights while leaving normal runs untouched.

2. **In-Game Loadout Editor**
   - Browse and search cards, relics, and potions by character pool or all pools, adjust gold, upgrade/downgrade/duplicate/remove cards, preview in the native STS2 deck viewer, and save custom presets per character.

3. **Native Draft Lab**
   - Uses an isolated non-saving `RunState` with native `CardFactory.CreateForReward` (authentic rarity odds offset & upgrade rolls) hosted inside STS2's native post-combat `NCardRewardSelectionScreen`.

4. **Opt-In Pre-Combat Snapshots & Counterfactual Decision Branching**
   - **Disabled by default**: toggle per run on the Singleplayer Character Select screen (top-right stone button), in Spire Lab, or mid-run.
   - Captures pre-combat snapshots (`RunRng`/`PlayerRng` counters, deck with per-card `instance_uid`, relics, potions, card reward history, and downstream `Upgrade`/`Remove`/`Transform`/`Enchant` lineage).
   - Branch any historical card reward choice into an independent branch file without altering the original snapshot; refuses silent edits and lists exact lineage conflicts if the originally picked card was later modified.

5. **Local Data Export (CSV + Markdown)**
   - Automatically appends sandbox combat outcomes to `%AppData%\SlayTheSpire2\spire_lab\exports\combat_results.jsonl` and exports summary Markdown reports + CSV tables with one click (`Export Data` or `lab_export`).

6. **Universal Character Mod Mapping (`spire_lab_adapter.json`)**
   - Third-party character mod authors can bundle a `spire_lab_adapter.json` in their mod folder (or `%AppData%\SlayTheSpire2\spire_lab\adapters\`) to map custom in-combat status readouts, quick-test action buttons, bundled presets, and telemetry isolation without modifying Spire Lab.

### Boundaries, Known Issues & Privacy

- **Singleplayer Only**: Not supported in multiplayer lobbies (`affects_gameplay: true`; disable when playing multiplayer).
- **Save Backup Recommended**: Although 7 isolation hooks protect formal saves during sandbox fights, STS2 is in active Early Access and mod combinations vary. Always back up `%AppData%\SlayTheSpire2\` before first use.
- **100% Local, Zero Telemetry**: Snapshot recording is opt-in (OFF by default). All presets, snapshots, branches, and exports are stored locally under `%AppData%\SlayTheSpire2\spire_lab\` with zero network requests or data collection.
- **Known Limitations (v0.2.0)**:
  - Targets STS2 `v0.114.0` (.NET 9); game updates may require hook updates.
  - Some third-party character mods that rely on full map initialization may misbehave when launched straight into combat.
  - Counterfactual branches restore opening RNG counters only; altering deck composition naturally diverges subsequent draw/RNG streams.
  - Native draft currently defaults to Act 1 upgrade odds with `6 Regular + 2 Elite + 1 Boss` rounds.

### Build & Install

Requires .NET 9 SDK:

```powershell
dotnet build src/SpireLab/SpireLab.csproj -c Release -p:Sts2AssemblyDir="<path-to-data_sts2_windows_x86_64>"
```

Copy `src/SpireLab/bin/Release/net9.0/SpireLab.dll` and `SpireLab.json` into `<STS2>/mods/SpireLab/`.

### Acknowledgements & License

Released under the **MIT License** ([LICENSE](LICENSE)). Built with lawful adaptation and reference from:

- **[STS2Dojo](https://github.com/carlineng/STS2Dojo)** (MIT License, Copyright (c) 2026 carlineng)
- **[STS2-KitLib](https://github.com/sts2-kitlib/STS2-KitLib)** (MIT License, Copyright (c) 2026 STS2-KitLib Contributors)

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for full license texts. Unofficial community mod; not affiliated with Mega Crit Games.
