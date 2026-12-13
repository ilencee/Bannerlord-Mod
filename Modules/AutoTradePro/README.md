# Auto Trade Pro（自动交易 Pro）

独立自动交易 Mod，基于 AutoTrader Redux 1.6.0 改造，面向 Bannerlord **v1.5.7**。
设置界面改用 MCM（MBOptionScreen），不再使用原版自造的 Gauntlet 设置窗。

## 署名与许可

- 原版 AutoTrader 由 **Eskalior** 创作，MIT 许可
- AutoTrader Redux 由 **joemamawon（Unknown-Won）** 维护，MIT 许可
- 本项目在其基础上修改，保留原 LICENSE.txt，并遵守其署名要求
- 保持免费，不得出售或放在付费墙后

## 依赖

- Bannerlord.ButterLib
- Bannerlord.MBOptionScreen 5.13.1
- CargoHolds（可选，War Sails 港口货舱用；会自动探测，探测失败会定期重试）

当前实现没有 Harmony Patch，界面注入通过反射完成，因此不再强制要求 Bannerlord.Harmony。

## 功能

### 基础（对齐 Redux 1.6.0）
- 城镇/村庄/商队/港口菜单一键自动交易
- 两套价格 AI：原版绿红颜色 / 自定义均价（搜索半径、距离加权）
- 先卖→补食物/硬木/坐骑→买→再卖的固定顺序
- 逐件买货、按利润÷稀缺资源占用排序
- 保留军饷、食物、硬木、战马、备用马；锁定物品不卖；任务物品不卖
- 港口货舱、War Sails 支持

### 补充优化（MCM 开关，默认关闭的除外）
- **避开敌对城镇**（默认开）：不与敌对势力交易，价格样本也排除
- **按关系过滤**：只与关系达标的势力交易
- **按工坊原料买货**：当地工坊需要的原料绕过利润阈值优先买
- **全自动档 1**：进城镇/港口自动交易（仍需点 Done）
- **全自动档 2**（实验性）：连 Done 都自动，**无确认、无 Cancel 回滚**
- **每日定时自动交易**（需同时开启档 2）
- **给自己的商队补给**：只补玩家家族旗下、停在当前城镇的商队

### 明确不做
- 跨城镇自动跑商（自动移动部队）——Redux 已能把别处价格纳入当前决策
- 盟友商队补给
- 多人模式

## 安装

1. 启动器中**停用原版 AutoTrader / AutoTrader Redux**（同名菜单会冲突）
2. 把本模块文件夹放到 `Mount & Blade II Bannerlord\Modules\AutoTradePro`
3. 启动器启用 AutoTradePro，并确认前置 Mod 已启用
4. 设置：游戏内 MCM 菜单 →「自动交易 Pro」
5. 界面文本为原生简体中文；若仍显示英文，请确认已用最新构建产物覆盖游戏目录中的模块文件

## 编译

```bash
cd src
dotnet build AutoTradePro.csproj -c Release -p:BannerlordGameDir="<Bannerlord 安装目录>"
```

或先设置环境变量 `BANNERLORD_GAME_DIR`。构建不再内置固定 `G:\...` 路径。产物在 `bin/Win64_Shipping_Client/`。

`src/GUI/` 与 `src/AutoTraderProfiles.cs` 是为兼容旧版本保留的未编译代码；设置界面完全由 MCM 提供，不要把这些文件当作当前生效实现。

## 补充优化的实现要点（返工后）

- **自动触发 / 定时**：不在 Campaign 事件回调里直接开交易界面（会与菜单/状态机冲突），改为事件里只做标记，在 `TickEvent` 延迟约 10 帧、确认无活跃交易后再执行。
- **定时交易**：`DailyTickEvent` 时若在大地图则只排队，等玩家进入城镇才执行——大地图没有交易对象，强行弹界面会崩溃。
- **商队补给**：独立在 `AfterSettlementEntered` + Tick 里执行（无交易界面时），玩家付钱、货进商队背包、城镇收钱，走原版 `DoneLogic()` 结算；不与玩家交易界面双重结算。
- **敌对/关系过滤 / 工坊原料**：价格采样始终保留当前城镇；工坊原料按城镇缓存，避免买货循环里反复遍历。

## 日志

日志文件：`Documents\Mount and Blade II Bannerlord\Configs\ModLogs\AutoTradePro.log`（每次启动游戏会重建）。

- **交易花钱明细**（MCM「其他」→「交易明细显示到信息栏」，默认开）：每次交易后在信息栏显示"拟支出 X、收入 Y、净支出 Z"，并按物品列出买入/卖出各前 5 项的数量、金额、均价，其余合并一行。在点 Done 真正结算后才显示，Cancel 则不显示。商队补给单独显示花费总额。
- **常规日志**（总是写入）：交易开始/结束、自动结算结果、商队补给数量、异常信息，同时游戏内弹消息。
- **详细日志**：在 MCM →「自动交易 Pro」→「其他」→ 打开「调试日志」。会记录逐件物品的价格、利润、判定原因、各城镇价格样本，方便排查"为什么买了/没买某物"。开启后交易会显著变慢，排查完记得关掉。

## 测试状态（如实标注）

| 项目 | 状态 |
|---|---|
| 编译 0 error / 0 warning | ✅ 实测通过（2026-12-06） |
| 游戏内加载、菜单出现、无红字 | **NOT RUN**（需用户实机） |
| 一键交易、Done 结算、Cancel 回滚 | **NOT RUN** |
| 全自动档 1 / 档 2 / 定时 | **NOT RUN**（档 2 为实验性，风险最高） |
| 商队补给、工坊原料、敌对/关系过滤 | **NOT RUN** |
| 与 TownComprehensiveServices / 原 AutoTrader 共存 | **NOT RUN**（务必停用原 AutoTrader） |
| 存档保存/重载、设置保留 | **NOT RUN** |

## 回滚

启动器停用 AutoTradePro，删除模块文件夹即可。不写战役存档，设置存 MCM 全局配置，随时可关。
