# 部队经验池（Party Experience Pool）

> 从「城镇综合服务（TownComprehensiveServices）」拆出的独立 Mod，功能与原版内嵌版本一致，并新增「经验调度策略」与「阵亡经验继承」。

目标游戏：Bannerlord 1.5.7（PC / Steam）
版本：v1.0.0
状态：源码已通过 `dotnet build`（0 error / 0 warning，2026-12-13）。

## 机制

经验的唯一真相源是士兵原生的 `TroopRosterElement.Xp`。本 Mod **不把经验集中到一个池**，而是：

- 在部队界面**虚拟汇总**全队士兵经验，显示「可汇总经验 · 可升 N 名」；
- 士兵升级/劝降缺经验时，按调度策略从其他士兵栈临时调度，原版操作成功后才真正扣除；取消/重置不退款；
- 移除 Mod 后，未被消费的经验仍在士兵身上，不丢。

关于战损（重要）：

- **单个士兵战死、同兵种还有人**：该兵种栈和它的经验都还在，汇总值不降，这是原版行为；
- **整个兵种栈打光**：该栈经验会随栈消失。「阵亡经验模式」决定此时怎么处理（见 MCM）。

## MCM 配置

游戏内 选项 → Mod 配置 → **部队经验池**。全局设置，所有存档共享。

- 功能开关：启用部队经验池
- 经验池：
  - 经验调度上限（默认 100000，0=不限）
  - **经验调度策略**：0=保护可升级兵种（默认）/ 1=优先抽经验多的栈 / 2=平均摊薄
  - **阵亡经验模式**：0=原版不干预 / 1=阵亡扣回 / 2=阵亡继承（默认）
  - 阵亡扣回系数（仅模式 1 生效，默认 0）
- 调试：显示经验条、调试命令、调试设池、详细日志

## 前置依赖（加载顺序）

Bannerlord.Harmony → ButterLib → UIExtenderEx → MCM(MBOptionScreen) → PartyExperiencePool

推荐版本：Harmony 2.4.3 / ButterLib 2.12.0 / UIExtenderEx 3.0.3 / MCM 5.13.1。前置由玩家安装，不打包进本 Mod。

## 构建与安装

```powershell
.\build.ps1  -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
.\install.ps1 -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
```

也可手动：`dotnet build PartyExperiencePool.csproj -c Release -p:BannerlordGameDir="..."`。

安装产物：`SubModule.xml`、`bin\Win64_Shipping_Client\PartyExperiencePool.dll`、`GUI\PrefabExtensions\PartyPoolBar.xml` 与 `PartyXpCostLine.xml`。

## 存档兼容

存档键沿用旧模块名 `TownComprehensiveServices_Pool_*`，因此从「城镇综合服务」内嵌版升级时，老存档里未迁移的旧池经验不会丢。两个 Mod 可同时安装：经验池逻辑只在 PartyExperiencePool 中，城镇综合服务已移除相关代码。

## 日志

`文档\Mount and Blade II Bannerlord\Configs\ModLogs\PartyExperiencePool.log`

## 工程结构

- `Behaviors/ExperiencePoolBehavior.cs`：存档、旧池迁移、阵亡经验处理（扣回/继承）
- `Core/VirtualXpLedger.cs`：虚拟账本、调度策略、落账
- `Core/XpContribution.cs`：调度计划数据结构
- `Core/ExperiencePoolCommands.cs`：调试控制台命令
- `Patches/ExperiencePoolPatches.cs`：Harmony 补丁（升级/劝降/按钮授权/落账）
- `UI/PartyPoolMixin.cs` + `UI/PartyPoolBarPatch.cs`：部队界面经验条与消耗行注入
- `GUI/PrefabExtensions/*.xml`：注入用预制件
- `Settings/PartyExperiencePoolSettings.cs`：MCM 设置
