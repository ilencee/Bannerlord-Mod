using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Library;
using YourMod.Core;
using YourMod.Patches;
using YourMod.Services;
using YourMod.Settings;

namespace YourMod.UI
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

        public TradeEnhanceMixin(SPInventoryVM vm) : base(vm)
        {
            // v0.4.1 修复：交易界面每次打开都把共享状态复位。
            // 原先只设了局部的 _settleMode=0，静态 CurrentMode 会保留上次会话的值 ——
            // UI 显示"售卖"，而 Harmony 补丁读到的仍是 1（捐赠）→ 卖东西不给钱反而扣钱。
            _settleMode = 0;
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
            SetMode(_settleMode == 0 ? 1 : 0);
        }

        // v0.6：两个独立按钮（售卖/捐赠），Radio 互斥，默认售卖。
        [DataSourceProperty] public bool IsSellMode { get { return _settleMode == 0; } }
        [DataSourceProperty] public bool IsDonateMode { get { return _settleMode == 1; } }
        [DataSourceProperty] public string SellModeText { get { return "售卖"; } }
        [DataSourceProperty] public string DonateModeText { get { return "捐赠"; } }

        [DataSourceMethod]
        public void ExecuteSetSellMode() { SetMode(0); }

        [DataSourceMethod]
        public void ExecuteSetDonateMode() { SetMode(1); }

        private void SetMode(int mode)
        {
            SettleMode = mode;
            // 同步到静态状态，供 Harmony 结算补丁读取；并通知两个 Radio 的选中态
            TradeEnhanceState.CurrentMode = SettleMode;
            ModLogger.Log("[交易] 交易模式切换 -> " + (SettleMode == 0 ? "售卖" : "捐赠"));
            OnPropertyChanged("IsSellMode");
            OnPropertyChanged("IsDonateMode");
            UpdateTradeLabel();
        }

        /// <summary>
        /// 切到捐赠时立刻把中央大字改成"这次能拿到什么、多少"（例：每位要人关系 +7）。
        /// 之后每放入一件物品，原版 OnTotalAmountChange 会触发 TradeDonateLabelPatch 重算，
        /// 所以这里只负责"刚按下按钮、还没动物品"的那一瞬间。
        /// 切回售卖不做干预：原版下一次刷新会自己写回"你将获得X金币"。
        /// </summary>
        private void UpdateTradeLabel()
        {
            try
            {
                if (ViewModel == null || SettleMode != 1) { return; }

                TownServicesSettings s = TownServicesSettings.Instance;
                if (s == null) { return; }
                if (!s.EnableDonation)
                {
                    ModLogger.Verbose("[交易] 捐赠体系已关闭，界面不显示回报预览（实际按售卖结算）");
                    return;
                }

                int value = TradeDonePatch.GetSoldTotal(ViewModel);
                string text = DonationService.BuildTradeLabel(value, s.TradeDonationRewardType);
                ViewModel.TradeLbl = text;
                ModLogger.Verbose("[交易] 捐赠预览：" + text);
            }
            catch (System.Exception e)
            {
                ModLogger.Log("[交易] 更新捐赠预览失败", e);
            }
        }

        public override void OnRefresh()
        {
            base.OnRefresh();
            // v0.4.1：UI 是唯一权威 —— 每次刷新都把静态模式对齐到当前 Radio 选中态，
            // 彻底避免"界面显示售卖、补丁按捐赠结算"的错账。
            TradeEnhanceState.CurrentMode = _settleMode;
        }
    }
}
