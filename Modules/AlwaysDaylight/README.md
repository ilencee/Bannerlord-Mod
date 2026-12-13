# 光照时间锁定（Light Time Lock）v1.3.1

让大地图和任务场景（野战、攻城、城镇/村庄、藏身处等）的**画面时刻**锁定到指定时间，而游戏内真实战役时间照常流逝。不改时间流速、不写存档、不影响任务/商店/AI。

**v1.3.1 的核心实现**：进场时一次性把“游戏读到的时间”换成锁定时刻，让游戏**自己按这个时刻原版烘焙整套大气**（太阳、天空、雾、曝光、季节、雨雪、温湿度、风浪等），而不是事后手工拼光照。

---

## 功能一览

| 功能 | 说明 |
| --- | --- |
| 大地图画面锁定 | 大地图氛围与地表色阶锁定到「大地图光照时间」，真实时间照常走 |
| 任务场景原生烘焙 | 进场时按「战役光照时间」生成整套原版 `AtmosphereInfo`，夜间进战场不再黑 |
| 统一时间基准 | 太阳、天空、天气、季节、温湿度、风浪全部读同一个目标时间，不会出现“白天太阳+夜晚天气”的混合体 |
| 两个独立范围开关 | 大地图与任务场景分别控制，互不影响 |
| 双时刻 | 大地图时刻与战役时刻可独立设置，默认战役跟随大地图 |
| 玩法判定 | 坐骑夜间减速、AI 夜间射偏可按真实战役时间判定（可关） |
| 右下角时钟 | 大地图时间嵌入原生信息栏；战斗显示一行紧凑时间 |
| 自检日志 | 验证补丁是否生效，记录原始时间→应用时间 |

---

## 游戏内设置（Mod Options）

进入游戏 **选项 → Mod Options → 光照时间锁定**。全部即时生效，无需重启：

| 设置项 | 默认 | 作用 |
| --- | -- | -- |
| **启用 Mod 总开关** | 开 | 所有功能总开关。关闭后画面恢复真实昼夜、时钟消失、诊断停止，等同于未安装 |
| **大地图光照时间（小时）** | 12 | 大地图画面锁定的时刻，0–24，支持小数 |
| **战役光照跟随大地图** | 开 | 开启时战役时刻 = 大地图时刻；关闭瞬间冻结当前大地图时刻，改用下面的独立值 |
| **战役光照时间（小时）** | 12 | 任务场景锁定的时刻；仅在“跟随”关闭时生效。战斗中修改会弹窗确认并**重开当前野战** |
| **大地图覆盖开关** | 开 | 开=大地图画面锁定；关=大地图保持真实昼夜。不影响任务场景 |
| **战役覆盖开关** | 开 | 开=进场大气按锁定时刻原版生成；关=任务场景保持真实昼夜。不影响大地图 |
| **战斗中实时改光照（已失效）** | 关 | 仅兼容旧配置，**无任何效果**。战斗中改时刻走确认+重开野战 |
| **玩法判定按真实时间** | 开 | 夜间坐骑减速、AI 夜间射偏按真实战役时间算 |
| **显示右下角时钟** | 开 | 时钟独立开关 |
| **时钟显示真实时间** | 开 | 显示战役真实小时，如 `23` |
| **时钟显示光照时间** | 关 | 显示画面锁定小时。大地图显示大地图时刻，战斗显示战役时刻 |
| **诊断日志** | 开 | 写自检报告到 `ModLogs\AlwaysDaylight.log` |

> 两个时钟显示开关独立：只开真实=`23|--`；只开画面=`--|12`；都开=`23|12`。

---

## 实现方式（v1.3.1）

### 1. 两套时间系统互不干扰

| 系统 | 本 Mod 是否改动 |
| --- | -- |
| `CampaignTime` / `Campaign.TickMapTime` / `MapTimeTracker` / `SpeedUpMultiplier` | **不改**，战役时钟和时间流速完全原样 |
| `Scene.TimeOfDay` | 引擎场景时间数值，写入时替换成锁定小时（仅保证数值一致，不负责整套大气） |
| `Scene.IsDayTime` | 玩法判定用；按真实 `CampaignTime` 或原版逻辑，由设置决定 |
| `MapColorGradeManager.TimeOfDay` | 大地图氛围/色阶时间，替换为「大地图光照时间」 |
| `DefaultMapWeatherModel.GetAtmosphereModel` | **核心**：进场时生成整套大气的入口，只在调用期间替换时间入参 |

### 2. 进场大气的四步流程

这套流程全部集中在 `src/Patches/VanillaEntryAtmospherePatch.cs` 的 `BattleTimeContext`，并由 `SubModule.ApplyPatches()` 手工注册 Harmony 补丁：

1. **捕获原始战场时间**  
   `GetAtmosphereModel` 的 Prefix 在覆盖开启前读 `CampaignTime.Now`，保存原始时刻（`realHour`）。

2. **生成目标时间**  
   取 `DaylightRuntime.CampaignHour`（锁定小时），算出“同一天、同一季节、只换小时”的 `CampaignTime`。这一步只改画面用的时间，不动真实战役时钟。

3. **在天空/大气初始化之前完成覆盖**  
   Prefix 挂在 `DefaultMapWeatherModel.GetAtmosphereModel(CampaignVec2)` 上。这是托管代码中生成 `AtmosphereInfo` 的最早统一入口，早于场景创建和 `MissionInitializerRecord.AtmosphereOnCampaign` 烘焙。覆盖只在这个方法调用期间存在，Finalizer 负责复位。

4. **所有环境读同一个时间基准**  
   - `CampaignTime.Now` 的 Prefix：上下文有效时返回目标 `CampaignTime`。
   - `DefaultMapWeatherModel.GetHourOfDay` 的 Prefix：上下文有效时返回同一个目标小时；**上下文外完全放行原版**，不再全局覆盖。
   - 因此游戏自己的天气模型在生成太阳、天空、雾、曝光、季节、雨雪、温湿度、风浪时，读到的都是同一时刻。

结果：`AtmosphereInfo` 是游戏按锁定时刻**原样生成**的，不是 Mod 手工拼出来的。v1.1.x 的逐字段手工推场景代码（`SceneRefresh.ApplyAtmosphereToScene`）和天气模型缓存（`WeatherModelCache`）已在 v1.3.1 中删除。

### 3. 重入与线程安全

- `BattleTimeContext` 用 `[ThreadStatic]` + 深度计数：只有最外层捕获原始时间和目标时间；重入时沿用外层上下文，内层 Finalizer 不会提前复位外层。
- 大地图时钟缓存用 `ConcurrentDictionary`，避免 MCM setter 在非 UI 线程清理时破坏集合。
- 运行时配置字段统一用 `volatile`，保证 UI 线程与游戏 Patch 回调之间的可见性。
- Harmony 补丁全部手工注册，相关类**不再带 `[HarmonyPatch]` 属性**，避免将来误加 `PatchAll` 导致重复挂载。

### 4. 战斗中改时刻为什么仍要重开野战

原版战斗环境是进场时的一次性快照，任务期间 `CampaignTime` 冻结，天气/昼夜不会随时间变化。引擎没有把完整 `AtmosphereInfo` 应用到已加载场景的公开接口，所以战斗中改时刻只能：

**弹窗确认 → 结束当前野战 → 按新时刻重新进场 → 游戏重新原生烘焙。**

城镇、围城等场景不支持自动重开，新时刻在下次进场生效。“已失效”的实验开关只是兼容旧配置，不改变这个行为。

### 5. 大地图与战斗的天气行为

- **战斗场景**：整场战斗环境保持进场时那份原版快照，不会随真实时间变化；只有云、旗帜、水面等动画在动。
- **大地图**：天气仍按真实战役时间演变；只有画面时刻/地表色阶被锁定。`GetHourOfDay` 在大气烘焙之外已放行原版。

---

## 时间流逝速度

本 Mod 不改时间速度。真正的计时代码 `Campaign.TickMapTime(realDt)` 和 `MapTimeTracker` 完全未被触碰；快进倍率 `SpeedUpMultiplier`（默认 4）也是原厂行为。时间流逝感与是否安装本 Mod 无关。

---

## 依赖

- **Bannerlord.Harmony**
- **Bannerlord.MBOptionScreen（MCM）v5.13.1**（提供游戏内设置界面）
- 时钟使用游戏自带 Gauntlet UI，无其他第三方 UI 依赖

---

## 编译与安装

编译（PowerShell）：

```powershell
.\build.ps1 -BannerlordGameDir '<Bannerlord 安装目录>'
# 或
dotnet build '.\src\AlwaysDaylight.csproj' -c Release -p:BannerlordGameDir='<Bannerlord 安装目录>'
```

**完全退出游戏和启动器后**，运行安装脚本：

```bat
update-after-close-game.bat "<Bannerlord 安装目录>"
```

也可以设置环境变量 `BANNERLORD_GAME_DIR`。脚本会读取参数、环境变量或常见 Steam 安装路径，并复制 `AlwaysDaylight.dll`、`SubModule.xml`、`README.md` 和 `GUI` 资源。只覆盖 DLL 不拷 `GUI` 会导致战斗时钟不显示。

启动器里勾选 **Light Time Lock**（Id: `AlwaysDaylight`），并确保 Harmony 与 MCM 排在它之前加载（SubModule.xml 已声明依赖）。

---

## 自检与诊断日志

诊断代码全部 try/catch，不会导致游戏崩溃。日志位置：

```
<用户文档目录>\Mount and Blade II Bannerlord\Configs\ModLogs\AlwaysDaylight.log
```

每次启动会覆盖上次会话日志；运行期超过 5 MB 会轮转为 `AlwaysDaylight.log.old`。

关键信息：

1. **PATCH** — 每个 Harmony 补丁是否挂上。
2. **VERIFY** — 用 Harmony 复查目标方法上确实存在本 Mod 的 Prefix（`ACTIVE` / `NOT ACTIVE`）。
3. **SAMPLE** — 原始值→应用值，如 `game wrote 23 -> applied 12`；战役大气记为 `GetHourOfDay -> applied 12`。
4. **ATMOSPHERE** — 完整大气字段指纹，含 `realHour=23 appliedHour=12`；未启用进场覆盖时显示 `timeOverride=off`。
5. **LIVE** — 战斗中每 5 秒采样场景光照，确认进场后没有被再次改动。
6. **SETTING / UI / Hits / VERDICT** — 设置变更、时钟事件、补丁命中次数、总结论（`OK` / `PROBLEM` / `INCONCLUSIVE`）。

判断标准：`VERIFY` 全 `ACTIVE`，`ATMOSPHERE` 的 `appliedHour` 等于你设置的战役时刻，且 `realHour` 是真实战役小时。

---

## 已知限制与排错

- 大地图夜景 color grade 在覆盖开启时按白天处理，夜间氛围会消失（关掉大地图覆盖或总开关即恢复）。
- 战场光照依赖游戏默认 `DefaultMapWeatherModel`。若其他 Mod 替换了天气模型，战场/城镇光照会静默失效（大地图仍正常）；日志表现为 `GetAtmosphereModel` 的 Prefix 未命中、无 `ATMOSPHERE` 行或 `timeOverride=off`。
- 与其他改天气、天空盒、场景时间的 Mod 可能冲突。
- `CampaignTime` 在战斗任务期间冻结，`IsDayTime` 反映进场那一刻的真实时间——与原版一致。
- 战斗时钟只在 `MissionScreen` 存在，打开覆盖界面时暂时隐藏；每次离开战斗会释放 movie，释放失败会写 `[ERROR]`。
- 场景仍黑：检查 `VERIFY` 与 `ATMOSPHERE`，确认 `appliedHour` 是否正确；若补丁失败把 `[ERROR]` 行发我。
- Mod Options 里看不到设置：确认 MCM 已启用且排在 AlwaysDaylight 之前。
- 战斗时钟不显示：确认 `GUI\Prefabs\AlwaysDaylightClock.xml` 和 `GUI\Brushes\AlwaysDaylight.xml` 存在，日志搜 `[UI]`。
