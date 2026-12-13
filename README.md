# 骑砍2 Mod 合集

面向《骑马与砍杀 II：霸主》（Bannerlord）PC / Steam **v1.5.7** 的 Mod 源码合集。

本仓库以源码、文档和构建脚本为主；构建产物、本地快照、历史备份和压缩归档不纳入版本控制。

## 包含模块

| 模块 | 目录 | 说明 |
| --- | --- | --- |
| 城镇综合服务（Town Comprehensive Services） | [`Modules/TownComprehensiveServices`](Modules/TownComprehensiveServices/README.md) | 在原版城镇菜单注入商业街服务：银行、粮仓、诊所、招聘、工坊保护、任务面板 |
| 光照时间锁定（Light Time Lock） | [`Modules/AlwaysDaylight`](Modules/AlwaysDaylight/README.md) | 锁定大地图与任务场景的画面时刻，真实战役时间照常流逝 |
| 自动交易 Pro（Auto Trade Pro） | [`Modules/AutoTradePro`](Modules/AutoTradePro/README.md) | 城镇/村庄/商队/港口自动交易，支持价格 AI 与 MCM 设置 |

各模块的详细功能、配置项、依赖和注意事项请阅读对应 README。

## 目录结构

```text
.
├── Modules/                 # Mod 源码与模块文档
│   ├── TownComprehensiveServices/             # 城镇综合服务
│   ├── AlwaysDaylight/      # 光照时间锁定
│   └── AutoTradePro/        # 自动交易 Pro
├── docs/                    # 仓库级分析与预览文档
│   ├── UI方案预览.html
│   └── 骑砍2任务栏图标与崩溃分析.md
├── precheck/                # 本地预检 / 扫描工具
└── README.md
```

`_local_backup/` 仅用于本机保存历史备份和快照，已通过 `.gitignore` 忽略，不应提交到 GitHub。

## 构建

需要 .NET SDK，并具备 .NET Framework 4.7.2 引用程序集；构建时通常需要指定 Bannerlord 游戏目录。

```bash
dotnet build Modules/TownComprehensiveServices/TownComprehensiveServices.csproj -c Release
dotnet build Modules/AlwaysDaylight/src/AlwaysDaylight.csproj -c Release
dotnet build Modules/AutoTradePro/src/AutoTradePro.csproj -c Release
```

具体参数、安装路径和游戏内依赖以各模块 README 为准。

## 常见前置依赖

不同模块需要的依赖不完全相同，常见依赖包括：

- Bannerlord.Harmony
- Bannerlord.ButterLib
- UIExtenderEx
- MCM / MBOptionScreen

请以目标模块 README 的「前置依赖」章节为准。

## 命名说明

城镇综合服务已完成全局改名：

- 启动器显示名：**Town Comprehensive Services / 城镇综合服务**
- 模块 Id / 文件夹 / 程序集：`TownComprehensiveServices`
- C# 命名空间：`TownComprehensiveServices.*`
- MCM 设置目录：`Global/TownComprehensiveServices/`

注意：旧版本使用 `YourMod` 作为内部标识，旧存档和已有 MCM 配置不会自动迁移；升级后需要在启动器中重新启用模块，并重新配置 MCM。

移除安全性：士兵经验和已接任务保存在原版存档数据中，移除 Mod 后仍然保留；银行存款、贷款、工坊保护模式和 MCM 配置属于 Mod 数据，移除后不可用。详见 `Modules/TownComprehensiveServices/README.md`。

## 排障资料

- [骑砍2任务栏图标与崩溃分析](docs/骑砍2任务栏图标与崩溃分析.md)
- [UI 方案预览](docs/UI方案预览.html)

## 许可

Auto Trade Pro 基于 AutoTrader / AutoTrader Redux 修改，保留其 MIT 许可，详见 [`Modules/AutoTradePro/LICENSE.txt`](Modules/AutoTradePro/LICENSE.txt)。

其他模块的许可与署名以其目录内文档为准；未单独标注的模块，作者保留所有权利。
