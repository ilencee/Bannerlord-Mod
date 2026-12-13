using YourMod.Core;
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Core;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using YourMod.Services;
using YourMod.Settings;
using YourMod.UI;

namespace YourMod.Patches
{
    /// <summary>
    /// 通用交易增强（售卖倍率 / 捐赠）结算补丁 —— v0.4.3。
    ///
    /// ===== 为什么账要在 DoneLogic 里算 =====
    /// 原版点击卖出只做 AddTransferCommand（把物品放进待交易队列），钱在 InventoryLogic.DoneLogic() 才结算；
    /// 而"全部卖出 / 拖拽 / 交易详情批量成交"根本不经过 SPInventoryVM.SellItem。
    /// 所以任何"按点击记账"的写法都会漏路径、漏数量（GetItemTotalPrice 在 1.5.7 只返回单价）。
    ///
    /// 唯一可靠的账本是 InventoryLogic.GetSoldItems()：它返回原版在成交瞬间逐件记下的
    /// (物品, 价格之和)，与 TotalAmount 同源，含数量、含交易技能折扣。
    ///
    /// ===== 捐赠为什么要改 TransactionDebt =====
    /// 旧做法是"原版先给钱，我们再扣回来"。数字虽然能对上，但两个副作用很糟：
    ///   1) 原版会先弹一条「+365 金币」的提示（DefaultNotificationsCampaignBehavior
    ///      .OnHeroOrPartyTradedGold 只在金额 != 0 时弹），玩家看着像白拿了钱；
    ///   2) 商人的钱先被扣、我们再补回去，中途状态不干净。
    /// 现在改成：DoneLogic Prefix 里把卖出的那部分从 TransactionDebt 里抵消掉。
    /// 于是原版算出来的 TotalAmount 只含"买入"，根本不会给卖出付钱 → 不弹金币提示，
    /// 商人金库也不动，Postfix 只管发回报。
    ///
    /// ===== 售卖 =====
    /// 原版照常按原价结算，Postfix 按品类倍率补发差额（倍率 = 1.0 时不做事）。
    /// </summary>
    [HarmonyPatch(typeof(InventoryLogic), "DoneLogic")]
    public static class TradeDonePatch
    {
        // TransactionDebt 是 public 属性 + private setter，只能反射写。
        private static readonly MethodInfo DebtSetter =
            typeof(InventoryLogic).GetProperty("TransactionDebt",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetSetMethod(true);

        // SPInventoryVM 里的 InventoryLogic 字段（用于从 UI 侧读取本次卖出/捐赠价值）
        private static readonly FieldInfo LogicField =
            typeof(SPInventoryVM).GetField("_inventoryLogic",
                BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>
        /// 读当前交易里"待卖出/待捐赠"的物品价值合计。
        /// 用于交易界面实时预览（与结算时用的是同一个账本 GetSoldItems）。
        /// </summary>
        internal static int GetSoldTotal(SPInventoryVM vm)
        {
            try
            {
                if (vm == null || LogicField == null) { return 0; }
                InventoryLogic logic = LogicField.GetValue(vm) as InventoryLogic;
                if (logic == null) { return 0; }
                List<(ItemRosterElement, int)> sold = logic.GetSoldItems();
                if (sold == null) { return 0; }
                int total = 0;
                for (int i = 0; i < sold.Count; i++)
                {
                    int price = sold[i].Item2;
                    if (price > 0) { total += price; }
                }
                return total;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static int _goldBefore;
        private static int _soldTotal;
        private static int _debtOffset;      // 已从 TransactionDebt 里抵消掉的金额（0 = 没改）
        private static bool _donating;
        private static bool _captured;

        static void Prefix(InventoryLogic __instance)
        {
            _captured = false;
            _goldBefore = 0;
            _soldTotal = 0;
            _debtOffset = 0;
            _donating = false;

            try
            {
                TownServicesSettings s = TownServicesSettings.Instance;
                if (s == null)
                {
                    ModLogger.Verbose("[交易] Prefix 跳过：TownServicesSettings.Instance 为空（MCM 未就绪）");
                    return;
                }
                if (!s.EnableGranary)
                {
                    ModLogger.Verbose("[交易] Prefix 跳过：MCM「启用交易增强」关闭");
                    return;
                }
                if (__instance == null)
                {
                    ModLogger.Verbose("[交易] Prefix 跳过：InventoryLogic 为空");
                    return;
                }
                if (!__instance.IsTrading)
                {
                    ModLogger.Verbose("[交易] Prefix 跳过：IsTrading=false（仓库/战利品/整理界面不算交易）");
                    return;
                }
                Hero main = Hero.MainHero;
                if (main == null)
                {
                    ModLogger.Verbose("[交易] Prefix 跳过：MainHero 为空");
                    return;
                }

                _goldBefore = main.Gold;
                _captured = true;

                // 卖出总额（原版成交时逐件记账之和，含数量）
                List<(ItemRosterElement, int)> sold = __instance.GetSoldItems();
                if (sold != null)
                {
                    for (int i = 0; i < sold.Count; i++)
                    {
                        int price = sold[i].Item2;
                        if (price > 0) { _soldTotal += price; }
                    }
                }

                bool donateMode = TradeEnhanceState.CurrentMode == 1;
                if (donateMode && !s.EnableDonation)
                {
                    ModLogger.Warn("[交易] 选了捐赠模式但 MCM「启用捐赠体系」关闭，本次按售卖结算");
                }
                _donating = donateMode && s.EnableDonation && _soldTotal > 0;

                if (_donating)
                {
                    if (DebtSetter == null)
                    {
                        ModLogger.Warn("[交易] 拿不到 TransactionDebt setter，捐赠将退回「先给钱再扣回」的兜底方式");
                    }
                    else
                    {
                        // 卖出让 TransactionDebt 变成负数；把卖出额加回去 = 原版不认这笔卖出
                        int before = __instance.TransactionDebt;
                        DebtSetter.Invoke(__instance, new object[] { before + _soldTotal });
                        _debtOffset = _soldTotal;
                        ModLogger.Log("[交易] 捐赠预结算：TransactionDebt " + before + " -> " + (before + _soldTotal)
                            + "（抵消卖出 " + _soldTotal + "，原版不再为这批物品付钱）");
                    }
                }

                ModLogger.Verbose("[交易] Prefix 成交前金币=" + _goldBefore
                    + " 模式=" + (donateMode ? "捐赠" : "售卖")
                    + " 卖出合计=" + _soldTotal
                    + " 定居点=" + NameOf(__instance.CurrentSettlementComponent)
                    + " 商队=" + NameOf(__instance.CurrentMobileParty));
            }
            catch (Exception e)
            {
                _captured = false;
                ModLogger.Error("[交易] DoneLogic Prefix 异常（已跳过）", e);
            }
        }

        static void Postfix(InventoryLogic __instance, bool __result)
        {
            if (!_captured) { return; }
            _captured = false;

            try
            {
                // 结算没成功（物品预览中 / 钱不够 / 被原版拦下）→ 把抵消掉的账单退回去，其他一律不动
                if (!__result)
                {
                    if (_debtOffset != 0) { RevertDebt(__instance); }
                    ModLogger.Log("[交易] DoneLogic 返回 false（预览中或钱不够），已撤销预结算，不做任何回报。金币="
                        + (Hero.MainHero == null ? -1 : Hero.MainHero.Gold));
                    return;
                }
                if (__instance == null || !__instance.IsTrading)
                {
                    if (_debtOffset != 0) { RevertDebt(__instance); }
                    return;
                }

                TownServicesSettings s = TownServicesSettings.Instance;
                if (s == null || !s.EnableGranary)
                {
                    if (_debtOffset != 0) { RevertDebt(__instance); }
                    return;
                }
                Hero main = Hero.MainHero;
                if (main == null)
                {
                    if (_debtOffset != 0) { RevertDebt(__instance); }
                    return;
                }

                List<(ItemRosterElement, int)> sold = __instance.GetSoldItems();
                if (sold == null || sold.Count == 0)
                {
                    if (_debtOffset != 0) { RevertDebt(__instance); }
                    ModLogger.Verbose("[交易] 本次没有卖出物品，跳过结算。金币 " + _goldBefore + " -> " + main.Gold);
                    return;
                }

                // ---- 捐赠 ----
                if (_donating)
                {
                    // 逐件明细
                    for (int i = 0; i < sold.Count; i++)
                    {
                        ItemObject io = sold[i].Item1.EquipmentElement.Item;
                        ModLogger.Verbose("[交易]   捐赠明细 #" + i + " 物品=" + (io == null ? "(null)" : io.Name.ToString())
                            + " 数量=" + sold[i].Item1.Amount + " 成交价合计=" + sold[i].Item2);
                    }

                    ModLogger.Log("[交易] 捐赠结算：物品价值=" + _soldTotal
                        + " 金币 " + _goldBefore + " -> " + main.Gold
                        + "（原版未支付，无需扣回）");

                    if (_debtOffset > 0) { GrantDonationRewards(__instance, s, main, _soldTotal); }
                    else { FallbackDeductAndReward(__instance, s, main); }   // 反射拿不到 setter 时的兜底
                    return;
                }

                // ---- 售卖倍率 ----
                int soldTotal = 0;
                double bonusAcc = 0.0;
                for (int i = 0; i < sold.Count; i++)
                {
                    ItemRosterElement element = sold[i].Item1;
                    int priceSum = sold[i].Item2;
                    if (priceSum <= 0) { continue; }
                    soldTotal += priceSum;

                    ItemObject itemObj = element.EquipmentElement.Item;
                    float mult = itemObj == null ? 1f : GetSellMultiplier(itemObj, s);
                    ModLogger.Verbose("[交易]   成交明细 #" + i
                        + " 物品=" + (itemObj == null ? "(null)" : itemObj.Name.ToString())
                        + " 数量=" + element.Amount
                        + " 成交价合计=" + priceSum
                        + " 品类倍率=" + mult.ToString("0.00"));

                    // v0.7.1：双向结算。原来只处理 mult>1，导致 0.1~1.0 整段设置无效。
                    if (mult != 1f) { bonusAcc += priceSum * (mult - 1f); }
                }

                if (soldTotal <= 0) { return; }

                ModLogger.Log("[交易] 结算：模式=售卖 卖出价值=" + soldTotal
                    + " 件数=" + sold.Count + " 金币 " + _goldBefore + " -> " + main.Gold);

                // 远离 0 取整：正数保持原来的 Floor，负数用 Ceiling 避免多扣。
                int bonus = (int)(bonusAcc >= 0 ? Math.Floor(bonusAcc) : Math.Ceiling(bonusAcc));
                if (bonus != 0)
                {
                    int applied = bonus;
                    if (applied < 0 && main.Gold < -applied) { applied = -main.Gold; }
                    string clampNote = applied == bonus ? "" : "（应扣 " + (-bonus) + "，金币不足，实际扣 " + (-applied) + "）";

                    if (applied > 0)
                    {
                        main.Gold += applied;
                        ModLogger.Log("[交易] 售卖倍率结算：卖出 " + soldTotal + "，额外补发 " + applied + " 第纳尔" + clampNote);
                        InformationManager.DisplayMessage(new InformationMessage(
                            "交易倍率：额外获得 " + applied + " 第纳尔。"));
                    }
                    else if (applied < 0)
                    {
                        main.Gold += applied;
                        ModLogger.Log("[交易] 售卖倍率结算：卖出 " + soldTotal + "，额外扣除 " + (-applied) + " 第纳尔" + clampNote);
                        InformationManager.DisplayMessage(new InformationMessage(
                            "交易倍率：扣除 " + (-applied) + " 第纳尔。"));
                    }
                    else
                    {
                        ModLogger.Log("[交易] 售卖倍率结算：应扣 " + (-bonus) + " 第纳尔，但金币为 0，本次不扣");
                    }
                }
                else
                {
                    ModLogger.Verbose("[交易] 售卖倍率未触发：所有品类倍率 = 1.0"
                        + "（武器=" + s.SellMultWeapon + " 甲=" + s.SellMultArmors
                        + " 盾=" + s.SellMultShield + " 马=" + s.SellMultHorse
                        + " 货物=" + s.SellMultGoods + "）");
                }
            }
            catch (Exception e)
            {
                if (_debtOffset != 0) { RevertDebt(__instance); }
                ModLogger.Error("[交易] DoneLogic 结算补丁异常", e);
            }
        }

        /// <summary>把 Prefix 里抵消掉的账单加回去（结算失败 / 异常时恢复原状）。</summary>
        private static void RevertDebt(InventoryLogic logic)
        {
            try
            {
                if (logic == null || DebtSetter == null || _debtOffset == 0) { return; }
                int before = logic.TransactionDebt;
                DebtSetter.Invoke(logic, new object[] { before - _debtOffset });
                ModLogger.Log("[交易] 已撤销预结算：TransactionDebt " + before + " -> " + (before - _debtOffset));
            }
            catch (Exception e)
            {
                ModLogger.Error("[交易] 撤销预结算失败（账单可能残留）", e);
            }
            finally
            {
                _debtOffset = 0;
            }
        }

        /// <summary>捐赠：发四项回报（钱已经被原版 "不支付" 掉了，这里不碰金币）。</summary>
        private static void GrantDonationRewards(InventoryLogic logic, TownServicesSettings s, Hero main, int value)
        {
            Settlement settlement = logic.CurrentSettlementComponent != null
                ? logic.CurrentSettlementComponent.Settlement
                : Settlement.CurrentSettlement;

            if (settlement == null)
            {
                ModLogger.Warn("[交易] 捐赠：非定居点交易（商队），无法发放城镇回报。物品价值 " + value);
                InformationManager.DisplayMessage(new InformationMessage(
                    "物品已捐赠，但在商队交易中无法发放城镇回报。"));
                return;
            }

            DonationService.Preset preset = DonationService.PresetFromType(s.TradeDonationRewardType);
            int effectiveValue = (int)Math.Floor(value * Math.Max(0f, s.TradeDonationRewardCount));

            DonationService donation = new DonationService();
            donation.GrantRewards(settlement, effectiveValue, preset, "交易捐赠 价值" + value);

            ModLogger.Log("[交易] 捐赠完成：回报 " + preset + " 有效价值 " + effectiveValue
                + "，定居点=" + settlement.Name.ToString() + "，金币=" + main.Gold);
            InformationManager.DisplayMessage(new InformationMessage(
                "物品已捐赠，回报类型：" + PresetName(preset)));
        }

        /// <summary>
        /// 兜底路径：万一拿不到 TransactionDebt setter（游戏大版本改名），
        /// 退回"原版给了钱再扣回"的做法，至少数字不出错。
        /// </summary>
        private static void FallbackDeductAndReward(InventoryLogic logic, TownServicesSettings s, Hero main)
        {
            int received = main.Gold - _goldBefore;
            int deduct = _soldTotal;
            if (received >= 0 && received < deduct) { deduct = received; }
            if (received < 0) { deduct = 0; }

            ModLogger.Warn("[交易] 走兜底扣回路径：卖出 " + _soldTotal + " 实际到账 " + received + " 扣回 " + deduct);
            if (deduct > 0) { main.Gold -= deduct; }
            RestoreTraderGold(logic, deduct);
            GrantDonationRewards(logic, s, main, _soldTotal);
        }

        /// <summary>兜底路径专用：把扣回的钱补回交易对手，保持金库中性。</summary>
        private static void RestoreTraderGold(InventoryLogic logic, int amount)
        {
            if (amount <= 0) { return; }
            try
            {
                SettlementComponent sc = logic.CurrentSettlementComponent;
                if (sc != null) { sc.ChangeGold(amount); return; }
                MobileParty party = logic.CurrentMobileParty;
                if (party != null) { party.PartyTradeGold += amount; }
            }
            catch (Exception e)
            {
                ModLogger.Warn("[交易] 补回商人金币失败（" + amount + "）", e);
            }
        }

        private static string NameOf(SettlementComponent sc)
        {
            try { return sc == null ? "-" : sc.Settlement.Name.ToString(); } catch (Exception) { return "-"; }
        }

        private static string NameOf(MobileParty party)
        {
            try { return party == null ? "-" : party.Name.ToString(); } catch (Exception) { return "-"; }
        }

        /// <summary>按物品类型取售卖倍率。</summary>
        internal static float GetSellMultiplier(ItemObject item, TownServicesSettings s)
        {
            if (item.IsMountable) { return s.SellMultHorse; }
            ItemObject.ItemTypeEnum t = item.ItemType;
            switch (t)
            {
                case ItemObject.ItemTypeEnum.Shield: return s.SellMultShield;
                case ItemObject.ItemTypeEnum.OneHandedWeapon:
                case ItemObject.ItemTypeEnum.TwoHandedWeapon:
                case ItemObject.ItemTypeEnum.Polearm:
                case ItemObject.ItemTypeEnum.Bow:
                case ItemObject.ItemTypeEnum.Crossbow:
                case ItemObject.ItemTypeEnum.Thrown:
                case ItemObject.ItemTypeEnum.Arrows:
                case ItemObject.ItemTypeEnum.Bolts:
                case ItemObject.ItemTypeEnum.Sling:
                case ItemObject.ItemTypeEnum.SlingStones:
                case ItemObject.ItemTypeEnum.Pistol:
                case ItemObject.ItemTypeEnum.Musket:
                case ItemObject.ItemTypeEnum.Bullets: return s.SellMultWeapon;
                case ItemObject.ItemTypeEnum.HeadArmor:
                case ItemObject.ItemTypeEnum.BodyArmor:
                case ItemObject.ItemTypeEnum.LegArmor:
                case ItemObject.ItemTypeEnum.HandArmor:
                case ItemObject.ItemTypeEnum.ChestArmor:
                case ItemObject.ItemTypeEnum.Cape:
                case ItemObject.ItemTypeEnum.HorseHarness: return s.SellMultArmors;
                default: return s.SellMultGoods;
            }
        }


        private static string PresetName(DonationService.Preset p)
        {
            switch (p)
            {
                case DonationService.Preset.Prosperity: return "城镇繁荣";
                case DonationService.Preset.Influence: return "家族影响力";
                case DonationService.Preset.Experience: return "部队经验";
                case DonationService.Preset.Balanced: return "均衡回报";
                default: return "城镇所有人好感";
            }
        }
    }

    /// <summary>
    /// 交易界面中央大字：捐赠模式下显示"这次能拿到什么、具体多少"。
    ///
    /// 为什么挂 OnTotalAmountChange 而不是 RefreshValues：
    /// 1.5.7 里 TradeLbl 只在这个私有方法里更新（OnTotalAmountChange），
    /// 而每次把物品放进交易栏都会让 TransactionDebt 变化 → 触发它。
    /// 挂在这里才能做到"放入一件就更新一次"，数字跟着变。
    ///
    /// 文案由 DonationService.BuildTradeLabel 生成，与真正发放用的是同一套公式，
    /// 不会出现"预览 +7、实际 +4"这种对不上的情况。
    /// </summary>
    [HarmonyPatch(typeof(SPInventoryVM), "OnTotalAmountChange")]
    public static class TradeDonateLabelPatch
    {
        static void Postfix(SPInventoryVM __instance)
        {
            try
            {
                if (__instance == null) { return; }
                if (TradeEnhanceState.CurrentMode != 1)
                {
                    // 售卖模式：交给原版，不干预
                    return;
                }

                var st = TownServicesSettings.Instance;
                if (st == null || !st.EnableDonation)
                {
                    // 捐赠体系关闭时一律退化售卖，别在界面上画不会兑现的承诺
                    return;
                }

                int value = TradeDonePatch.GetSoldTotal(__instance);
                string text = DonationService.BuildTradeLabel(value, st.TradeDonationRewardType);

                // 走公共 setter 才会触发 OnPropertyChangedWithValue，UI 才会立刻刷新
                __instance.TradeLbl = text;

                ModLogger.Verbose("[交易] 捐赠预览更新：价值=" + value + " 文案=" + text);
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[交易] 更新捐赠预览失败", e);
            }
        }
    }
}
