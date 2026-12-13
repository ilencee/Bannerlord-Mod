# 城镇服务扩展（Town Services Extended）

> 文档与代码里的程序集名、模块 Id、文件夹名仍是 `YourMod`（历史名，保留以兼容旧存档），启动器里显示的是 **Town Services Extended**。

目标游戏：Bannerlord 1.5.7（PC / Steam）
版本：v0.7.7（审计 P0/P1 全量修复；详见 `docs/13-修复记录-v0.7.7.md`）
状态：源码已通过 `dotnet build` 编译（0 error / 0 warning，2026-12-04），尚未游戏内实测。

## 命名说明（重要）

启动器里显示的是 **Town Services Extended / 城镇服务扩展**，但程序内部名仍是 `YourMod`，这是**故意保留**的：

| 层 | 值 | 为什么不改 |
|---|---|---|
| 模块 Id（`SubModule.xml`） | `YourMod` | 改它旧存档会报"缺少模块"，城镇服务的行为数据有丢失风险；启动器要重新勾选 |
| 模块文件夹 | `YourMod` | 游戏只按 SubModule.xml 里的 Id 识别，文件夹名不影响运行；但改了要同步三个脚本 |
| 程序集 / DLL | `YourMod.dll` | 需同步 `DLLName`；无其它 Mod 引用它，改动收益为零 |
| C# 命名空间 | `YourMod.*` | 纯代码，38 个文件全改，零收益 |
| MCM 设置目录 | `Global/YourMod/` | 改了等于重置全部 MCM 设置 |
| 显示名（`<Name>`） | `Town Services Extended` | 已是正式名 |
| 文档称呼 | **城镇服务扩展（Town Services Extended）** | 统一到这里，标题格式 `城镇服务扩展 · <主题>` |

以后说「这个 Mod」用"城镇服务扩展"；写路径、日志名、设置目录时按上表的实际值。

## 功能

在原版城镇菜单注入「前往商业街」入口，提供六个服务：卡拉迪亚银行、城镇粮仓、战地诊所、boss直聘、工坊战时保护、任务面板。详细行为、公式、菜单树、配置项与验收清单见 `docs/00-功能说明.md`。

## 日志与排障

v0.4 起有独立日志文件（与游戏自带日志分开）：

- 路径：`文档\Mount and Blade II Bannerlord\Configs\ModLogs\YourMod.log`
- 每次启动写入"会话开始"分隔线；记录 Mod 加载、服务注册、菜单注册、Harmony patch、交易/贷款/任务等关键节点。
- 排查"城镇菜单没显示"时，先看该文件是否有：
  1. `会话开始 v0.4.0` → 没有则 Mod 根本没被加载（检查启动器勾选与加载顺序）；
  2. `城镇入口选项注册成功` → 没有则说明菜单注册失败（看后续 ERR 行）；
  3. `商业街菜单注册完成` → 确认整条菜单链。
- 若文件不存在，说明 Mod 未加载（或日志文件无法创建）。

## 前置依赖（加载顺序）

Bannerlord.Harmony → ButterLib → UIExtenderEx → MCM(MBOptionScreen) → YourMod

推荐版本：Harmony 2.4.2 及以上（本机现装 2.4.3.251，已核实非强名称、无需重编译）/ ButterLib 2.12.0 / UIExtenderEx 3.0.3 / MCM 5.13.1。
前置于编译期引用（IncludeAssets=compile），运行时由玩家安装，不打包进本 Mod。

## 构建

需要 .NET SDK（支持 net472）与 .NET Framework 4.7.2 引用程序集。

```powershell
# 显式指定游戏目录
.\build.ps1 -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"

# 或设置环境变量后直接 dotnet
$env:BANNERLORD_GAME_DIR = "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
dotnet build YourMod.csproj -c Release
```

产物：`bin\Win64_Shipping_Client\YourMod.dll`（含 `GUI\Prefabs\AmountInputScreen.xml`）。

## 安装

```powershell
.\install.ps1 -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
```

install.ps1 会先构建，再把 SubModule.xml 与 bin 目录安装到 `<游戏目录>\Modules\YourMod\`，并在覆盖前备份同名目录。
也可手动安装：把 `SubModule.xml`、`bin\Win64_Shipping_Client\YourMod.dll`、`GUI\Prefabs\AmountInputScreen.xml` 放入 `<游戏目录>\Modules\YourMod\`。
**注意：漏放 AmountInputScreen.xml 会导致银行金额输入框为空。**

## 工程说明

- 源码采用接口 + 注册表解耦：`Core/ITownService.cs` 定义契约，`Core/ServiceRegistry.cs` 注册服务，新增服务只需注册表 Add 一次 + 主菜单补一个 MCM 开关 case。
- 存档数据集中在 `Behaviors/TownServicesBehavior.cs`（DataVersion=4；v0.4 新增工坊模式/贷款/借入资金，旧档自动迁移）。
- 工坊保护为全局 Harmony 补丁（`Patches/WorkshopProtectionPatches.cs`），与同类修改工坊的 Mod 可能冲突。
- 分析与优化记录见 `docs/11-分析报告.md`。

## 目录结构

```
YourMod/
├── SubModule.xml  YourMod.csproj  build.ps1  install.ps1  一键更新到游戏.bat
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

游戏内 选项 → Mod 配置 → 城镇服务扩展。全局设置，所有存档共享。
