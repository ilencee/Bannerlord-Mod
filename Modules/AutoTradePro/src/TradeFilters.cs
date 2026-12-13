using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;

namespace AutoTrader
{
    /// <summary>
    /// 补充优化：交易对象过滤（敌对城镇 / 关系）与工坊原料识别。
    /// 使用本机 1.5.7 反射确认的 API，全部为只读查询，不修改游戏状态。
    /// </summary>
    public static class TradeFilters
    {
        // 工坊原料查询在买货循环里高频调用，按城镇缓存避免每次遍历所有工坊
        private static Town _cachedWorkshopTown;
        private static HashSet<ItemCategory> _cachedWorkshopInputs;

        /// <summary>工坊买卖/更换生产后缓存会过期，进入城镇或开始交易时调用。</summary>
        public static void InvalidateCache()
        {
            _cachedWorkshopTown = null;
            _cachedWorkshopInputs = null;
        }

        /// <summary>该城镇是否允许作为交易对象与价格样本。</summary>
        public static bool IsTownAllowed(Town town)
        {
            if (town == null || town.Settlement == null)
                return false;

            IFaction townFaction = town.Settlement.OwnerClan != null
                ? town.Settlement.OwnerClan.MapFaction
                : town.Settlement.MapFaction;
            IFaction playerFaction = Hero.MainHero != null ? Hero.MainHero.MapFaction : null;

            // 敌对城镇过滤
            if (AutoTradeSettings.SafeInstance.AvoidEnemyTowns && townFaction != null && playerFaction != null)
            {
                if (townFaction.IsAtWarWith(playerFaction))
                    return false;
            }

            // 关系过滤：用城镇所属 clan 与玩家 clan 的关系
            if (AutoTradeSettings.SafeInstance.FilterByRelation)
            {
                Clan townClan = town.Settlement.OwnerClan;
                Clan playerClan = Clan.PlayerClan;
                if (townClan != null && playerClan != null)
                {
                    int relation = townClan.GetRelationWithClan(playerClan);
                    if (relation < AutoTradeSettings.SafeInstance.MinRelationValue)
                        return false;
                }
            }

            return true;
        }

        /// <summary>收集该城镇所有工坊需要的原料类别（ItemCategory 去重）。
        /// 注意 1.5.7 的 Production.Inputs 元素是 (ItemCategory, int) 元组，不是 ItemObject。</summary>
        public static HashSet<ItemCategory> GetWorkshopInputCategories(Town town)
        {
            var result = new HashSet<ItemCategory>();
            if (town == null || town.Workshops == null)
                return result;

            foreach (Workshop shop in town.Workshops)
            {
                if (shop == null || shop.WorkshopType == null || shop.WorkshopType.Productions == null)
                    continue;
                foreach (var production in shop.WorkshopType.Productions)
                {
                    foreach (var input in production.Inputs)
                    {
                        result.Add(input.Item1);
                    }
                }
            }
            return result;
        }

        /// <summary>当前城镇是否应该把某物品当成工坊原料必买。</summary>
        public static bool IsWorkshopInput(ItemObject item)
        {
            if (!AutoTradeSettings.SafeInstance.BuyWorkshopInputs || item == null)
                return false;
            Settlement settlement = Settlement.CurrentSettlement;
            if (settlement == null || !settlement.IsTown)
                return false;
            Town town = settlement.Town;
            if (_cachedWorkshopTown != town || _cachedWorkshopInputs == null)
            {
                _cachedWorkshopTown = town;
                _cachedWorkshopInputs = GetWorkshopInputCategories(town);
            }
            return item.IsTradeGood && _cachedWorkshopInputs.Contains(item.ItemCategory);
        }
    }
}
