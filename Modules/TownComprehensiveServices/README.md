# 城镇综合服务（Town Comprehensive Services）

> 本文档对应的模块已完成全局改名：启动器显示为 **Town Comprehensive Services / 城镇综合服务**，内部 Id、目录、程序集和命名空间统一为 `TownComprehensiveServices`。

目标游戏：Bannerlord 1.5.7（PC / Steam）
版本：v0.7.7（审计 P0/P1 全量修复；详见 `docs/13-修复记录-v0.7.7.md`）
状态：源码已通过 `dotnet build` 编译（0 error / 0 warning，2026-12-04），尚未游戏内实测。

## 命名说明（重要）

模块已完成全局改名。各层统一如下：

| 层 | 值 |
|---|---|
| 模块 Id（`SubModule.xml`） | `TownComprehensiveServices` |
| 模块文件夹 | `TownComprehensiveServices` |
| 程序集 / DLL | `TownComprehensiveServices.dll` |
| C# 命名空间 | `TownComprehensiveServices.*` |
| MCM 设置 Id / 目录 | `TownComprehensiveServices_v1` / `Global/TownComprehensiveServices/` |
| 显示名（`<Name>`） | `Town Comprehensive Services` |
| 中文显示名 | `城镇综合服务` |
| 文档称呼 | **城镇综合服务（Town Comprehensive Services）** |

兼容性提示：旧版本内部名为 `YourMod`。本次是彻底改名，旧存档中的模块引用和旧 MCM 配置不会自动迁移；升级后需要在启动器中重新启用模块，并重新配置 MCM。

## 移除 Mod 后的数据保留

| 数据 | 存储位置 | 移除 Mod 后 |
|---|---|---|
| 士兵经验 | 原版 `TroopRosterElement.Xp` | **保留**；经验池已拆为独立 Mod `PartyExperiencePool`，本 Mod 不再改动士兵经验 |
| 已接任务 | 原版 `IssueManager` / `QuestBase` | **保留**；只会失去任务板菜单和奖励倍率 |
| 任务委托人识别 | 原版城镇名人 + 活跃 Issue 动态推导 | 无需 Mod 数据，移除后自然失效但不丢任务 |
| 银行存款 / 贷款 | Mod Behavior 序列化数据 | **不可用**；这是用户选择保留的现有设计，菜单内已提示 |
| 工坊保护模式 / MCM 设置 | Mod 数据 / MCM 配置 | 失效但不影响原版存档结构 |

> 部队经验池已于 2026-12-13 拆分为独立 Mod `PartyExperiencePool`，本 Mod 已移除全部经验池代码与 MCM 设置。老存档的经验池数据由新 Mod 无缝接管（存档键沿用旧名），两个 Mod 可同时安装。原经验池文档见 `docs/01-需求-部队经验池-v2.md` 等（历史归档）。

## 功能

在原版城镇菜单注入「前往商业街」入口。当前实现提供四个菜单服务（卡拉迪亚银行、战地诊所、boss直聘、任务面板），外加接管原版交易界面的「通用交易增强」和仅由 MCM/补丁控制的「工坊战时保护」。旧版「城镇粮仓」已合并进通用交易增强，不再作为独立菜单服务。详细规格见 `docs/00-功能说明.md`（历史文档，以本节当前说明为准）。

## 日志与排障

v0.4 起有独立日志文件（与游戏自带日志分开）：

- 路径：`文档\Mount and Blade II Bannerlord\Configs\ModLogs\TownComprehensiveServices.log`
- 每次启动写入"会话开始"分隔线；记录 Mod 加载、服务注册、菜单注册、Harmony patch、交易/贷款/任务等关键节点。
- 排查"城镇菜单没显示"时，先看该文件是否有：
  1. `会话开始 v0.7.7` → 没有则 Mod 根本没被加载（检查启动器勾选与加载顺序）；
  2. `城镇入口选项注册成功` → 没有则说明菜单注册失败（看后续 ERR 行）；
  3. `商业街菜单注册完成` → 确认整条菜单链。
- 若文件不存在，说明 Mod 未加载（或日志文件无法创建）。

## 前置依赖（加载顺序）

Bannerlord.Harmony → ButterLib → UIExtenderEx → MCM(MBOptionScreen) → TownComprehensiveServices

推荐版本：Harmony 2.4.2 及以上（本机现装 2.4.3.251，已核实非强名称、无需重编译）/ ButterLib 2.12.0 / UIExtenderEx 3.0.3 / MCM 5.13.1。
前置于编译期引用（IncludeAssets=compile），运行时由玩家安装，不打包进本 Mod。

## 构建

需要 .NET SDK（支持 net472）与 .NET Framework 4.7.2 引用程序集。

```powershell
# 显式指定游戏目录
.\build.ps1 -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"

# 或设置环境变量后直接 dotnet
$env:BANNERLORD_GAME_DIR = "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
dotnet build TownComprehensiveServices.csproj -c Release
```

产物：`bin\Win64_Shipping_Client\TownComprehensiveServices.dll`（含 `GUI\Prefabs\AmountInputScreen.xml`）。

## 安装

```powershell
.\install.ps1 -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
```

install.ps1 会先构建，再把 SubModule.xml 与 bin 目录安装到 `<游戏目录>\Modules\TownComprehensiveServices\`，并在覆盖前备份同名目录。
也可手动安装：把 `SubModule.xml`、`bin\Win64_Shipping_Client\TownComprehensiveServices.dll`、`GUI\Prefabs\AmountInputScreen.xml` 放入 `<游戏目录>\Modules\TownComprehensiveServices\`。
**注意：漏放 AmountInputScreen.xml 会导致银行金额输入框为空。**

## 工程说明

- 源码采用接口 + 注册表解耦：`Core/ITownService.cs` 定义契约，`Core/ServiceRegistry.cs` 注册服务，新增服务只需注册表 Add 一次 + 主菜单补一个 MCM 开关 case。
- 存档数据集中在 `Behaviors/TownComprehensiveServicesBehavior.cs`（DataVersion=4；v0.4 新增工坊模式/贷款/借入资金，旧档自动迁移）。
- 工坊保护为全局 Harmony 补丁（`Patches/WorkshopProtectionPatches.cs`），与同类修改工坊的 Mod 可能冲突。
- 分析与优化记录见 `docs/11-分析报告.md`。

## 目录结构

```
TownComprehensiveServices/
├── SubModule.xml  TownComprehensiveServices.csproj  build.ps1  install.ps1  一键更新到游戏.bat
├── MySubModule.cs                入口
├── Core/ Patches/ Services/ UI/ Behaviors/ Menus/ Settings/   源码
├── GUI/                          Prefabs（自制窗口）+ PrefabExtensions（注入原版界面）
├── docs/                         全部文档，00- 开头是功能说明，编号即阅读顺序
├── design/preview/               UI 方案预览稿（HTML，非运行文件）
├── .archives/                    本地历史归档；备份快照与 .bak 不提交，仅保留说明文档
└── bin/ obj/                     构建产物（不提交）
```

> `.archives/` 必须以点开头：MSBuild 的 `**/*.cs` 默认通配不会扫点目录，改了名字就会把里面的旧源码一起编译进去（重复类型 → 编译失败）。
> 归档中的备份、快照和 `.bak-*` 源码已由仓库 `.gitignore` 排除；本次整理（2026-12-06）的 old→new 对照表见 `.archives/rename-map-20261206.md`。

## 待办 / 已知限制

见 `docs/11-分析报告.md` 第五节（P2 兼容性核查、P3 功能增强）与 `docs/00-功能说明.md` 第十二、十三节。

## MCM 配置

游戏内 选项 → Mod 配置 → 城镇综合服务。全局设置，所有存档共享。部队经验池的设置已迁移到独立 Mod `PartyExperiencePool` 的「部队经验池」配置页。
