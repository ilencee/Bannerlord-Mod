using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Services;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Menus
{
    /// <summary>
    /// 商业街菜单集合。
    /// - 在原版 “town”（城镇）菜单注入“前往商业街”入口；
    ///   与 AutoTrader 等主流 Mod 一致：交易/服务类入口都放在定居点菜单，大地图没有可注入的常驻菜单。
    /// - 进入时记录来源菜单，主菜单与各子菜单的“返回”原路返回；
    /// - 商业街主菜单遍历 ServiceRegistry 生成各服务子菜单入口，
    ///   后续新增服务只需在注册表 Add 一次，无需改动本文件；
    /// - 入口显示由 “MCM 开关 + service.IsAvailable(town)” 共同决定。
    /// </summary>
    public static class CommercialStreetMenus
    {
        public const string MainMenuId = "town_commercial_street";

        // v1.5.7（及 v1.2.x / v1.3.x）原版城镇菜单的 StringId 都是 "town"。
        private const string TownMenuId = "town";

        // 记录玩家是从哪个菜单进入商业街的，供“返回”使用。
        private static string _returnMenuId = TownMenuId;

        public static string ReturnMenuId
        {
            get { return string.IsNullOrEmpty(_returnMenuId) ? TownMenuId : _returnMenuId; }
        }

        // 供各服务菜单的“离开/返回”统一调用，保证从哪进就从哪回。
        public static void ReturnToOrigin()
        {
            GameMenu.SwitchToMenu(ReturnMenuId);
        }

        /// <summary>
        /// 诊断：把所有已注册的游戏菜单 ID 写入日志，用于确认城镇菜单的真实 StringId。
        /// 通过反射读 GameMenuManager._gameMenus（ASSEMBLY_CONFIRMED：Dictionary&lt;string,GameMenu&gt;）。
        /// </summary>
        public static void DumpGameMenus(string phase)
        {
            try
            {
                if (Campaign.Current == null || Campaign.Current.GameMenuManager == null)
                {
                    ModLogger.Log("DumpGameMenus(" + phase + "): Campaign/Manager 未就绪");
                    return;
                }
                var field = typeof(TaleWorlds.CampaignSystem.GameMenus.GameMenuManager).GetField("_gameMenus",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (field == null) { ModLogger.Warn("DumpGameMenus: 找不到 _gameMenus 字段"); return; }
                var dict = field.GetValue(Campaign.Current.GameMenuManager) as System.Collections.IDictionary;
                if (dict == null) { ModLogger.Warn("DumpGameMenus: _gameMenus 不是字典"); return; }

                var ids = new List<string>();
                foreach (System.Collections.DictionaryEntry entry in dict)
                {
                    string id = entry.Key == null ? "" : entry.Key.ToString();
                    if (id.ToLower().Contains("town") || id == "town"
                        || id.ToLower().Contains("commerce") || id.ToLower().Contains("market"))
                    {
                        ids.Add(id);
                    }
                }
                ids.Sort();
                ModLogger.Log("DumpGameMenus(" + phase + ") 城镇/市场相关菜单ID=[" + string.Join(", ", ids) + "]");
                ModLogger.Log("DumpGameMenus(" + phase + ") 菜单总数=" + dict.Count);
            }
            catch (Exception e)
            {
                ModLogger.Error("DumpGameMenus(" + phase + ") 异常", e);
            }
        }

        public static Town GetCurrentTown()
        {
            // Settlement.CurrentSettlement 是当前玩家所在的定居点（城镇/城堡/村庄）；
            // 在大地图上为 null，此时 town == null 表示“不在城镇”。
            // 兼容写法：若个别版本该静态属性变更，可用
            //   Hero.MainHero.CurrentSettlement != null ? Hero.MainHero.CurrentSettlement.Town : null
            Settlement settlement = Settlement.CurrentSettlement;
            return settlement == null ? null : settlement.Town;
        }

        // 从当前菜单位置读取 StringId，记录来源；失败时回退到传入的 menuId。
        private static void RememberReturnMenu(MenuCallbackArgs args, string fallbackMenuId)
        {
            try
            {
                if (args != null && args.MenuContext != null && args.MenuContext.GameMenu != null
                    && !string.IsNullOrEmpty(args.MenuContext.GameMenu.StringId))
                {
                    _returnMenuId = args.MenuContext.GameMenu.StringId;
                    return;
                }
            }
            catch (Exception e)
            {
                ModLogger.Log("[TownComprehensiveServices] 读取来源菜单 Id 失败", e);
            }

            _returnMenuId = fallbackMenuId;
        }

        public static void RegisterMenus(CampaignGameStarter starter)
        {
            ModLogger.Log("CommercialStreetMenus.RegisterMenus 开始，宿主菜单ID=" + TownMenuId
                + "，服务数=" + ServiceRegistry.Services.Count);

            // 城镇入口：必须站在城镇里才显示（town 菜单本身即代表在城镇）。
            try
            {
                AddEntryOption(starter, TownMenuId, "enter_commercial_street", 5);
                ModLogger.Log("城镇入口选项注册成功（hostMenuId=" + TownMenuId + "）");
            }
            catch (Exception e)
            {
                ModLogger.Error("城镇入口选项注册失败", e);
            }

            // 商业街主菜单：overlay 用默认 None，避免 GameOverlays 命名空间在版本间移动。
            starter.AddGameMenu(MainMenuId, "商业街\n欢迎来到卡拉迪亚的商业街，请选择服务。", args => { });

            // 遍历服务注册表，动态生成入口。
            for (int i = 0; i < ServiceRegistry.Services.Count; i++)
            {
                ITownService service = ServiceRegistry.Services[i];
                AddServiceOption(starter, service);
            }

            // v0.6.5：捐赠中心 / 部队训练 两个菜单已按用户要求移除（不再生成入口与子菜单）。
            // 物资捐赠仍走交易界面的「捐赠」模式；TrainService 保留但暂无入口。

            // 主菜单的返回与离开：返回时原路回到来源菜单。
            starter.AddGameMenuOption(MainMenuId, "commercial_street_back", "返回",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => ReturnToOrigin());

            starter.AddGameMenuOption(MainMenuId, "commercial_street_leave", "离开商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                    return true;
                },
                args =>
                {
                    ModLogger.Log("[TownComprehensiveServices] 离开商业街，返回 " + ReturnMenuId);
                    GameMenu.ExitToLast();
                });

            // 让各服务注册自己的子菜单。
            for (int i = 0; i < ServiceRegistry.Services.Count; i++)
            {
                ServiceRegistry.Services[i].RegisterMenu(starter);
            }
        }

        private static void AddEntryOption(CampaignGameStarter starter, string hostMenuId, string optionId, int index)
        {
            starter.AddGameMenuOption(hostMenuId, optionId, "前往商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    return true;
                },
                args =>
                {
                    RememberReturnMenu(args, hostMenuId);
                    ModLogger.Log("[TownComprehensiveServices] 进入商业街，来源菜单=" + ReturnMenuId);
                    GameMenu.SwitchToMenu(MainMenuId);
                },
                false,
                index);
        }

        private static void AddServiceOption(CampaignGameStarter starter, ITownService service)
        {
            // 把 MCM 开关与具体服务Id绑定；后续新增服务请在此补一条 case。
            Func<bool> enabled;
            switch (service.Id)
            {
                case "bank":
                    enabled = () => { var s = TownComprehensiveServicesSettings.Instance; return s != null && s.EnableBank; };
                    break;
                case "granary":
                    enabled = () => { var s = TownComprehensiveServicesSettings.Instance; return s != null && s.EnableGranary; };
                    break;
                case "clinic":
                    enabled = () => { var s = TownComprehensiveServicesSettings.Instance; return s != null && s.EnableClinic; };
                    break;
                case "pigeon":
                    enabled = () => { var s = TownComprehensiveServicesSettings.Instance; return s != null && s.EnablePigeon; };
                    break;
                case "workshop_protection":
                    enabled = () => { var s = TownComprehensiveServicesSettings.Instance; return s != null && s.EnableWorkshopProtection; };
                    break;
                case "task_board":
                    enabled = () => { var s = TownComprehensiveServicesSettings.Instance; return s != null && s.EnableTaskBoard; };
                    break;
                default:
                    enabled = () => true;
                    break;
            }

            string optionId = "commercial_street_" + service.Id;
            string displayName = service.DisplayName;

            starter.AddGameMenuOption(MainMenuId, optionId, displayName,
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;

                    // 未开启的服务（MCM 开关关闭）：保留入口但禁用并提示；
                    // 已开启的服务：由 IsAvailable 决定可否进入。
                    if (!enabled())
                    {
                        args.IsEnabled = false;
                        args.Tooltip = new TextObject("该服务未启用，请在 MCM 中开启。", null);
                        return true;
                    }

                    bool ok = service.IsAvailable(GetCurrentTown());
                    args.IsEnabled = ok;
                    if (!ok)
                    {
                        args.Tooltip = new TextObject("当前条件下该服务不可用。", null);
                    }

                    return true;
                },
                args =>
                {
                    if (!enabled() || !service.IsAvailable(GetCurrentTown()))
                    {
                        // 理论上禁用选项后不会触发，这里做兜底，避免直接点进去。
                        InformationManager.DisplayMessage(new InformationMessage("该服务当前不可用。"));
                        return;
                    }

                    // v0.4：boss直聘入口直接弹招募窗口，不再先进中间菜单让用户点第二次。
                    if (service.Id == "pigeon")
                    {
                        ModLogger.Log("[TownComprehensiveServices] boss直聘入口直接弹出招募窗口");
                        TownComprehensiveServices.UI.RecruitWindow.Show();
                        return;
                    }

                    // v0.5：任务面板入口直接弹窗，不再先进中间菜单。
                    if (service.Id == "task_board")
                    {
                        ModLogger.Log("[TownComprehensiveServices] 任务面板入口直接弹出窗口");
                        TownComprehensiveServices.UI.TaskBoardWindow.Show();
                        return;
                    }

                    ModLogger.Log("[TownComprehensiveServices] 进入服务菜单 serviceId=" + service.Id);
                    GameMenu.SwitchToMenu(service.MenuId);
                });
        }

    }
}
