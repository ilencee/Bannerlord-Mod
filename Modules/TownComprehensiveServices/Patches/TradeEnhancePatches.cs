using TownComprehensiveServices.Core;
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
using TownComprehensiveServices.Services;
using TownComprehensiveServices.Settings;
using TownComprehensiveServices.UI;

namespace TownComprehensiveServices.Patches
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

        /// <summary>取 SPInventoryVM 当前正在使用的 InventoryLogic。</summary>
        internal static InventoryLogic GetLogic(SPInventoryVM vm)
        {
            if (vm == null || LogicField == null) { return null; }
            try { return LogicField.GetValue(vm) as InventoryLogic; }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// 读当前交易里"待卖出/待捐赠"的物品价值合计。
        /// 用于交易界面实时预览（与结算时用的是同一个账本 GetSoldItems）。
        /// </summary>
        internal static int GetSoldTotal(SPInventoryVM vm)
        {
            int total;
            string error;
            return TryGetSoldTotal(GetLogic(vm), out total, out error) ? total : 0;
        }

        internal static bool TryGetSoldTotal(SPInventoryVM vm, out int total, out string error)
        {
            return TryGetSoldTotal(GetLogic(vm), out total, out error);
        }

        internal static bool TryGetSoldTotal(InventoryLogic logic, out int total, out string error)
        {
            total = 0;
            error = null;
            try
            {
                if (logic == null)
                {
                    error = "找不到当前交易账本";
                    return false;
                }
                List<(ItemRosterElement, int)> sold = logic.GetSoldItems();
                if (sold == null)
                {
                    error = "GetSoldItems 返回空";
                    return false;
                }
                for (int i = 0; i < sold.Count; i++)
                {
                    int price = sold[i].Item2;
                    if (price > 0) { total += price; }
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        internal static int GetSoldTotal(InventoryLogic logic)
        {
            int total;
            TryGetSoldTotal(logic, out total, out _);
            return total;
        }

        /// <summary>
        /// 每次 DoneLogic 调用独立持有自己的结算状态，避免 AutoTradePro 后台结算
        /// 与交易界面结算嵌套时互相覆盖（旧版用静态单槽）。
        /// </summary>
        private sealed class DoneState
        {
            public bool Captured;
            public int GoldBefore;
            public int SoldTotal;
            public int DebtOffset;
            public int DebtBeforeWrite;
            public int DebtAfterWrite;
            public bool Donating;
        }

        static void Prefix(InventoryLogic __instance, out DoneState __state)
        {
            __state = new DoneState();

            try
            {
                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                if (s == null)
                {
                    ModLogger.Verbose("[交易] Prefix 跳过：TownComprehensiveServicesSettings.Instance 为空（MCM 未就绪）");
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

                __state.GoldBefore = main.Gold;
                __state.Captured = true;

                // 卖出总额（原版成交时逐件记账之和，含数量）
                __state.SoldTotal = GetSoldTotal(__instance);

                // 兼容关键：只认当前交易界面绑定的 logic，绝不使用全局 CurrentMode。
                // AutoTradePro 的后台挂单/商队补给有自己的 InventoryLogic，会正常按售卖结算。
                bool donateMode = TradeEnhanceState.IsDonateMode(__instance);
                if (donateMode && GetSettlement(__instance) == null)
                {
                    donateMode = false;
                    ModLogger.Warn("[交易] 当前交易没有城镇回报对象，按售卖结算（商队/路边交易不支持捐赠）");
                }
                if (donateMode && !s.EnableDonation)
                {
                    ModLogger.Warn("[交易] 选了捐赠模式但 MCM「启用捐赠体系」关闭，本次按售卖结算");
                }
                __state.Donating = donateMode && s.EnableDonation && __state.SoldTotal > 0;

                if (__state.Donating && DebtSetter != null)
                {
                    // 卖出让 TransactionDebt 变成负数；把卖出额加回去 = 原版不认这笔卖出
                    int before = __instance.TransactionDebt;
                    int after = before + __state.SoldTotal;
                    DebtSetter.Invoke(__instance, new object[] { after });
                    __state.DebtOffset = __state.SoldTotal;
                    __state.DebtBeforeWrite = before;
                    __state.DebtAfterWrite = after;
                    ModLogger.Log("[交易] 捐赠预结算：TransactionDebt " + before + " -> " + after
                        + "（抵消卖出 " + __state.SoldTotal + "，原版不再为这批物品付钱）");
                }
                else if (__state.Donating)
                {
                    ModLogger.Warn("[交易] 拿不到 TransactionDebt setter，捐赠将退回「先给钱再扣回」的兜底方式");
                }

                ModLogger.Verbose("[交易] Prefix 成交前金币=" + __state.GoldBefore
                    + " 模式=" + (donateMode ? "捐赠" : "售卖")
                    + " 卖出合计=" + __state.SoldTotal
                    + " 定居点=" + NameOf(__instance.CurrentSettlementComponent)
                    + " 商队=" + NameOf(__instance.CurrentMobileParty));
            }
            catch (Exception e)
            {
                __state.Captured = false;
                ModLogger.Error("[交易] DoneLogic Prefix 异常（已跳过）", e);
            }
        }

        static void Postfix(InventoryLogic __instance, bool __result, DoneState __state)
        {
            if (__state == null || !__state.Captured) { return; }
            __state.Captured = false;

            try
            {
                // 结算没成功（物品预览中 / 钱不够 / 被原版拦下）→ 把抵消掉的账单退回去，其他一律不动
                if (!__result)
                {
                    if (__state.DebtOffset != 0) { RevertDebt(__instance, __state); }
                    ModLogger.Log("[交易] DoneLogic 返回 false（预览中或钱不够），已撤销预结算，不做任何回报。金币="
                        + (Hero.MainHero == null ? -1 : Hero.MainHero.Gold));
                    return;
                }
                if (__instance == null || !__instance.IsTrading)
                {
                    if (__state.DebtOffset != 0) { RevertDebt(__instance, __state); }
                    return;
                }

                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                if (s == null || !s.EnableGranary)
                {
                    if (__state.DebtOffset != 0) { RevertDebt(__instance, __state); }
                    return;
                }
                Hero main = Hero.MainHero;
                if (main == null)
                {
                    if (__state.DebtOffset != 0) { RevertDebt(__instance, __state); }
                    return;
                }

                List<(ItemRosterElement, int)> sold = __instance.GetSoldItems();
                if (sold == null || sold.Count == 0)
                {
                    if (__state.DebtOffset != 0) { RevertDebt(__instance, __state); }
                    ModLogger.Verbose("[交易] 本次没有卖出物品，跳过结算。金币 " + __state.GoldBefore + " -> " + main.Gold);
                    return;
                }

                // ---- 捐赠 ----
                if (__state.Donating)
                {
                    // 逐件明细
                    for (int i = 0; i < sold.Count; i++)
                    {
                        ItemObject io = sold[i].Item1.EquipmentElement.Item;
                        ModLogger.Verbose("[交易]   捐赠明细 #" + i + " 物品=" + (io == null ? "(null)" : io.Name.ToString())
                            + " 数量=" + sold[i].Item1.Amount + " 成交价合计=" + sold[i].Item2);
                    }

                    ModLogger.Log("[交易] 捐赠结算：物品价值=" + __state.SoldTotal
                        + " 金币 " + __state.GoldBefore + " -> " + main.Gold
                        + "（原版未支付，无需扣回）");

                    if (__state.DebtOffset > 0) { GrantDonationRewards(__instance, s, main, __state.SoldTotal); }
                    else { FallbackDeductAndReward(__instance, s, main, __state); }   // 反射拿不到 setter 时的兜底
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
                    + " 件数=" + sold.Count + " 金币 " + __state.GoldBefore + " -> " + main.Gold);

                // 远离 0 取整：正数保持原来的 Floor，负数用 Ceiling 避免多扣。
                int bonus = (int)(bonusAcc >= 0 ? Math.Floor(bonusAcc) : Math.Ceiling(bonusAcc));
                if (bonus != 0)
                {
                    long appliedLong = bonus;
                    if (appliedLong < 0)
                    {
                        // 金币为 0 或负债时最多扣到 0，绝不能把负数夹紧成正数而凭空加钱。
                        long maxDeduct = Math.Max(main.Gold, 0);
                        if (-appliedLong > maxDeduct) { appliedLong = -maxDeduct; }
                    }
                    int applied = (int)appliedLong;
                    string clampNote = appliedLong == bonus ? "" : "（应扣 " + (-(long)bonus) + "，金币不足，实际扣 " + (-applied) + "）";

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
                if (__state.DebtOffset != 0) { RevertDebt(__instance, __state); }
                ModLogger.Error("[交易] DoneLogic 结算补丁异常", e);
            }
        }

        /// <summary>
        /// 把 Prefix 里抵消掉的账单加回去（结算失败 / 异常时恢复原状）。
        /// 只有当债务仍是我们写入的值时才回退，避免覆盖其它 Mod 的改动。
        /// </summary>
        private static void RevertDebt(InventoryLogic logic, DoneState state)
        {
            try
            {
                if (logic == null || DebtSetter == null || state == null || state.DebtOffset == 0) { return; }
                int current = logic.TransactionDebt;
                if (current != state.DebtAfterWrite)
                {
                    ModLogger.Warn("[交易] 债务已被其它逻辑改动（" + state.DebtAfterWrite + " -> " + current
                        + "），跳过撤销以免覆盖他人账目");
                    return;
                }
                int restored = state.DebtBeforeWrite;
                DebtSetter.Invoke(logic, new object[] { restored });
                ModLogger.Log("[交易] 已撤销预结算：TransactionDebt " + current + " -> " + restored);
            }
            catch (Exception e)
            {
                ModLogger.Error("[交易] 撤销预结算失败（账单可能残留）", e);
            }
            finally
            {
                state.DebtOffset = 0;
            }
        }

        /// <summary>捐赠：发四项回报（钱已经被原版 "不支付" 掉了，这里不碰金币）。</summary>
        private static void GrantDonationRewards(InventoryLogic logic, TownComprehensiveServicesSettings s, Hero main, int value)
        {
            Settlement settlement = GetSettlement(logic);
            if (settlement == null)
            {
                ModLogger.Warn("[交易] 捐赠：非定居点交易（商队），无法发放城镇回报。物品价值 " + value);
                InformationManager.DisplayMessage(new InformationMessage(
                    "物品已捐赠，但在商队交易中无法发放城镇回报。"));
                return;
            }

            DonationService.Preset preset = DonationService.PresetFromType(s.TradeDonationRewardType);
            int effectiveValue = DonationService.GetEffectiveDonationValue(value);

            DonationService donation = new DonationService();
            donation.GrantRewards(settlement, effectiveValue, preset, "交易捐赠 价值" + value);

            ModLogger.Log("[交易] 捐赠完成：回报 " + preset + " 有效价值 " + effectiveValue
                + "，定居点=" + settlement.Name.ToString() + "，金币=" + main.Gold);
            InformationManager.DisplayMessage(new InformationMessage(
                "物品已捐赠，回报类型：" + PresetName(preset)));
        }

        /// <summary>交易对应的城镇；商队/路边交易为 null。</summary>
        internal static Settlement GetSettlement(InventoryLogic logic)
        {
            if (logic == null) { return null; }
            if (logic.CurrentSettlementComponent != null)
            {
                return logic.CurrentSettlementComponent.Settlement;
            }
            // 商队/路边交易没有定居点组件。此时即使玩家站在城镇里，也不能把回报发给本地城镇，
            // 否则会出现「物品给商队、回报给城镇」的错位（旧实现直接回退到 CurrentSettlement）。
            if (logic.CurrentMobileParty != null) { return null; }
            return Settlement.CurrentSettlement;
        }

        /// <summary>
        /// 兜底路径：万一拿不到 TransactionDebt setter（游戏大版本改名），
        /// 退回"原版给了钱再扣回"的做法，至少数字不出错。
        /// </summary>
        private static void FallbackDeductAndReward(InventoryLogic logic, TownComprehensiveServicesSettings s, Hero main, DoneState state)
        {
            int received = main.Gold - state.GoldBefore;
            int receivedValue = received >= 0 ? received : 0;
            int deduct = Math.Min(state.SoldTotal, receivedValue);

            ModLogger.Warn("[交易] 走兜底扣回路径：卖出 " + state.SoldTotal + " 实际到账 " + received + " 扣回 " + deduct);
            if (deduct > 0) { main.Gold -= deduct; }
            RestoreTraderGold(logic, deduct);
            // 回报必须按实际到账价值计算，不能因为 setter 反射失败而按全额发放。
            GrantDonationRewards(logic, s, main, deduct);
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
        internal static float GetSellMultiplier(ItemObject item, TownComprehensiveServicesSettings s)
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
                if (TradeEnhanceState.GetMode(__instance) != 1)
                {
                    // 当前 VM 处于售卖模式：交给原版，不干预
                    return;
                }

                var st = TownComprehensiveServicesSettings.Instance;
                if (st == null || !st.EnableDonation)
                {
                    // 捐赠体系关闭时一律退化售卖，别在界面上画不会兑现的承诺
                    return;
                }
                Settlement settlement = TradeDonePatch.GetSettlement(TradeDonePatch.GetLogic(__instance));
                if (settlement == null)
                {
                    // 商队交易没有城镇回报，保留原版金币文案
                    return;
                }

                int value;
                string previewError;
                if (!TradeDonePatch.TryGetSoldTotal(__instance, out value, out previewError))
                {
                    __instance.TradeLbl = "捐赠 · 预览不可用，请勿继续放入物品（" + previewError + "）";
                    ModLogger.Warn("[交易] 捐赠预览读取失败：" + previewError);
                    return;
                }

                string text = DonationService.BuildTradeLabel(value, st.TradeDonationRewardType, settlement);
                // 走公共 setter 才会触发 OnPropertyChangedWithValue，UI 才会立刻刷新
                __instance.TradeLbl = text;
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[交易] 更新捐赠预览失败", e);
            }
        }
    }
}
