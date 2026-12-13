using System.Reflection;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Library;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Patches;
using TownComprehensiveServices.Services;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 通用交易增强的 ViewModel mixin（v0.4）。
    /// 给原版物品栏 SPInventoryVM 注入「售卖 / 捐赠」模式开关命令与绑定属性。
    /// 通过 UIExtenderEx 非侵入注入，不改原版类；失败时不影响原版交易。
    ///
    /// ASSEMBLY_CONFIRMED（1.5.7）：SPInventoryVM 位于 TaleWorlds.CampaignSystem.ViewModelCollection.Inventory。
    /// DOC_CONFIRMED：UIExtenderEx ViewModelMixin + BaseViewModelMixin&lt;T&gt; 为标准注入方式。
    /// </summary>
    [ViewModelMixin]
    public class TradeEnhanceMixin : BaseViewModelMixin<SPInventoryVM>
    {
        // 0 = 售卖（原版行为，可叠加品类倍率），1 = 捐赠（走捐赠体系四项回报）
        private int _settleMode = 0;

        // 1.5.7 原版只在 OnTotalAmountChange(int) 里写 TradeLbl。
        // 点击「售卖」时没有金额变化，必须主动调一次，才能把捐赠预览立刻换回金币。
        private static readonly FieldInfo InventoryLogicField =
            typeof(SPInventoryVM).GetField("_inventoryLogic", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo TotalAmountChangeMethod =
            typeof(SPInventoryVM).GetMethod("OnTotalAmountChange",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new[] { typeof(int) }, null);

        public TradeEnhanceMixin(SPInventoryVM vm) : base(vm)
        {
            // v0.4.1 修复：交易界面每次打开都把共享状态复位。
            // 原先只设了局部的 _settleMode=0，静态 CurrentMode 会保留上次会话的值 ——
            // UI 显示"售卖"，而 Harmony 补丁读到的仍是 1（捐赠）→ 卖东西不给钱反而扣钱。
            _settleMode = 0;
            // 把当前 VM 和它的 InventoryLogic 绑定登记；结算补丁只认这个绑定，
            // AutoTradePro 的后台 logic 不会因此被误判成捐赠。
            TradeEnhanceState.Register(ViewModel, TradeDonePatch.GetLogic(ViewModel));
            TradeEnhanceState.ResetForNewSession();
        }

        /// <summary>当前结算模式：0=售卖，1=捐赠。</summary>
        [DataSourceProperty]
        public int SettleMode
        {
            get { return _settleMode; }
            set
            {
                if (_settleMode != value)
                {
                    _settleMode = value;
                    OnPropertyChanged("SettleMode");
                    OnPropertyChanged("SettleModeText");
                }
            }
        }

        /// <summary>给 UI 绑定的模式文本。</summary>
        [DataSourceProperty]
        public string SettleModeText
        {
            get { return _settleMode == 0 ? "售卖" : "捐赠"; }
        }

        /// <summary>切换售卖/捐赠模式（供注入的开关按钮调用）。</summary>
        [DataSourceMethod]
        public void ToggleSettleMode()
        {
            if (_settleMode == 0) { ExecuteSetDonateMode(); }
            else { SetMode(0); }
        }

        // v0.6：两个独立按钮（售卖/捐赠），Radio 互斥，默认售卖。
        [DataSourceProperty] public bool IsSellMode { get { return _settleMode == 0; } }
        [DataSourceProperty] public bool IsDonateMode { get { return _settleMode == 1; } }
        [DataSourceProperty] public string SellModeText { get { return "售卖"; } }
        [DataSourceProperty] public string DonateModeText { get { return "捐赠"; } }

        [DataSourceMethod]
        public void ExecuteSetSellMode() { SetMode(0); }

        [DataSourceMethod]
        public void ExecuteSetDonateMode()
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            if (s == null || !s.EnableDonation)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "捐赠体系未启用，已保持售卖模式。"));
                SetMode(0);
                return;
            }
            // 商队/路边交易没有可发放城镇回报的 settlement，禁止进入捐赠模式，
            // 否则物品被拿走、金币不支付、回报却为 0。
            if (TradeDonePatch.GetSettlement(TradeDonePatch.GetLogic(ViewModel)) == null)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "当前交易没有城镇回报对象，已保持售卖模式。"));
                SetMode(0);
                return;
            }
            int previewTotal;
            string previewError;
            if (!TradeDonePatch.TryGetSoldTotal(ViewModel, out previewTotal, out previewError))
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "捐赠回报预览不可用（" + previewError + "），已保持售卖模式。"));
                SetMode(0);
                return;
            }
            SetMode(1);
        }

        private void SetMode(int mode)
        {
            SettleMode = mode;
            // CurrentMode 只供 AutoTradePro 标签仲裁；结算走按 logic 绑定的 IsDonateMode。
            TradeEnhanceState.SetMode(ViewModel, SettleMode);
            ModLogger.Log("[交易] 交易模式切换 -> " + (SettleMode == 0 ? "售卖" : "捐赠"));
            OnPropertyChanged("IsSellMode");
            OnPropertyChanged("IsDonateMode");
            UpdateTradeLabel();
        }

        /// <summary>
        /// 模式切换后立刻刷新中央大字：
        /// - 捐赠：本模块写"这次能拿到什么、多少"（例：每位要人关系 +7）；放入物品后由 TradeDonateLabelPatch 继续实时更新。
        /// - 售卖：主动调用原版 OnTotalAmountChange，马上写回"你将获得/支付 X 金币"；之后金额变化仍由原版实时更新。
        /// 两个模式各写各的内容，但共用同一行 TradeLbl，所以必须在点击时就抢占，而不是等下一次金额变化。
        /// </summary>
        private void UpdateTradeLabel()
        {
            if (ViewModel == null) { return; }
            if (SettleMode == 0)
            {
                RefreshVanillaTradeLabel();
                return;
            }

            try
            {
                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                if (s == null || !s.EnableDonation)
                {
                    ModLogger.Verbose("[交易] 捐赠体系已关闭，界面恢复售卖金币显示");
                    SetMode(0);
                    return;
                }
                if (TradeDonePatch.GetSettlement(TradeDonePatch.GetLogic(ViewModel)) == null)
                {
                    SetMode(0);
                    return;
                }

                int value = TradeDonePatch.GetSoldTotal(ViewModel);
                Settlement settlement = TradeDonePatch.GetSettlement(TradeDonePatch.GetLogic(ViewModel));
                string text = DonationService.BuildTradeLabel(value, s.TradeDonationRewardType, settlement);
                ViewModel.TradeLbl = text;
                ModLogger.Verbose("[交易] 捐赠预览：" + text);
            }
            catch (System.Exception e)
            {
                ModLogger.Log("[交易] 更新捐赠预览失败", e);
            }
        }

        private void RefreshVanillaTradeLabel()
        {
            try
            {
                InventoryLogic logic = InventoryLogicField?.GetValue(ViewModel) as InventoryLogic;
                if (logic == null || TotalAmountChangeMethod == null)
                {
                    ModLogger.Verbose("[交易] 找不到原版 OnTotalAmountChange，售卖标签等待下一次金额变化");
                    return;
                }

                TotalAmountChangeMethod.Invoke(ViewModel, new object[] { logic.TotalAmount });
            }
            catch (System.Exception e)
            {
                ModLogger.Verbose("[交易] 恢复售卖金币标签失败", e);
            }
        }

        public override void OnRefresh()
        {
            base.OnRefresh();
            // UI 是唯一权威：每次刷新都把当前 VM 的模式对齐到 Radio 选中态。
            TradeEnhanceState.SetMode(ViewModel, _settleMode);
        }
    }
}
