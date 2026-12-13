using System;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.ObjectSystem;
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
    /// 城镇粮仓：把玩家背包中的谷物按当前城镇粮价计价。
    /// - 售卖：获得金币 = 粮价 × 数量 × 售卖倍率；
    /// - 捐赠：获得声望 = 粮价 × 数量 × 捐赠倍率，调用 Clan.AddRenown。
    /// 两种方式都把谷物转入该城镇的 Settlement.Stash，影响当地供需。
    /// 不做粮仓容量上限，也不额外改动原版食物消耗逻辑。
    /// </summary>
    public class GranaryService : IGranaryService
    {
        // 原版谷物的 StringId；骑砍2 v1.5.7（及 v1.2.x / v1.3.x）均为 "grain"。
        private const string GrainItemId = "grain";

        private const string StockVariable = "YTMOD_GRANARY_STOCK";
        private const string SellPriceVariable = "YTMOD_GRANARY_SELL_PRICE";
        private const string RenownVariable = "YTMOD_GRANARY_RENOWN_RATE";

        public string Id { get { return "granary"; } }
        public string DisplayName { get { return "城镇粮仓"; } }
        public string MenuId { get { return "town_commercial_granary"; } }

        public bool IsAvailable(Town town)
        {
            // 粮仓计价依赖当前城镇粮价，谷物要写入该城镇的 Stash，必须在城镇中使用。
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return town != null && s != null && s.EnableGranary;
        }

        private static ItemObject GetGrainItem()
        {
            return MBObjectManager.Instance.GetObject<ItemObject>(GrainItemId);
        }

        public int GetStoredGrain(Town town)
        {
            // Town 本身没有 Stash，仓库在 Settlement.Stash 上。
            if (town == null || town.Settlement == null || town.Settlement.Stash == null) { return 0; }

            ItemObject grain = GetGrainItem();
            return grain == null ? 0 : town.Settlement.Stash.GetItemNumber(grain);
        }

        // 玩家随身物品在队伍的 ItemRoster 中。
        private int GetPlayerGrain(Hero hero)
        {
            if (hero == null || hero.PartyBelongedTo == null || hero.PartyBelongedTo.Party == null) { return 0; }

            ItemObject grain = GetGrainItem();
            ItemRoster roster = hero.PartyBelongedTo.Party.ItemRoster;
            return grain == null || roster == null ? 0 : roster.GetItemNumber(grain);
        }

        // 原版粮价（玩家作为卖方），已内置供需与交易技能修正。
        private static int GetBasePrice(Town town)
        {
            ItemObject grain = GetGrainItem();
            if (town == null || grain == null) { return 0; }
            // 兼容说明：若个别版本该重载变化，可改用
            // town.MarketData.GetPrice(grain, MobileParty.MainParty, true, town.Settlement.Party)。
            return town.GetItemPrice(grain, MobileParty.MainParty, true);
        }

        public bool SellGrainToGranary(Hero hero, Town town, int amount)
        {
            ModLogger.Log("[TownComprehensiveServices] GranaryService.SellGrainToGranary amount=" + amount);

            if (hero == null || town == null || amount <= 0) { return false; }

            ItemObject grain = GetGrainItem();
            ItemRoster playerRoster = hero.PartyBelongedTo == null ? null : hero.PartyBelongedTo.Party.ItemRoster;
            ItemRoster townStash = town.Settlement == null ? null : town.Settlement.Stash;
            if (grain == null || playerRoster == null || townStash == null) { return false; }
            if (playerRoster.GetItemNumber(grain) < amount) { return false; }

            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            int basePrice = GetBasePrice(town);
            int total = (int)Math.Round(basePrice * amount * (s == null ? 1f : s.GranarySellMultiplier));
            if (total <= 0) { total = 1; }

            playerRoster.AddToCounts(grain, -amount);
            hero.Gold += total;
            townStash.AddToCounts(grain, amount);

            ModLogger.Log("[TownComprehensiveServices] 售粮完成：town=" + town.StringId + " amount=" + amount + " total=" + total);
            InformationManager.DisplayMessage(
                new InformationMessage("向粮仓出售 " + amount + " 单位谷物，获得 " + total + " 第纳尔。"));
            return true;
        }

        // 捐赠：按同样的粮价折算声望，不给金币。
        public bool DonateGrainToGranary(Hero hero, Town town, int amount)
        {
            ModLogger.Log("[TownComprehensiveServices] GranaryService.DonateGrainToGranary amount=" + amount);

            if (hero == null || town == null || amount <= 0) { return false; }
            if (Clan.PlayerClan == null) { return false; }

            ItemObject grain = GetGrainItem();
            ItemRoster playerRoster = hero.PartyBelongedTo == null ? null : hero.PartyBelongedTo.Party.ItemRoster;
            ItemRoster townStash = town.Settlement == null ? null : town.Settlement.Stash;
            if (grain == null || playerRoster == null || townStash == null) { return false; }
            if (playerRoster.GetItemNumber(grain) < amount) { return false; }

            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            int basePrice = GetBasePrice(town);
            float renown = (float)Math.Round(
                basePrice * amount * (s == null ? 0.1f : s.GranaryDonateRenownMultiplier), 2);
            if (renown <= 0f) { renown = 0.1f; }

            playerRoster.AddToCounts(grain, -amount);
            townStash.AddToCounts(grain, amount);
            // AddRenown(float, bool shouldNotify = true)：官方公开接口，1.5.7 可用。
            Clan.PlayerClan.AddRenown(renown, true);

            ModLogger.Log("[TownComprehensiveServices] 捐粮完成：town=" + town.StringId + " amount=" + amount + " renown=" + renown);
            InformationManager.DisplayMessage(
                new InformationMessage("向粮仓捐赠 " + amount + " 单位谷物，家族声望 +" + renown.ToString("0.00") + "。"));
            return true;
        }

        public void RegisterMenu(CampaignGameStarter starter)
        {
            ModLogger.Log("[TownComprehensiveServices] GranaryService.RegisterMenu");

            starter.AddGameMenu(
                MenuId,
                "城镇粮仓\n粮仓现有谷物：{" + StockVariable + "}\n" +
                "售卖单价：{" + SellPriceVariable + "} 第纳尔/单位\n" +
                "捐赠声望：约 {" + RenownVariable + "} /单位\n" +
                "（单价按当前城镇粮价计算，倍率可在 MCM 调整）",
                args =>
                {
                    Town town = CommercialStreetMenus.GetCurrentTown();
                    TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                    int basePrice = GetBasePrice(town);
                    int sellPrice = (int)Math.Round(basePrice * (s == null ? 1f : s.GranarySellMultiplier));
                    float renownPerUnit = (float)Math.Round(
                        basePrice * (s == null ? 0.1f : s.GranaryDonateRenownMultiplier), 2);

                    MBTextManager.SetTextVariable(StockVariable, GetStoredGrain(town).ToString(), false);
                    MBTextManager.SetTextVariable(SellPriceVariable, sellPrice.ToString(), false);
                    MBTextManager.SetTextVariable(RenownVariable, renownPerUnit.ToString("0.00"), false);
                });

            AddGrainOption(starter, "granary_sell_1", "售卖 1 单位谷物", 1, true);
            AddGrainOption(starter, "granary_sell_10", "售卖 10 单位谷物", 10, true);
            AddGrainOption(starter, "granary_sell_all", "售卖全部谷物", -1, true);
            AddGrainOption(starter, "granary_donate_1", "捐赠 1 单位谷物", 1, false);
            AddGrainOption(starter, "granary_donate_10", "捐赠 10 单位谷物", 10, false);
            AddGrainOption(starter, "granary_donate_all", "捐赠全部谷物", -1, false);

            starter.AddGameMenuOption(MenuId, "granary_back", "返回商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => GameMenu.SwitchToMenu(CommercialStreetMenus.MainMenuId));

            starter.AddGameMenuOption(MenuId, "granary_leave", "离开",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                    return true;
                },
                args => CommercialStreetMenus.ReturnToOrigin());
        }

        // amount 为 -1 时表示背包中的全部谷物。
        private void AddGrainOption(CampaignGameStarter starter, string optionId, string text, int amount, bool isSale)
        {
            starter.AddGameMenuOption(MenuId, optionId, text,
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    int owned = GetPlayerGrain(Hero.MainHero);
                    int actual = amount < 0 ? owned : amount;
                    args.IsEnabled = owned > 0 && owned >= actual;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("背包中的谷物不足。", null); }
                    return true;
                },
                args =>
                {
                    Town town = CommercialStreetMenus.GetCurrentTown();
                    int owned = GetPlayerGrain(Hero.MainHero);
                    int actual = amount < 0 ? owned : amount;
                    bool ok = isSale
                        ? SellGrainToGranary(Hero.MainHero, town, actual)
                        : DonateGrainToGranary(Hero.MainHero, town, actual);
                    if (!ok)
                    {
                        InformationManager.DisplayMessage(new InformationMessage("操作失败，请检查背包谷物或所在城镇。"));
                    }
                });
        }
    }
}
