using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Menus;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// boss直聘（原飞鸽商会）：当地情报 + 全大陆人才招募。
    /// - 按人才类型（近战/远程/骑术/医术/交易/侦察）筛选流浪者，名次按相关技能总和排序；
    /// - v0.7.1：招募一律走原版流浪者对话（价格/同伴上限/入队时机均由原版决定），
    ///   旧的固定收费 + 赶路队列直接招募流程已整段删除。
    /// </summary>
    public class PigeonService : IPigeonService
    {
        public string Id { get { return "pigeon"; } }
        public string DisplayName { get { return "boss直聘"; } }
        public string MenuId { get { return "town_commercial_pigeon"; } }

        private const string IntelMenuId = "town_commercial_pigeon_intel";

        private const string IntelNameVariable = "YTMOD_PIGEON_INTEL_NAME";
        private const string IntelGarrisonVariable = "YTMOD_PIGEON_INTEL_GARRISON";
        private const string IntelProsperityVariable = "YTMOD_PIGEON_INTEL_PROSPERITY";
        private const string IntelGrainVariable = "YTMOD_PIGEON_INTEL_GRAIN";
        private const string CategoryVariable = "YTMOD_PIGEON_CATEGORY";

        // 人才类型：0=不限 1=近战 2=远程 3=骑术 4=外科医生 5=商贸 6=斥候 7=军需官 8=工程师。
        // 旧的 4/5/6 编号语义保留，只改名；7/8 为新增岗位分类。
        public int CurrentCategory { get; private set; }

        public bool IsAvailable(Town town)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return town != null && s != null && s.EnablePigeon;
        }

        private static TownComprehensiveServicesBehavior GetBehavior()
        {
            return Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<TownComprehensiveServicesBehavior>();
        }

        // 招募窗口（Gauntlet UI）复用的公开入口。
        public static string CategoryName(int category) { return GetCategoryName(category); }
        public static int CategoryScore(Hero h, int category) { return GetCategoryScore(h, category); }
        // v0.4 窗口名录上限：比旧菜单槽位大，超出的靠滚动条上下查看
        private const int WindowWandererLimit = 30;
        // "仅看附近"的距离阈值（游戏单位）。ASSEMBLY_CONFIRMED：MapDistanceModel.GetDistance(Settlement,Settlement,...)。
        private const float NearbyDistance = 150f;

        /// <summary>窗口名录：全地图流浪者，可选只保留当前城镇附近的人。</summary>
        public List<Hero> GetWanderersForWindow(int category, bool nearbyOnly)
        {
            Settlement current = Settlement.CurrentSettlement;
            if (!nearbyOnly || current == null)
            {
                return GetAvailableWanderers(category, WindowWandererLimit);
            }

            // 必须先按距离过滤再截断：旧实现先取全球前 30，如果这些人都很远，
            // 「仅看附近」会显示空列表，即使附近还有大量人才。
            List<Hero> all = GetAvailableWanderers(category, int.MaxValue);
            var filtered = new List<Hero>();
            var distanceModel = Campaign.Current.Models.MapDistanceModel;
            for (int i = 0; i < all.Count && filtered.Count < WindowWandererLimit; i++)
            {
                Hero h = all[i];
                Settlement at = h.StayingInSettlement;
                if (at == null) { filtered.Add(h); continue; } // 流浪四方的算近的
                float dist = distanceModel.GetDistance(current, at, false, false, MobileParty.NavigationType.Default);
                if (dist <= NearbyDistance) { filtered.Add(h); }
            }
            return filtered;
        }

        /// <summary>人才相对当前城镇的距离文本（供名录显示）。</summary>
        public static string GetDistanceText(Hero h)
        {
            if (h == null) { return ""; }
            Settlement current = Settlement.CurrentSettlement;
            Settlement at = h.StayingInSettlement;
            if (current == null || at == null) { return "流浪四方"; }
            if (at == current) { return "本地"; }
            try
            {
                float dist = Campaign.Current.Models.MapDistanceModel.GetDistance(current, at, false, false, MobileParty.NavigationType.Default);
                return Math.Round(dist) + " 里程";
            }
            catch (Exception) { return "距离未知"; }
        }
        public int CompanionCount { get { return GetCurrentCompanionCount(); } }
        public int CompanionLimit { get { return GetCompanionLimit(); } }

        /// <summary>
        /// 招募窗口右侧详情：返回原版全部 18 项技能的 (StringId, 中文名, 数值)。
        /// v0.7.2：原先只显示 8 项，这里补全到百科全书同款 18 项。
        /// StringId 与 DefaultSkills 属性名一致，供原版 SkillIconVisualWidget 使用。
        /// ASSEMBLY_CONFIRMED：DefaultSkills 各技能 StringId = 属性名（本机反射）。
        /// 注意：综合评分与专长仍只按原来的 8 项核心技能计算，避免名录数值和排序变化。
        /// </summary>
        public static List<KeyValuePair<string, KeyValuePair<string, int>>> GetSkillBreakdown(Hero h)
        {
            var list = GetCoreSkills(h);
            if (h == null) { return list; }
            AddSkill(list, "Crossbow", "弩", DefaultSkills.Crossbow, h);
            AddSkill(list, "Throwing", "投掷", DefaultSkills.Throwing, h);
            AddSkill(list, "Athletics", "运动", DefaultSkills.Athletics, h);
            AddSkill(list, "Crafting", "锻造", DefaultSkills.Crafting, h);
            AddSkill(list, "Tactics", "战术", DefaultSkills.Tactics, h);
            AddSkill(list, "Roguery", "盗贼", DefaultSkills.Roguery, h);
            AddSkill(list, "Charm", "魅力", DefaultSkills.Charm, h);
            AddSkill(list, "Leadership", "领导", DefaultSkills.Leadership, h);
            AddSkill(list, "Steward", "管理", DefaultSkills.Steward, h);
            AddSkill(list, "Engineering", "工程", DefaultSkills.Engineering, h);
            return list;
        }

        /// <summary>综合评分 / 专长用的 8 项核心技能，保持历史算法不变。</summary>
        private static List<KeyValuePair<string, KeyValuePair<string, int>>> GetCoreSkills(Hero h)
        {
            var list = new List<KeyValuePair<string, KeyValuePair<string, int>>>();
            if (h == null) { return list; }
            AddSkill(list, "OneHanded", "单手", DefaultSkills.OneHanded, h);
            AddSkill(list, "TwoHanded", "双手", DefaultSkills.TwoHanded, h);
            AddSkill(list, "Polearm", "长柄", DefaultSkills.Polearm, h);
            AddSkill(list, "Bow", "弓箭", DefaultSkills.Bow, h);
            AddSkill(list, "Riding", "骑术", DefaultSkills.Riding, h);
            AddSkill(list, "Medicine", "医术", DefaultSkills.Medicine, h);
            AddSkill(list, "Trade", "交易", DefaultSkills.Trade, h);
            AddSkill(list, "Scouting", "侦察", DefaultSkills.Scouting, h);
            return list;
        }

        private static void AddSkill(List<KeyValuePair<string, KeyValuePair<string, int>>> list,
            string id, string cnName, SkillObject skill, Hero h)
        {
            int value = skill == null ? 0 : h.GetSkillValue(skill);
            list.Add(new KeyValuePair<string, KeyValuePair<string, int>>(id,
                new KeyValuePair<string, int>(cnName, value)));
        }

        /// <summary>综合评分：仍按原版 8 项核心技能之和（不随右侧技能补全变化）。</summary>
        public static int GetOverallScore(Hero h)
        {
            var breakdown = GetCoreSkills(h);
            int total = 0;
            for (int i = 0; i < breakdown.Count; i++) { total += breakdown[i].Value.Value; }
            return total;
        }

        /// <summary>专长：8 项核心技能里数值最高的中文名（算法不变）。</summary>
        public static string GetBestSkillName(Hero h)
        {
            var breakdown = GetCoreSkills(h);
            int best = -1; string name = "—";
            for (int i = 0; i < breakdown.Count; i++)
            {
                if (breakdown[i].Value.Value > best) { best = breakdown[i].Value.Value; name = breakdown[i].Value.Key; }
            }
            return name;
        }

        private static string GetCategoryName(int category)
        {
            switch (category)
            {
                case 1: return "近战强者";
                case 2: return "远程好手";
                case 3: return "骑术高手";
                case 4: return "外科医生";
                case 5: return "商贸人才";
                case 6: return "斥候";
                case 7: return "军需官";
                case 8: return "工程师";
                default: return "不限类型";
            }
        }

        // 按类型计算技能分；不限类型时按等级与技能总和粗排。
        private static int GetCategoryScore(Hero h, int category)
        {
            if (h == null) { return 0; }
            switch (category)
            {
                case 1:
                    return h.GetSkillValue(DefaultSkills.OneHanded) + h.GetSkillValue(DefaultSkills.TwoHanded)
                           + h.GetSkillValue(DefaultSkills.Polearm);
                case 2:
                    return h.GetSkillValue(DefaultSkills.Bow) + h.GetSkillValue(DefaultSkills.Crossbow);
                case 3:
                    return h.GetSkillValue(DefaultSkills.Riding);
                case 4:
                    return h.GetSkillValue(DefaultSkills.Medicine);
                case 5:
                    return h.GetSkillValue(DefaultSkills.Trade);
                case 6:
                    return h.GetSkillValue(DefaultSkills.Scouting);
                case 7:
                    return h.GetSkillValue(DefaultSkills.Steward) + h.GetSkillValue(DefaultSkills.Trade);
                case 8:
                    return h.GetSkillValue(DefaultSkills.Engineering);
                default:
                    return h.Level + h.GetSkillValue(DefaultSkills.Leadership) + h.GetSkillValue(DefaultSkills.Trade);
            }
        }

        // 列出全地图流浪者（不限文化）。
        public List<Hero> GetAvailableWanderers()
        {
            return GetAvailableWanderers(CurrentCategory, WindowWandererLimit);
        }

        /// <summary>返回全地图流浪者，按类型排序，最多 max 个。窗口用较大上限 + 滚动条。</summary>
        public List<Hero> GetAvailableWanderers(int category, int max)
        {
            List<Hero> allHeroes = new List<Hero>(Hero.FindAll(h =>
                h != null && h.IsWanderer && h.IsAlive && h.Clan == null
                && !h.IsPlayerCompanion));

            TownComprehensiveServicesBehavior behavior = GetBehavior();
            List<Hero> result = new List<Hero>();
            for (int i = 0; i < allHeroes.Count; i++)
            {
                Hero h = allHeroes[i];
                if (behavior != null && behavior.PendingRecruits.ContainsKey(h.StringId)) { continue; }
                result.Add(h);
            }

            // 按当前人才类型排序，让最匹配的人排前面。
            // v0.4.1：先把分数算好再排序。原先比较器里每次都调 GetCategoryScore（读 3~8 次技能属性），
            // 排序 O(n log n) 次 ≈ 上万次属性访问；预计算后只算 n 次。
            if (result.Count > 0)
            {
                List<KeyValuePair<int, Hero>> scored = new List<KeyValuePair<int, Hero>>(result.Count);
                for (int i = 0; i < result.Count; i++)
                {
                    scored.Add(new KeyValuePair<int, Hero>(GetCategoryScore(result[i], category), result[i]));
                }
                scored.Sort((a, b) => b.Key.CompareTo(a.Key));

                List<Hero> ordered = new List<Hero>(scored.Count);
                for (int i = 0; i < scored.Count; i++) { ordered.Add(scored[i].Value); }
                result = ordered;
            }

            if (max > 0 && result.Count > max) { result.RemoveRange(max, result.Count - max); }
            return result;
        }

        /// <summary>v0.7.1：同伴上限完全使用原版值，不再叠加 MCM 的额外名额。</summary>
        private static int GetCompanionLimit()
        {
            return Clan.PlayerClan == null ? 0 : Clan.PlayerClan.CompanionLimit;
        }

        private static int GetCurrentCompanionCount()
        {
            return Clan.PlayerClan == null ? 0 : Clan.PlayerClan.Companions.Count;
        }

        public void RegisterMenu(CampaignGameStarter starter)
        {
            ModLogger.Log("[TownComprehensiveServices] PigeonService.RegisterMenu");

            starter.AddGameMenu(MenuId,
                "boss直聘\n总部设于城镇，可查询当地情报或延请全大陆的人才。",
                args =>
                {
                    MBTextManager.SetTextVariable(CategoryVariable, GetCategoryName(CurrentCategory), false);
                });

            starter.AddGameMenuOption(MenuId, "pigeon_intel", "查询当地情报",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    return true;
                },
                args => GameMenu.SwitchToMenu(IntelMenuId));

            // v0.4：招募人才改为 Gauntlet 列表面板（类似 ImprovedGarrisons 招募窗口），
            // 不再是逐人点选的游戏菜单选项。点击直接弹出窗口。
            starter.AddGameMenuOption(MenuId, "pigeon_recruit", "按人才类型招募（列表窗口）",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    return true;
                },
                args =>
                {
                    TownComprehensiveServices.UI.RecruitWindow.Show();
                });

            starter.AddGameMenuOption(MenuId, "pigeon_category", "切换人才类型（当前：" + "{" + CategoryVariable + "}" + "）",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                    return true;
                },
                args =>
                {
                    CurrentCategory = (CurrentCategory + 1) % 9;
                    MBTextManager.SetTextVariable(CategoryVariable, GetCategoryName(CurrentCategory), false);
                    InformationManager.DisplayMessage(new InformationMessage(
                        "人才类型已切换为：" + GetCategoryName(CurrentCategory)));
                });

            AddBackAndLeave(starter, MenuId);
            RegisterIntelMenu(starter);
        }

        private void RegisterIntelMenu(CampaignGameStarter starter)
        {
            starter.AddGameMenu(IntelMenuId,
                "飞鸽情报 - {" + IntelNameVariable + "}\n" +
                "驻军：{" + IntelGarrisonVariable + "}\n" +
                "繁荣度：{" + IntelProsperityVariable + "}\n" +
                "谷物单价：{" + IntelGrainVariable + "} 第纳尔",
                args =>
                {
                    Town town = CommercialStreetMenus.GetCurrentTown();
                    if (town == null)
                    {
                        MBTextManager.SetTextVariable(IntelNameVariable, "未知地点", false);
                        MBTextManager.SetTextVariable(IntelGarrisonVariable, "—", false);
                        MBTextManager.SetTextVariable(IntelProsperityVariable, "—", false);
                        MBTextManager.SetTextVariable(IntelGrainVariable, "—", false);
                        return;
                    }

                    MBTextManager.SetTextVariable(IntelNameVariable, town.Name.ToString(), false);

                    int garrison = 0;
                    if (town.Settlement != null && town.Settlement.Party != null)
                    {
                        garrison = town.Settlement.Party.MemberRoster.TotalManCount;
                    }
                    MBTextManager.SetTextVariable(IntelGarrisonVariable, garrison.ToString(), false);
                    MBTextManager.SetTextVariable(IntelProsperityVariable, town.Prosperity.ToString("0"), false);

                    ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>("grain");
                    int price = grain == null ? 0 : town.GetItemPrice(grain, MobileParty.MainParty, true);
                    MBTextManager.SetTextVariable(IntelGrainVariable, price.ToString(), false);
                });

            AddBackAndLeave(starter, IntelMenuId);
        }

        private static void AddBackAndLeave(CampaignGameStarter starter, string menuId)
        {
            starter.AddGameMenuOption(menuId, menuId + "_back", "返回商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => GameMenu.SwitchToMenu(CommercialStreetMenus.MainMenuId));

            starter.AddGameMenuOption(menuId, menuId + "_leave", "离开",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                    return true;
                },
                args => CommercialStreetMenus.ReturnToOrigin());
        }
    }
}
