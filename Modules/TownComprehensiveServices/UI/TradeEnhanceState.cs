using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 交易增强的跨组件共享状态。
    ///
    /// 兼容性修复：结算模式必须与具体 InventoryLogic 绑定。
    /// 旧版只用全局 CurrentMode，AutoTradePro 的后台挂单/商队补给调用
    /// InventoryLogic.DoneLogic() 时也会被当成“捐赠”，导致后台交易不给金币。
    /// 现在每个 SPInventoryVM 持有自己的模式，并登记它对应的 InventoryLogic；
    /// 只有这个 logic 的 DoneLogic 才允许进入捐赠分支。
    ///
    /// CurrentMode 保留给 UI 标签仲裁（AutoTradePro 反射读取），不再作为结算依据。
    /// 仅运行时状态，不写入存档。
    /// </summary>
    public static class TradeEnhanceState
    {
        private sealed class ModeToken
        {
            public int Mode;
            public InventoryLogic Logic;
        }

        private static readonly ConditionalWeakTable<SPInventoryVM, ModeToken> VmTokens =
            new ConditionalWeakTable<SPInventoryVM, ModeToken>();

        // 用弱引用绑定 logic -> 当前 UI 的 VM；后台 logic 永远不在表里
        private static readonly ConditionalWeakTable<InventoryLogic, SPInventoryVM> LogicOwners =
            new ConditionalWeakTable<InventoryLogic, SPInventoryVM>();

        // 0 = 售卖，1 = 捐赠。只给标签显示/外部兼容探测用，不做结算判断。
        public static int CurrentMode = 0;

        private static ModeToken GetOrCreateToken(SPInventoryVM vm)
        {
            ModeToken token;
            if (!VmTokens.TryGetValue(vm, out token))
            {
                token = new ModeToken();
                VmTokens.Add(vm, token);
            }
            return token;
        }

        /// <summary>交易界面创建时登记 VM 与它正在使用的 InventoryLogic，并复位为售卖。</summary>
        public static void Register(SPInventoryVM vm, InventoryLogic logic)
        {
            if (vm == null) { return; }
            ModeToken token = GetOrCreateToken(vm);
            token.Mode = 0;
            token.Logic = logic;

            if (logic != null)
            {
                LogicOwners.Remove(logic);
                LogicOwners.Add(logic, vm);
            }
            CurrentMode = 0;
        }

        /// <summary>设置某个交易界面的模式，同时同步给标签仲裁用的 CurrentMode。</summary>
        public static void SetMode(SPInventoryVM vm, int mode)
        {
            CurrentMode = mode;
            if (vm == null) { return; }
            GetOrCreateToken(vm).Mode = mode;
        }

        public static int GetMode(SPInventoryVM vm)
        {
            if (vm == null) { return 0; }
            ModeToken token;
            return VmTokens.TryGetValue(vm, out token) ? token.Mode : 0;
        }

        /// <summary>结算补丁专用：只有当前交易界面绑定的那个 logic 才可能是捐赠。</summary>
        public static bool IsDonateMode(InventoryLogic logic)
        {
            if (logic == null) { return false; }
            SPInventoryVM vm;
            return LogicOwners.TryGetValue(logic, out vm) && GetMode(vm) == 1;
        }

        public static void ResetForNewSession()
        {
            CurrentMode = 0;
        }
    }
}
