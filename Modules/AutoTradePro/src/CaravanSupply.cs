using System.Collections.Generic;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace AutoTrader
{
    /// <summary>
    /// 补充优化：给玩家自己的商队补食物。
    /// 走后台 InventoryLogic（玩家付钱、货进商队背包、城镇收钱），完成后立即 DoneLogic 结算；
    /// 不直接改 ItemRoster —— 保持与项目「绝不伪造 roster」的结论一致。
    /// 只处理 Clan.PlayerClan 旗下的商队，不碰盟友/AI 商队。
    /// 由 TradeBehavior 在无交易界面的安全时机单独调用，避免与玩家交易界面双重结算。
    /// </summary>
    public static class CaravanSupply
    {
        // 全游戏物品表只遍历一次：GetObjectTypeList<ItemObject>() 有数千项，
        // 每进一次城镇、每支商队都扫一遍太浪费。
        private static List<ItemObject> _foodItems;

        private static List<ItemObject> GetFoodItems()
        {
            if (_foodItems != null) { return _foodItems; }
            _foodItems = new List<ItemObject>();
            if (MBObjectManager.Instance == null) { return _foodItems; }
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (item != null && item.IsFood) { _foodItems.Add(item); }
            }
            return _foodItems;
        }

        /// <summary>为当前城镇里玩家自己的商队补食物。返回补给的商队数量。</summary>
        public static int SupplyOwnCaravansAtCurrentSettlement()
        {
            if (!AutoTradeSettings.SafeInstance.SupplyOwnCaravans)
                return 0;

            Settlement settlement = Settlement.CurrentSettlement;
            if (settlement == null || !settlement.IsTown)
                return 0;

            Clan playerClan = Clan.PlayerClan;
            if (playerClan == null)
                return 0;

            List<MobileParty> ownCaravans = new List<MobileParty>();
            foreach (MobileParty party in MobileParty.All)
            {
                if (party == null || !party.IsCaravan || party.Party == null || party.Party.Owner == null)
                    continue;
                if (party.Party.Owner.Clan != playerClan)
                    continue;
                // 只补给正停在当前城镇的商队，避免远距离操作
                if (party.CurrentSettlement != settlement)
                    continue;
                ownCaravans.Add(party);
            }

            int supplied = 0;
            int totalCost = 0;
            int budget = Hero.MainHero == null ? 0 : Hero.MainHero.Gold;
            foreach (MobileParty caravan in ownCaravans)
            {
                int cost;
                if (SupplyOneCaravan(settlement.Town, caravan, ref budget, out cost))
                {
                    supplied++;
                    totalCost += cost;
                }
            }
            if (supplied > 0)
                AutoTraderHelpers.PrintMessage("[自动交易] 商队补给：已给 " + supplied + " 支自己的商队补充食物，共花费 " + totalCost + " 第纳尔。");
            return supplied;
        }

        private static bool SupplyOneCaravan(Town town, MobileParty caravan, ref int budget, out int totalCost)
        {
            totalCost = 0;
            try
            {
                ItemRoster caravanRoster = caravan.Party.ItemRoster;
                var logic = new InventoryLogic(town.Owner);
                // 玩家侧 roster = 商队背包；角色用玩家本人（玩家付钱、用玩家交易技能）
                logic.Initialize(
                    Settlement.CurrentSettlement.ItemRoster,
                    caravanRoster,
                    PartyBase.MainParty.MemberRoster,
                    true, true,
                    CharacterObject.PlayerCharacter,
                    InventoryScreenHelper.InventoryCategoryType.None,
                    town.MarketData, false,
                    InventoryScreenHelper.InventoryMode.Trade,
                    null, null, null);
                // listener 代表对方（城镇）的金币；玩家金币由 InventoryLogic 内部处理
                logic.SetInventoryListener(new AutoTraderLogicConnector.TownInventoryListener(town));
                logic.TotalAmountChange = _ => { };

                int keptFood = AutoTradeSettings.SafeInstance.KeepConsumablesMinValue;
                int bought = 0;
                // 预算在所有商队之间累计扣减，避免前几支花光金币后后续 DoneLogic 整单失败。
                foreach (ItemObject item in GetFoodItems())
                {
                    int own = caravanRoster.GetItemNumber(item);
                    int need = keptFood - own;
                    if (need <= 0)
                        continue;
                    int stock = Settlement.CurrentSettlement.ItemRoster.GetItemNumber(item);
                    if (stock <= 0)
                        continue;

                    int qty = System.Math.Min(need, stock);
                    while (qty > 0)
                    {
                        var element = new ItemRosterElement(item, qty);
                        int price = logic.GetCostOfItemRosterElement(element, InventoryLogic.InventorySide.OtherInventory);
                        if (price <= budget)
                        {
                            TransferCommand cmd = TransferCommand.Transfer(qty,
                                InventoryLogic.InventorySide.OtherInventory,
                                InventoryLogic.InventorySide.PlayerInventory,
                                element, EquipmentIndex.None, EquipmentIndex.None, CharacterObject.PlayerCharacter);
                            logic.AddTransferCommand(cmd);
                            budget -= price;
                            bought += qty;
                            break;
                        }
                        qty--;
                    }
                }

                if (bought == 0)
                    return false;

                // TotalAmount 为玩家侧的净额（买货通常为负），取绝对值作为花费
                totalCost = System.Math.Abs(logic.TotalAmount);
                bool committed = logic.DoneLogic();
                if (!committed)
                {
                    logic.Reset(true);
                    totalCost = 0;
                    return false;
                }
                AutoTraderHelpers.PrintDebugMessage("商队 " + caravan.Name + " 补给 " + bought + " 件食物，花费 " + totalCost + "。");
                return true;
            }
            catch (System.Exception e)
            {
                AutoTraderHelpers.PrintException("CaravanSupply.SupplyOneCaravan", e);
                AutoTraderHelpers.PrintMessage("商队补给异常（" + caravan.Name + "）：" + e.Message);
                return false;
            }
        }
    }
}
