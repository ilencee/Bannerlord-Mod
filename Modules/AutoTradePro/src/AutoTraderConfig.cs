namespace AutoTrader
{
    /// <summary>
    /// 配置代理层：保持 Redux 原算法层调用的属性名不变，实际值来自 MCM 的 AutoTradeSettings。
    /// 这样 AutoTradeLogic / AutoTradeSpecialRules / AutoTradeLogicConnector 一行都不用改。
    /// </summary>
    public static class AutoTraderConfig
    {
        // MCM 设置实例在模块加载早期可能尚未就绪；用空对象兜底，避免启动期 NullReferenceException。
        private static AutoTradeSettings S
        {
            get
            {
                try
                {
                    return AutoTradeSettings.Instance ?? AutoTradeSettingsFallback;
                }
                catch
                {
                    return AutoTradeSettingsFallback;
                }
            }
        }

        private static readonly AutoTradeSettings AutoTradeSettingsFallback = new AutoTradeSettings();

        public static string AutoTraderGameVersion { get { return "v1.5.7"; } }

        public static int MaxKeepGrainsValue { get { return 500; } }
        public static int MaxKeepHardwoodValue { get { return 500; } }

        public static int BuyThresholdValue { get { return S.BuyThresholdValue; } set { S.BuyThresholdValue = value; } }
        public static int SellThresholdValue { get { return S.SellThresholdValue; } set { S.SellThresholdValue = value; } }
        public static bool SimpleTradingAI { get { return S.SimpleTradingAI; } set { S.SimpleTradingAI = value; } }
        public static bool UseWeightedValue { get { return S.UseWeightedValue; } set { S.UseWeightedValue = value; } }
        public static int MaxCapacityValue { get { return S.MaxCapacityValue; } set { S.MaxCapacityValue = value; } }
        public static int KeepGrainsMinValue { get { return S.KeepGrainsMinValue; } set { S.KeepGrainsMinValue = value; } }
        public static int KeepGrainsMaxValue { get { return S.KeepGrainsMaxValue; } set { S.KeepGrainsMaxValue = value; } }
        public static int KeepConsumablesMinValue { get { return S.KeepConsumablesMinValue; } set { S.KeepConsumablesMinValue = value; } }
        public static int KeepConsumablesMaxValue { get { return S.KeepConsumablesMaxValue; } set { S.KeepConsumablesMaxValue = value; } }
        public static int UseInventorySpaceValue { get { return S.UseInventorySpaceValue; } set { S.UseInventorySpaceValue = value; } }
        public static int KeepHardwoodValue { get { return S.KeepHardwoodValue; } set { S.KeepHardwoodValue = value; } }
        public static int HardwoodBuyThresholdValue { get { return S.HardwoodBuyThresholdValue; } set { S.HardwoodBuyThresholdValue = value; } }
        public static int KeepWagesValue { get { return S.KeepWagesValue; } set { S.KeepWagesValue = value; } }
        public static int SearchRadiusValue { get { return S.SearchRadiusValue; } set { S.SearchRadiusValue = value; } }
        public static int WeaponsArmorTierValue { get { return S.WeaponsArmorTierValue; } set { S.WeaponsArmorTierValue = value; } }

        public static bool UseAltATValue { get { return false; } set { } }
        public static bool SellSmithingValue { get { return S.SellSmithingValue; } set { S.SellSmithingValue = value; } }
        public static bool KeepSmeltingValue { get { return S.KeepSmeltingValue; } set { S.KeepSmeltingValue = value; } }
        public static bool ResupplyHardwoodValue { get { return S.ResupplyHardwoodValue; } set { S.ResupplyHardwoodValue = value; } }
        public static bool MountTroopsValue { get { return S.MountTroopsValue; } set { S.MountTroopsValue = value; } }
        public static bool MountTroopsWarValue { get { return S.MountTroopsWarValue; } set { S.MountTroopsWarValue = value; } }
        public static bool BuyMountsValue { get { return S.BuyMountsValue; } set { S.BuyMountsValue = value; } }
        public static bool SellMountsValue { get { return S.SellMountsValue; } set { S.SellMountsValue = value; } }
        public static int KeepWarMountsValue { get { return S.KeepWarMountsValue; } set { S.KeepWarMountsValue = value; } }
        public static int KeepSpareMountsValue { get { return S.KeepSpareMountsValue; } set { S.KeepSpareMountsValue = value; } }
        public static int MaxHerdTradePercentValue { get { return S.MaxHerdTradePercentValue; } set { S.MaxHerdTradePercentValue = value; } }
        public static int MaxHorseGoldPerTypeValue { get { return S.MaxHorseGoldPerTypeValue; } set { S.MaxHorseGoldPerTypeValue = value; } }
        public static int MaxHorseGoldPerTypeInf { get { return 205000; } }

        public static int PortUseInventorySpaceValue { get { return S.PortUseInventorySpaceValue; } set { S.PortUseInventorySpaceValue = value; } }
        public static int PortMaxCapacityValue { get { return S.PortMaxCapacityValue; } set { S.PortMaxCapacityValue = value; } }
        public static int PortMaxItemCountValue { get { return S.PortMaxItemCountValue; } set { S.PortMaxItemCountValue = value; } }
        public static int PortMaxItemCountInf { get { return 1010; } }
        public static int MinBuyProfitValue { get { return S.MinBuyProfitValue; } set { S.MinBuyProfitValue = value; } }
        public static int PortMinBuyProfitValue { get { return S.PortMinBuyProfitValue; } set { S.PortMinBuyProfitValue = value; } }
        public static int BuyProfitOverrideValue { get { return S.BuyProfitOverrideValue; } set { S.BuyProfitOverrideValue = value; } }

        public static bool ResupplyValue { get { return S.ResupplyValue; } set { S.ResupplyValue = value; } }
        public static bool JunkCattleValue { get { return false; } set { } }
        public static bool SellFromBothRostersValue { get { return S.SellFromBothRostersValue; } set { S.SellFromBothRostersValue = value; } }

        public static bool BuyHorsesValue { get { return S.BuyLivestockValue; } set { S.BuyLivestockValue = value; } }
        public static bool SellHorsesValue { get { return S.SellLivestockValue; } set { S.SellLivestockValue = value; } }
        public static bool BuyWeaponsValue { get { return S.BuyWeaponsValue; } set { S.BuyWeaponsValue = value; } }
        public static bool SellWeaponsValue { get { return S.SellWeaponsValue; } set { S.SellWeaponsValue = value; } }
        public static bool BuyArmorValue { get { return S.BuyArmorValue; } set { S.BuyArmorValue = value; } }
        public static bool SellArmorValue { get { return S.SellArmorValue; } set { S.SellArmorValue = value; } }
        public static bool BuyGoodsValue { get { return S.BuyGoodsValue; } set { S.BuyGoodsValue = value; } }
        public static bool SellGoodsValue { get { return S.SellGoodsValue; } set { S.SellGoodsValue = value; } }
        public static bool BuyConsumablesValue { get { return S.BuyConsumablesValue; } set { S.BuyConsumablesValue = value; } }
        public static bool SellConsumablesValue { get { return S.SellConsumablesValue; } set { S.SellConsumablesValue = value; } }
        public static bool BuyLivestockValue { get { return S.BuyLivestockValue; } set { S.BuyLivestockValue = value; } }
        public static bool SellLivestockValue { get { return S.SellLivestockValue; } set { S.SellLivestockValue = value; } }

        public static int Version { get { return 2; } }
        public static bool DebugMode { get { return S.DebugMode; } set { S.DebugMode = value; } }

        // MCM 自行持久化，以下方法保留签名供算法层调用，不再读写独立 XML 文件。
        public static void Initialize() { }
        public static void ReloadDebugMode() { }
        public static void Save() { }
    }
}
