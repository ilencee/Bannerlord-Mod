# 城镇综合服务 · 审核报告：Harmony 2.4.3 升级后的兼容性核查

- 日期：2026-12-06
- 触发：本机 `Bannerlord.Harmony` 升级到 v2.4.3.251（Vortex 重部署，14:30）
- 对象：城镇综合服务（程序集 `TownComprehensiveServices.dll`）v0.7.6，以及同机已启用/已安装的 30 个模块
- 方法：静态分析（Mono.Cecil 扫描全部模块 DLL 的 `[HarmonyPatch]` 目标与版本引用）+ 文件 md5 比对 + 只读核对启动器配置
- 结论：**无需重编译、无需改代码即可继续运行**；有 1 处配置隐患（版本 pin）和 1 组潜在冲突（RBM，当前已停用）

## 一、环境事实（VERIFIED，2026-12-06 14:40）

| 项目 | 实测值 | 证据 |
|---|---|---|
| 游戏版本 | Bannerlord 1.5.7（Native v1.5.7.125802） | `Modules/Native/SubModule.xml` |
| Harmony 模块 | **v2.4.3.251** | `Modules/Bannerlord.Harmony/SubModule.xml` |
| `0Harmony.dll` | **FileVersion 2.4.3.0**，`PublicKeyToken=null` | 文件版本信息 + `AssemblyName` |
| TownComprehensiveServices 编译引用 | `0Harmony, Version=2.4.2.0`（非强名） | TownComprehensiveServices.dll 的 AssemblyRef 表 |
| 本 Mod 安装态 | v0.7.6，md5 `8a1e9b13371c4b380fdd2405d48d038d`，与源码产物逐字节一致 | md5sum |
| prefab 三份副本 | 源码根 / 源码 bin / 游戏目录，7 个 XML 全同 | md5sum |
| 启动器 | BLSE（`bin/Win64_Shipping_Client/Bannerlord.BLSE.Launcher.exe`） | 目录列举 |
| 主 bin 下的 0Harmony | 不存在（不会出现 BLSE 提示「删除多余 0Harmony」的情况） | 目录列举 |

## 二、Harmony 2.4.2 → 2.4.3 的兼容判定

### 1. 二进制绑定：安全（VERIFIED）
`0Harmony` 的 `PublicKeyToken` 为 `null`，即非强名称程序集。CLR 对非强名程序集**只按简单名绑定，不比较版本**，因此编译期引用的 `2.4.2.0` 在运行时由 `2.4.3.0` 满足，不会出现 `FileLoadException: Could not load file or assembly '0Harmony, Version=2.4.2.0'`。
参考对照：同机的 RBM、Retinues、HarvestAndProduction 引用 2.4.2.0，MCM/ButterLib/UIExtenderEx 引用 2.2.2.0 / 2.3.3.0，全部共用一个 2.4.3.0 —— 这是 Bannerlord 生态的常态，不是例外。

### 2. API 面：安全（ASSEMBLY_CONFIRMED + DOC_CONFIRMED）
本 Mod 用到的 Harmony API 仅：`[HarmonyPatch]`、`[HarmonyPriority]`、`Harmony.PatchAll`、`__state`、`__runOriginal`、`__result`、`__instance`，没有任何 `CodeMatcher` / `PatchProcessor` / `MethodType.Infix` 之类 2.4 才改动的内部 API。
Harmony 2.4.x 的变更（MonoMod.Core 内核、struct 补丁、CodeMatcher 扩展、`try/fault` 改写）对本 Mod 全部无影响。

### 3. DLL 遮蔽：不成立
RBM、RTSCamera、XorberaxLegacy 各自打包了一份 `0Harmony.dll`（2.4.2.0）。`Bannerlord.Harmony` 在加载顺序第 1 位先加载，后来的同名程序集被复用而非覆盖，因此不会把 2.4.3 顶回 2.4.2。

## 三、发现的问题

### P1 版本 pin 与实际版本不匹配（DOC_CONFIRMED，影响待实机确认）
```xml
<DependedModuleMetadata id="Bannerlord.Harmony" order="LoadBeforeThis" version="v2.4.2.248" />
```
BLSE 文档中 `version` 的合法写法是 `e1.0.0.0` / `e1.*` / `e1.0.*` / `e1.0.0.*`（即带通配符的版本匹配，不是「最低版本」）。写死 build 号 `.248` 后，Harmony 现存为 `.251`，已不匹配；LauncherEx 的 Issue Hint 有较大概率报「依赖版本不对」。
- 建议：改成 `version="v2.4.*"`，或直接删掉 `version` 只留 `order="LoadBeforeThis"`（本 Mod 真正需要的只是加载顺序）。
- 同类问题：`AutoTradePro` 的 SubModule.xml 是同一个写法，需一并处理。
- 状态：本次**未改动**（属方案 B，按用户选择暂缓）；启动器是否真的拦截为 `NOT RUN`，下次开启动器时看 Issue Hint 即可确认。

### P2 与 RBM 的补丁重叠（ASSEMBLY_CONFIRMED；RBM 当前 `IsSelected=false`）
| 目标方法 | RBM 4.8.5 | 本 Mod | 风险 |
|---|---|---|---|
| `PartyCharacterVM.InitializeUpgrades` | `ClampUpgradesToAffordableBatch`(Postfix)、`GreyUpgradesWithoutSupplyTown`(Postfix) | 授权 Postfix | **高**：三方写同一批 `IsAvailable/AvailableUpgrades`，默认同优先级 400，谁后跑谁说了算；可能表现为升级按钮全灰或可升数量被砍 |
| `PartyScreenLogic.UpgradeTroop` | `GateUpgradeOnSupplyTown`(Prefix, **Priority 800**)；`TrackStagedUpgrade`(Prefix+Finalizer) | Prefix(Priority 700)+Finalizer | 中：优先级已在代码中刻意让路，顺序可控 |
| `DefaultPartyTroopUpgradeModel.GetGoldCostForUpgrade` | `OverrideGetGoldCostForUpgrade`(Prefix) | 间接（`GetUpgradeGoldCost`） | 低：走同一 model，RBM 改价本 Mod 自动跟随 |
| `InventoryLogic.DoneLogic` | TradeTariff(Prefix/Postfix/Finalizer)、HiddenMarketStock、FinanceLedger | Prefix/Postfix/Finalizer | **高**：同一结算入口多方记账，金币可能双重计 |
| `Workshop.ChangeGold` | WorkshopPurse(Record Patch) | Prefix（软保护置零收益） | 低：语义不同但会互相看到对方的改动 |
| `PartyVM.OnPartyGoldChanged` | RansomScreenSpoilsLabel(Postfix) | Postfix（经验消耗行） | 低：各写各的控件，但都要注意不要覆盖 `GoldChangeText` |
| `PartyScreenLogic.Reset / Initialize / ValidateCommand` | 各有 Prefix | Reset Prefix/Postfix/Finalizer | 中：RBM 在 `ValidateCommand` 做「收紧可负担性」，本 Mod 的授权在 VM 层，两者可能互相抵消 |

启用 RBM 前建议先在其 MCM 里关掉「Staged Upgrades / Spoils」相关功能，再逐项回归部队界面与交易界面。

### P3 已启用模块中的唯一重叠（VERIFIED）
`InventoryLogic.DoneLogic` 与 `HarvestAndProduction`（`PlayerVillageTaxPatch` Postfix）重叠。加载顺序 H&P #18、本 Mod #28，本 Mod 后跑；机制不同（它直接改金币，本 Mod 反射改 `TransactionDebt` 并记 `_goldBefore` 差额），理论上不冲突，但需实测「卖给村庄并触发村庄税」一次。

其余已启用模块：`Fourberie`、`ImprovedGarrisons`、`VillageRebuild`、`BetterTime`、`AutoTradePro` **没有任何 HarmonyLib 调用**（既无 `[HarmonyPatch]` 属性也无手工 `Patch`），结构上不可能产生补丁冲突；`FQ_Editor2` 的补丁目标（`ExecuteTransferAll*`、`IsTroopTransferable`、`SPInventoryVM.RefreshValues`、`Clan.CompanionLimit`）与本 Mod 无交集；`ArenaOverhaulRedux`、`AlwaysDaylight` 目标在竞技场/时间系统，无交集。
prefab 层面无冲突：其它模块的 GUI 均为自有 Prefabs/Brushes，无任何一方注入 `PartyScreen` / `InventoryScreen`。

### P4 稳定性建议（HYPOTHESIS，未改代码）
`WorkshopProtectionPatches.ApplyPatches()` 里 `PatchAll` 后只记一行成功日志。若某个补丁类在将来的游戏/Harmony 版本上失败，Harmony 会中断后续类的注册，而 catch 只留下一条 ERR —— 表现为「部分功能静默失效」。
建议（未实施）：`PatchAll` 之后遍历 `Harmony.GetPatchedMethods()`，按目标方法名统计已注册的 Prefix/Postfix 数量并写日志，一眼能看出哪个补丁没挂上。

## 四、测试状态

| 项目 | 状态 |
|---|---|
| 静态：补丁目标存在性、程序集引用版本、prefab 一致性、md5 一致性 | 已执行，全部通过 |
| 编译 | 未重编（整理文件前后 `.cs` 集合一致，共 38 个，产物 md5 未变） |
| 游戏内：部队界面升级、交易结算、工坊保护、任务面板 | **NOT RUN**（需实机） |
| 启动器 Issue Hint 是否报 Harmony 版本不符 | **NOT RUN**（需实机开启启动器） |

## 五、工具

`C:\Users\86249\Desktop\骑砍2\precheck\PatchScan`（net472 + 本地 Mono.Cecil，不联网）：

```
PatchScan.exe                  # 全模块补丁清单 -> module|dll|class|method|targetType|targetMember|kind
PatchScan.exe --versions       # 各 DLL 自身版本 + 对 0Harmony/UIExtenderEx/MCM 的引用版本
PatchScan.exe --attrs <类型名>  # 指定补丁类的全部特性（含 HarmonyPriority）
PatchScan.exe --strings <类型名># 指定类的字符串常量（用于识别 TargetMethod() 里的方法名）
PatchScan.exe --manual <模块>   # 手工 Patch（无特性）的调用点
```
补丁全集已导出到 `precheck\harmony-scan.txt`（2688 条）。注意：PowerShell 侧被本机策略拦截（`Add-Type` / `Invoke-Expression` / `.ps1` 执行），只能用这个 exe。
