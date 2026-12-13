namespace YourMod.UI
{
    /// <summary>
    /// 交易增强的跨组件共享状态（v0.4.2）。
    /// ViewModelMixin 切换模式时写入，Harmony 结算补丁读取，决定如何结算。
    /// 仅运行时状态，不写入存档。
    ///
    /// v0.4.2：不再保存"卖出累计/待发倍率"这类账面中间值。
    /// 账目一律在 InventoryLogic.DoneLogic() 结算时从 GetSoldItems() 一次性算出 ——
    /// 逐次点击累计会漏掉"全部卖出/拖拽"，还容易跨会话残留。
    /// 这里只剩一个模式开关，每次打开交易界面由 mixin 复位。
    /// </summary>
    public static class TradeEnhanceState
    {
        // 0 = 售卖（原版 + 品类倍率），1 = 捐赠（撤回所得 + 四项回报）
        public static int CurrentMode = 0;

        /// <summary>打开交易界面时复位（见 TradeEnhanceMixin 构造函数）。</summary>
        public static void ResetForNewSession()
        {
            CurrentMode = 0;
        }
    }
}
