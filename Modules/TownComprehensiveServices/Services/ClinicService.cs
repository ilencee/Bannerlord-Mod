using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Menus;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// 战地诊所：菜单只有两个选项——治疗主角与同伴、治疗队伍全体人员。
    /// 收费公式：缺失生命值（或伤兵人数）× 每点收费 × 医术折扣（最多 50%）。
    /// 治疗瞬间完成，不引入等待或冷却。
    /// </summary>
    public class ClinicService : IClinicService
    {
        public string Id { get { return "clinic"; } }
        public string DisplayName { get { return "战地诊所"; } }
        public string MenuId { get { return "town_commercial_clinic"; } }

        private const string MissingVariable = "YTMOD_CLINIC_MISSING";
        private const string CompanionVariable = "YTMOD_CLINIC_COMPANIONS";
        private const string WoundedVariable = "YTMOD_CLINIC_WOUNDED";
        private const string HeroesFeeVariable = "YTMOD_CLINIC_HEROES_FEE";
        private const string TroopsFeeVariable = "YTMOD_CLINIC_TROOPS_FEE";

        public bool IsAvailable(Town town)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return town != null && s != null && s.EnableClinic;
        }

        // 医术折扣：每级减少配置的比例，累计最多 50%。
        private static float GetMedicineFactor()
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            int medicine = Hero.MainHero == null ? 0 : Hero.MainHero.GetSkillValue(DefaultSkills.Medicine);
            float discount = medicine * (s == null ? 0.01f : s.ClinicSkillDiscountPerLevel);
            if (discount > 0.5f) { discount = 0.5f; }
            if (discount < 0f) { discount = 0f; }
            return 1f - discount;
        }

        private static int CalcHeroFee(int missingHp)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            float perHit = s == null ? 2f : s.ClinicFeePerHitPoint;
            return (int)Math.Ceiling(missingHp * perHit * GetMedicineFactor());
        }

        private static int CalcTroopsFee(int woundedCount)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            float perHit = s == null ? 2f : s.ClinicFeePerHitPoint;
            return (int)Math.Ceiling(woundedCount * perHit * GetMedicineFactor());
        }

        // 收集受伤的主角与同伴（不含已阵亡者）。
        private static List<Hero> GetInjuredHeroes()
        {
            List<Hero> list = new List<Hero>();

            Hero main = Hero.MainHero;
            if (main != null && main.IsAlive && main.HitPoints < main.MaxHitPoints) { list.Add(main); }

            if (Clan.PlayerClan != null && Clan.PlayerClan.Companions != null)
            {
                foreach (Hero h in Clan.PlayerClan.Companions)
                {
                    if (h == null || !h.IsAlive || h == Hero.MainHero) { continue; }
                    if (h.HitPoints < h.MaxHitPoints) { list.Add(h); }
                }
            }

            return list;
        }

        private static int GetWoundedCount()
        {
            TroopRoster roster = Hero.MainHero != null && Hero.MainHero.PartyBelongedTo != null
                ? Hero.MainHero.PartyBelongedTo.Party.MemberRoster : null;
            return roster == null ? 0 : roster.TotalWounded;
        }

        // 治疗单个英雄（瞬间），按缺失生命收费。
        private static bool HealHero(Hero hero, ref int totalFee, ref int healedCount)
        {
            if (hero == null || !hero.IsAlive || Hero.MainHero == null) { return false; }

            int missing = hero.MaxHitPoints - hero.HitPoints;
            if (missing <= 0) { return false; }

            int fee = CalcHeroFee(missing);
            if (Hero.MainHero.Gold < fee) { return false; }

            Hero.MainHero.Gold -= fee;
            hero.Heal(missing, false); // 瞬间治疗，不写任何冷却
            totalFee += fee;
            healedCount++;
            ModLogger.Log("[TownComprehensiveServices] 治疗完成 hero=" + hero.StringId + " missing=" + missing + " fee=" + fee);
            return true;
        }

        // 治愈全部伤兵（瞬间），按伤兵人数收费。
        private static bool HealAllTroops(ref int totalFee)
        {
            if (Hero.MainHero == null || Hero.MainHero.PartyBelongedTo == null) { return false; }
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            if (s == null || !s.ClinicTreatTroops) { return false; }

            TroopRoster roster = Hero.MainHero.PartyBelongedTo.Party.MemberRoster;
            if (roster == null || roster.TotalWounded <= 0) { return false; }

            int wounded = roster.TotalWounded;
            int fee = CalcTroopsFee(wounded);
            if (Hero.MainHero.Gold < fee) { return false; }

            Hero.MainHero.Gold -= fee;
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster.GetElementWoundedNumber(i) > 0) { roster.SetElementWoundedNumber(i, 0); }
            }
            totalFee += fee;
            ModLogger.Log("[TownComprehensiveServices] 伤兵治疗完成 count=" + wounded + " fee=" + fee);
            return true;
        }

        public bool TreatHeroesAndCompanions(out string message)
        {
            ModLogger.Log("[TownComprehensiveServices] ClinicService.TreatHeroesAndCompanions");
            message = "";

            List<Hero> injured = GetInjuredHeroes();
            if (injured.Count == 0)
            {
                message = "主角与同伴都没有受伤。";
                return false;
            }

            int totalFee = 0;
            int healed = 0;
            bool insufficient = false;
            for (int i = 0; i < injured.Count; i++)
            {
                Hero hero = injured[i];
                int missing = hero.MaxHitPoints - hero.HitPoints;
                int fee = CalcHeroFee(missing);
                if (Hero.MainHero != null && Hero.MainHero.Gold < fee)
                {
                    insufficient = true;
                    continue;
                }
                if (HealHero(hero, ref totalFee, ref healed)) { continue; }
            }

            if (healed == 0)
            {
                message = insufficient ? "金币不足，无法完成治疗。" : "没有可治疗的对象。";
                return false;
            }

            message = "已治愈 " + healed + " 名英雄，花费 " + totalFee + " 第纳尔。";
            if (insufficient) { message += "（部分对象因金币不足未治疗）"; }
            return true;
        }

        public bool TreatEveryone(out string message)
        {
            ModLogger.Log("[TownComprehensiveServices] ClinicService.TreatEveryone");
            message = "";

            int totalFee = 0;
            int healedHeroes = 0;
            int feeForHeroes = 0;

            List<Hero> injured = GetInjuredHeroes();
            for (int i = 0; i < injured.Count; i++)
            {
                Hero hero = injured[i];
                int missing = hero.MaxHitPoints - hero.HitPoints;
                int fee = CalcHeroFee(missing);
                if (Hero.MainHero != null && Hero.MainHero.Gold < fee) { continue; }
                if (HealHero(hero, ref feeForHeroes, ref healedHeroes)) { continue; }
            }
            totalFee += feeForHeroes;

            int woundedBefore = GetWoundedCount();
            bool troopsHealed = HealAllTroops(ref totalFee);

            if (healedHeroes == 0 && !troopsHealed)
            {
                message = "没有可治疗的对象，或金币不足。";
                return false;
            }

            message = "已治愈 " + healedHeroes + " 名英雄";
            if (troopsHealed) { message += " 与 " + woundedBefore + " 名伤兵"; }
            message += "，共花费 " + totalFee + " 第纳尔。";
            return true;
        }

        public void RegisterMenu(CampaignGameStarter starter)
        {
            ModLogger.Log("[TownComprehensiveServices] ClinicService.RegisterMenu");

            starter.AddGameMenu(MenuId,
                "战地诊所\n" +
                "主角缺失生命：{" + MissingVariable + "}\n" +
                "受伤同伴：{" + CompanionVariable + "} 人\n" +
                "队伍伤兵：{" + WoundedVariable + "} 人\n" +
                "治疗英雄费用：{" + HeroesFeeVariable + "} 第纳尔\n" +
                "治愈伤兵费用：{" + TroopsFeeVariable + "} 第纳尔\n" +
                "（英雄费用按缺失生命合计；伤兵费用按人数合计。费用 = 数量 × 每点收费 × 医术折扣，治疗瞬间完成）",
                args =>
                {
                    List<Hero> injured = GetInjuredHeroes();
                    int selfMissing = Hero.MainHero == null ? 0
                        : Math.Max(0, Hero.MainHero.MaxHitPoints - Hero.MainHero.HitPoints);
                    int companions = Math.Max(0, injured.Count - (selfMissing > 0 ? 1 : 0));
                    int wounded = GetWoundedCount();

                    int heroesFee = 0;
                    for (int i = 0; i < injured.Count; i++)
                    {
                        heroesFee += CalcHeroFee(injured[i].MaxHitPoints - injured[i].HitPoints);
                    }

                    MBTextManager.SetTextVariable(MissingVariable, selfMissing.ToString(), false);
                    MBTextManager.SetTextVariable(CompanionVariable, companions.ToString(), false);
                    MBTextManager.SetTextVariable(WoundedVariable, wounded.ToString(), false);
                    MBTextManager.SetTextVariable(HeroesFeeVariable, heroesFee.ToString(), false);
                    TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                    MBTextManager.SetTextVariable(TroopsFeeVariable,
                        s != null && s.ClinicTreatTroops ? CalcTroopsFee(wounded).ToString() : "未开启", false);
                });

            starter.AddGameMenuOption(MenuId, "clinic_treat_heroes", "治疗主角和同伴",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                    args.IsEnabled = GetInjuredHeroes().Count > 0;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("主角与同伴都没有受伤。", null); }
                    return true;
                },
                args =>
                {
                    string message;
                    TreatHeroesAndCompanions(out message);
                    if (!string.IsNullOrEmpty(message))
                    {
                        InformationManager.DisplayMessage(new InformationMessage(message));
                    }
                });

            starter.AddGameMenuOption(MenuId, "clinic_treat_everyone", "治疗队伍中的全体人员",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                    args.IsEnabled = GetInjuredHeroes().Count > 0 || GetWoundedCount() > 0;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("队伍中没有需要治疗的人员。", null); }
                    return true;
                },
                args =>
                {
                    string message;
                    TreatEveryone(out message);
                    if (!string.IsNullOrEmpty(message))
                    {
                        InformationManager.DisplayMessage(new InformationMessage(message));
                    }
                });

            starter.AddGameMenuOption(MenuId, "clinic_back", "返回商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => GameMenu.SwitchToMenu(CommercialStreetMenus.MainMenuId));

            starter.AddGameMenuOption(MenuId, "clinic_leave", "离开",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                    return true;
                },
                args => CommercialStreetMenus.ReturnToOrigin());
        }
    }
}
