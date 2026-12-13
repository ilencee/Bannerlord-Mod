# TownComprehensiveServices 文件整理记录 — 2026-12-06

整理范围：**只动文件名与目录位置**。代码、`SubModule.xml` 的 Id/Name、DLL 名、`bin`/`obj` 一律未改。
整理前完整快照：`C:\Users\86249\Desktop\骑砍2\TownComprehensiveServices-snapshot-before-cleanup-20261206-1452.tar.gz`
回滚脚本：`C:\Users\86249\Desktop\骑砍2\rollback-cleanup-20261206.bat`

## 一、old → new 对照表（文档）

| old | new |
|---|---|
| `功能说明.md` | `docs/00-功能说明.md` |
| `需求-部队经验池-v2.md` | `docs/01-需求-部队经验池-v2.md` |
| `N网同类Mod借鉴调研.md` | `docs/02-设计-N网同类Mod借鉴调研.md` |
| `开发记录-v0.5.0-经验池.md` | `docs/03-开发记录-v0.5.0-经验池.md` |
| `开发记录-v0.6.0-池化重构.md` | `docs/04-开发记录-v0.6.0-池化重构.md` |
| `修复记录-v0.4.1.md` | `docs/05-修复记录-v0.4.1.md` |
| `修复记录-v0.4.2-交易结算.md` | `docs/06-修复记录-v0.4.2-交易结算.md` |
| `审核报告-性能与兼容性-20261205.md` | `docs/07-审核报告-性能与兼容性-20261205.md` |
| （新增） | `docs/08-审核报告-Harmony2.4.3兼容性-20261206.md` |
| `P3功能增强需求规格.md` | `docs/09-P3功能增强需求规格.md` |
| `P3实施报告.md` | `docs/10-P3实施报告.md` |
| `分析报告.md` | `docs/11-分析报告.md` |
| `需求-部队经验池-v1.md` | `.archives/superseded-docs/需求-部队经验池-v1-被v2取代.md` |

命名规则：`NN-类型-主题.md`，`NN` 就是阅读顺序；`00` 固定是功能说明（手册），其余按"需求 → 设计 → 开发记录 → 修复记录 → 审核 → 分析"排。

## 二、old → new 对照表（非文档）

| old | new |
|---|---|
| `RecruitWindowPreview.html` | `design/preview/RecruitWindowPreview.html` |
| `TaskBoardPreview.html` | `design/preview/TaskBoardPreview.html` |
| `TownComprehensiveServices.csproj.bak-v2-20261204-235439` | `.archives/csproj/TownComprehensiveServices.csproj.bak-20261204-235439` |
| `Patches/TradeEnhancePatches.cs.bak-20261205-003049` | `.archives/src/TradeEnhancePatches.cs.bak-20261205-003049` |
| `UI/TradeEnhancePrefabPatch.cs.bak-v1-20261204-235411` | `.archives/src/TradeEnhancePrefabPatch.cs.bak-20261204-235411` |
| `.backup-20261205-131214/` | `.archives/snapshots/20261205-131214/` |
| `.backup-20261205-1905/` | `.archives/snapshots/20261205-1905/` |
| `.backup-20261205-1922/` | `.archives/snapshots/20261205-1922/` |
| `.backup-20261205-2100-v071/` | `.archives/snapshots/20261205-2100-v071/` |
| `.install-backup/` | `.archives/install-backup/`（内部 4 个日期子目录原样保留） |

### 为什么 `.archives` 必须以点开头（重要）

`TownComprehensiveServices.csproj` 是 SDK 风格项目，默认把所有 `**/*.cs` 纳入编译，只排除 `bin/`、`obj/`。
整理前我验证过：`.backup-*/` 里的 74 个 `.cs` **没有**被编进 DLL（编译产物里查不到只存在于备份中的 `PartyUpgradePatches` 类型），说明 MSBuild 的默认 glob 跳过点目录。

**如果哪天把 `.archives` 改成 `archives`（去掉点），这 74 个旧源码会被一起编译** → `ExperiencePoolRuntime` 等类型重复定义 → 编译直接失败。
要么保持点开头，要么在 csproj 里显式 `<Compile Remove="archives/**" />`（本次按"不改代码"的要求没有动 csproj）。

## 三、为保持链接有效而改动的文件（仅路径文字）

| 文件 | 改动 |
|---|---|
| `README.md` | 版本号 v0.4.0 → v0.7.6；文档链接改到 `docs/`；新增「目录结构」一节与 `.archives` 说明；Harmony 推荐版本改为「2.4.2 及以上，本机现装 2.4.3.251」 |
| `docs/00-功能说明.md` | 第十五节文件清单树里的 `功能说明.md` → `docs/00-功能说明.md`（树本身是 v0.3 时期的历史快照，未重写） |
| `docs/02-设计-N网同类Mod借鉴调研.md` | 引用 `P3功能增强需求规格.md` → `09-P3功能增强需求规格.md` |
| `docs/03-开发记录-v0.5.0-经验池.md` | 引用 `需求-部队经验池-v2.md` → `01-需求-部队经验池-v2.md` |
| `docs/05-修复记录-v0.4.1.md` | 引用 `审核报告-性能与兼容性-20261205.md` → `07-...` |
| `docs/09-P3功能增强需求规格.md` | 引用 `N网同类Mod借鉴调研.md` → `02-设计-N网同类Mod借鉴调研.md` |
| `docs/10-P3实施报告.md` | 引用两个旧名 → `09-...` / `02-...` |
| `docs/11-分析报告.md` | 正文里的 `功能说明.md` → `00-功能说明.md`（第 68 行「19 个有效文件」是当时的历史状态，保留原样不改） |

## 四、整理后根目录

```
TownComprehensiveServices/
├── SubModule.xml  TownComprehensiveServices.csproj  build.ps1  install.ps1  一键更新到游戏.bat  README.md
├── MySubModule.cs
├── Core/ Patches/ Services/ UI/ Behaviors/ Menus/ Settings/
├── GUI/{Prefabs,PrefabExtensions}
├── docs/            12 个 .md（00~11）
├── design/preview/  2 个 HTML
├── .archives/       snapshots / src / csproj / superseded-docs
└── bin/ obj/
```

## 五、称呼统一（同日 14:58 追加）

用户确认：**只统一文档称呼，文件夹 / DLL / Id / 命名空间一律不动**（选方案 A 的第二层，不是 C）。

- 12 个文档的 H1 统一为 `# 城镇综合服务 · <主题>`；`README.md` 标题改为 `# 城镇综合服务（Town Comprehensive Services）`，并新增「命名说明（重要）」小节，用表格讲清"哪一层能改、哪一层不能改、为什么"。
- 正文里把作为"产品称呼"出现的 `TownComprehensiveServices` 改为「城镇综合服务」或「本 Mod」（`02` 1 处、`07` 2 处、`08` 2 处、`11` 1 处、`01` 版本行 1 处）。
- **刻意保留**的 `TownComprehensiveServices`：`Modules\TownComprehensiveServices` 路径、`TownComprehensiveServices.dll`、`TownComprehensiveServices.csproj`、`TownComprehensiveServices.log`、存档键 `TownComprehensiveServices_Pool_*`、MCM 目录 `Global/TownComprehensiveServices/`、`UIExtender.Create("TownComprehensiveServices")`、加载顺序末尾的模块 Id、命名空间 `TownComprehensiveServices.*`。这些是技术标识，改了会断存档/设置/脚本。
- 未改：`SubModule.xml` 的 `<Id>`、模块文件夹名、`AssemblyName`、namespace。

## 六、未做的事（避免越权）

- 没有删除游戏目录 `Modules\TownComprehensiveServices\` 里混进去的 `README.md`、`P3实施报告.md`（删文件要另行确认）。
- 没有改 `SubModule.xml` 里写死的 `version="v2.4.2.248"`（属方案 B）。
- 没有改模块 Id / 文件夹名 / DLL 名（属方案 C）。
- 所有改动**未重新编译**：`.cs` 集合与整理前完全一致（38 个，全部在源码目录内），故 `bin/TownComprehensiveServices.dll` 与游戏目录里的 DLL 仍是同一份，无需重装。
