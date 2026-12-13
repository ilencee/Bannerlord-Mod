using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace AutoTrader
{
    /// <summary>
    /// AutoTradePro 的全局设置（MCM v5）。
    /// 配置项名称与 Redux 原版 AutoTraderConfig 保持一致，便于算法层代理。
    /// 全局设置：存 Configs 目录，不随战役存档，符合原 Mod「不写存档」的设计。
    /// </summary>
    public class AutoTradeSettings : AttributeGlobalSettings<AutoTradeSettings>
    {
        public override string Id { get { return "AutoTradePro_v1"; } }
        public override string DisplayName { get { return "自动交易 Pro"; } }
        public override string FolderName { get { return "AutoTradePro"; } }
        public override string FormatType { get { return "xml"; } }

        // ---------------- 价格 ----------------
        [SettingPropertyBool("启用绿红价格 AI", Order = 0, RequireRestart = false,
            HintText = "开启后用原版绿/红价格颜色交易（随交易谣言变强）；关闭则用下面的百分比阈值。")]
        [SettingPropertyGroup("价格")]
        public bool SimpleTradingAI { get; set; } = false;

        [SettingPropertyBool("按距离加权平均价", Order = 1, RequireRestart = false,
            HintText = "越远的城镇对平均价影响越小。")]
        [SettingPropertyGroup("价格")]
        public bool UseWeightedValue { get; set; } = false;

        [SettingPropertyInteger("买入价格上限 %", 1, 300, Order = 2, RequireRestart = false,
            HintText = "低于外地平均卖价的这个百分比才买。默认 75。")]
        [SettingPropertyGroup("价格")]
        public int BuyThresholdValue { get; set; } = 75;

        [SettingPropertyInteger("卖出价格下限 %", 1, 300, Order = 3, RequireRestart = false,
            HintText = "高于外地平均卖价的这个百分比才卖。默认 90。")]
        [SettingPropertyGroup("价格")]
        public int SellThresholdValue { get; set; } = 90;

        [SettingPropertyInteger("均价搜索半径", 0, 1000, Order = 4, RequireRestart = false,
            HintText = "计算平均价时考虑多远的城镇；999 及以上视为无限。默认 300。")]
        [SettingPropertyGroup("价格")]
        public int SearchRadiusValue { get; set; } = 300;

        [SettingPropertyInteger("最低每10重量利润", 0, 1000, Order = 5, RequireRestart = false,
            HintText = "常规买货跳过利润过低的物品。默认 50。")]
        [SettingPropertyGroup("价格")]
        public int MinBuyProfitValue { get; set; } = 50;

        [SettingPropertyInteger("单件利润兜底", 0, 10000, Order = 6, RequireRestart = false,
            HintText = "单件利润达到该金额时，即使超过买入百分比也买；0 为关闭。默认 1000。")]
        [SettingPropertyGroup("价格")]
        public int BuyProfitOverrideValue { get; set; } = 1000;

        // ---------------- 金币与空间 ----------------
        [SettingPropertyInteger("可用背包空间 %", 0, 150, Order = 10, RequireRestart = false,
            HintText = "自动交易最多使用多少比例的携带上限。默认 90。")]
        [SettingPropertyGroup("金币与空间")]
        public int UseInventorySpaceValue { get; set; } = 90;

        [SettingPropertyInteger("同类物品占比上限 %", 0, 100, Order = 11, RequireRestart = false,
            HintText = "同一种物品最多占携带上限的百分比。默认 20。")]
        [SettingPropertyGroup("金币与空间")]
        public int MaxCapacityValue { get; set; } = 20;

        [SettingPropertyInteger("保留军饷天数", 0, 60, Order = 12, RequireRestart = false,
            HintText = "交易后至少留够这些天的部队工资。默认 7。")]
        [SettingPropertyGroup("金币与空间")]
        public int KeepWagesValue { get; set; } = 7;

        // ---------------- 食物 ----------------
        [SettingPropertyBool("自动补食物", Order = 20, RequireRestart = false,
            HintText = "不论价格，把食物补到下面的保留量。独立于「交易消耗品」开关。")]
        [SettingPropertyGroup("食物")]
        public bool ResupplyValue { get; set; } = true;

        [SettingPropertyInteger("谷物保留下限", 0, 1000, Order = 21, RequireRestart = false,
            HintText = "谷物低于此数量时自动买入，卖到此数量为止。默认 10。")]
        [SettingPropertyGroup("食物")]
        public int KeepGrainsMinValue { get; set; } = 10;

        [SettingPropertyInteger("谷物保留上限", 0, 1000, Order = 22, RequireRestart = false,
            HintText = "谷物高于此数量才会被卖出。默认 50。")]
        [SettingPropertyGroup("食物")]
        public int KeepGrainsMaxValue { get; set; } = 50;

        [SettingPropertyInteger("其他消耗品保留下限", 0, 1000, Order = 23, RequireRestart = false,
            HintText = "默认 4。")]
        [SettingPropertyGroup("食物")]
        public int KeepConsumablesMinValue { get; set; } = 4;

        [SettingPropertyInteger("其他消耗品保留上限", 0, 1000, Order = 24, RequireRestart = false,
            HintText = "默认 50。")]
        [SettingPropertyGroup("食物")]
        public int KeepConsumablesMaxValue { get; set; } = 50;

        // ---------------- 硬木 ----------------
        [SettingPropertyBool("自动补硬木", Order = 30, RequireRestart = false,
            HintText = "把硬木补到下面的保留量，有独立价格阈值。")]
        [SettingPropertyGroup("硬木")]
        public bool ResupplyHardwoodValue { get; set; } = true;

        [SettingPropertyInteger("硬木保留量", 0, 500, Order = 31, RequireRestart = false,
            HintText = "最多保留 500 视为无限。默认 100。")]
        [SettingPropertyGroup("硬木")]
        public int KeepHardwoodValue { get; set; } = 100;

        [SettingPropertyInteger("硬木买入价上限 %", 1, 200, Order = 32, RequireRestart = false,
            HintText = "补货硬木时相对平均买入价的百分比。默认 110。")]
        [SettingPropertyGroup("硬木")]
        public int HardwoodBuyThresholdValue { get; set; } = 110;

        // ---------------- 坐骑与牧群 ----------------
        [SettingPropertyBool("买入坐骑", Order = 40, RequireRestart = false,
            HintText = "按正常价格规则买入坐骑，遵守牧群上限。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public bool BuyMountsValue { get; set; } = true;

        [SettingPropertyBool("卖出坐骑", Order = 41, RequireRestart = false,
            HintText = "按正常价格规则卖出坐骑；为步兵/升级保留的马不会卖。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public bool SellMountsValue { get; set; } = true;

        [SettingPropertyBool("给步兵买马", Order = 42, RequireRestart = false,
            HintText = "买最便宜的马让每个步兵都有坐骑，获得移动速度加成。默认开启。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public bool MountTroopsValue { get; set; } = true;

        [SettingPropertyBool("给步兵买战马", Order = 43, RequireRestart = false,
            HintText = "允许上面的选项也买战马；贵族坐骑永不买。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public bool MountTroopsWarValue { get; set; } = false;

        [SettingPropertyInteger("保留战马数量", 0, 50, Order = 44, RequireRestart = false,
            HintText = "为兵种升级保留的战马数量，只留不买。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public int KeepWarMountsValue { get; set; } = 0;

        [SettingPropertyInteger("保留备用马数量", 0, 100, Order = 45, RequireRestart = false,
            HintText = "为以后招募的部队保留的备用坐骑，只留不买。默认 5。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public int KeepSpareMountsValue { get; set; } = 5;

        [SettingPropertyInteger("牧群交易上限 %", 0, 150, Order = 46, RequireRestart = false,
            HintText = "交易买牲畜最多用到牧群上限的百分比。默认 90。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public int MaxHerdTradePercentValue { get; set; } = 90;

        [SettingPropertyInteger("单类马金币上限", 0, 205000, Order = 47, RequireRestart = false,
            HintText = "某类马的总价值超过该金额就不再买。205000 视为无限。默认 75000。")]
        [SettingPropertyGroup("坐骑与牧群")]
        public int MaxHorseGoldPerTypeValue { get; set; } = 75000;

        // ---------------- 物品类别 ----------------
        [SettingPropertyBool("交易武器", Order = 50, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool BuyWeaponsValue { get; set; } = true;

        [SettingPropertyBool("卖出武器", Order = 51, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool SellWeaponsValue { get; set; } = true;

        [SettingPropertyBool("交易护甲", Order = 52, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool BuyArmorValue { get; set; } = true;

        [SettingPropertyBool("卖出护甲", Order = 53, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool SellArmorValue { get; set; } = true;

        [SettingPropertyBool("交易商品", Order = 54, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool BuyGoodsValue { get; set; } = true;

        [SettingPropertyBool("卖出商品", Order = 55, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool SellGoodsValue { get; set; } = true;

        [SettingPropertyBool("交易消耗品", Order = 56, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool BuyConsumablesValue { get; set; } = true;

        [SettingPropertyBool("卖出消耗品", Order = 57, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool SellConsumablesValue { get; set; } = true;

        [SettingPropertyBool("交易牲畜", Order = 58, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool BuyLivestockValue { get; set; } = true;

        [SettingPropertyBool("卖出牲畜", Order = 59, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool SellLivestockValue { get; set; } = true;

        // 驮马（非骑乘马）与牲畜是两类贸易品，必须分开配置。
        // 旧实现把 BuyHorses/SellHorses 直接映射到牲畜开关，导致 UI 上两个复选框互相覆盖。
        [SettingPropertyBool("交易驮马", Order = 61, RequireRestart = false,
            HintText = "买入驮马（非骑乘马）。默认关闭，避免占用队伍牲畜位。")]
        [SettingPropertyGroup("物品类别")]
        public bool BuyHorsesValue { get; set; } = false;

        [SettingPropertyBool("卖出驮马", Order = 62, RequireRestart = false,
            HintText = "允许卖出驮马。默认关闭，保留现有驮马用于运货。")]
        [SettingPropertyGroup("物品类别")]
        public bool SellHorsesValue { get; set; } = false;

        private static AutoTradeSettings _fallback;

        /// <summary>
        /// MCM 尚未初始化（或加载失败）时返回一个可写的兜底实例，
        /// 避免贸易/进城镇回调里直接解引用 Instance 造成 NRE。
        /// </summary>
        public static AutoTradeSettings SafeInstance
        {
            get
            {
                try
                {
                    AutoTradeSettings current = Instance;
                    if (current != null) { return current; }
                }
                catch
                {
                    // MCM 未初始化时 Instance 可能抛异常，直接走兜底。
                }
                return _fallback ?? (_fallback = new AutoTradeSettings());
            }
        }

        [SettingPropertyBool("卖出木炭与锭", Order = 63, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool SellSmithingValue { get; set; } = true;

        [SettingPropertyBool("保留可熔炼武器", Order = 64, RequireRestart = false)]
        [SettingPropertyGroup("物品类别")]
        public bool KeepSmeltingValue { get; set; } = true;

        [SettingPropertyInteger("卖出武器护甲品阶", 0, 10, Order = 65, RequireRestart = false,
            HintText = "该品阶及以下的武器护甲自动卖。默认 2。")]
        [SettingPropertyGroup("物品类别")]
        public int WeaponsArmorTierValue { get; set; } = 2;

        // ---------------- 港口 ----------------
        [SettingPropertyBool("港口同时卖另一个库存", Order = 70, RequireRestart = false,
            HintText = "港口交易时先卖掉另一个库存（背包或货舱）的物品。")]
        [SettingPropertyGroup("港口")]
        public bool SellFromBothRostersValue { get; set; } = true;

        [SettingPropertyInteger("货舱可用空间 %", 0, 150, Order = 71, RequireRestart = false)]
        [SettingPropertyGroup("港口")]
        public int PortUseInventorySpaceValue { get; set; } = 100;

        [SettingPropertyInteger("货舱同类占比上限 %", 0, 100, Order = 72, RequireRestart = false)]
        [SettingPropertyGroup("港口")]
        public int PortMaxCapacityValue { get; set; } = 30;

        [SettingPropertyInteger("货舱同类数量上限", 0, 1010, Order = 73, RequireRestart = false,
            HintText = "1010 视为无限。")]
        [SettingPropertyGroup("港口")]
        public int PortMaxItemCountValue { get; set; } = 300;

        [SettingPropertyInteger("货舱最低每10重量利润", 0, 1000, Order = 74, RequireRestart = false)]
        [SettingPropertyGroup("港口")]
        public int PortMinBuyProfitValue { get; set; } = 40;

        // ---------------- 补充优化（默认关闭）----------------
        [SettingPropertyBool("避开敌对城镇", Order = 80, RequireRestart = false,
            HintText = "交易时不与敌对势力城镇交易，平均价样本也排除敌对城镇。")]
        [SettingPropertyGroup("补充优化")]
        public bool AvoidEnemyTowns { get; set; } = true;

        [SettingPropertyBool("按关系过滤交易", Order = 81, RequireRestart = false,
            HintText = "只与关系值不低于下限的势力城镇交易。")]
        [SettingPropertyGroup("补充优化")]
        public bool FilterByRelation { get; set; } = false;

        [SettingPropertyInteger("最低关系值", -100, 100, Order = 82, RequireRestart = false,
            HintText = "关系低于该值的城镇不交易；仅在「按关系过滤交易」开启时生效。")]
        [SettingPropertyGroup("补充优化")]
        public int MinRelationValue { get; set; } = -20;

        [SettingPropertyBool("按工坊原料买货", Order = 83, RequireRestart = false,
            HintText = "在城镇交易时，优先买入当地工坊需要的原料，绕过最低利润阈值。")]
        [SettingPropertyGroup("补充优化")]
        public bool BuyWorkshopInputs { get; set; } = false;

        [SettingPropertyBool("全自动：免点菜单", Order = 84, RequireRestart = false,
            HintText = "进入城镇/港口时自动执行交易，但仍需点 Done 确认。建议先熟悉原版流程再开启。")]
        [SettingPropertyGroup("补充优化")]
        public bool AutoTriggerOnEnter { get; set; } = false;

        [SettingPropertyBool("全自动：自动结算", Order = 85, RequireRestart = false,
            HintText = "实验性：连 Done 都自动，无确认、无 Cancel 回滚。需先通过后台结算验证。")]
        [SettingPropertyGroup("补充优化")]
        public bool AutoCompleteTrade { get; set; } = false;

        [SettingPropertyBool("每日定时自动交易", Order = 86, RequireRestart = false,
            HintText = "每天游戏时间自动执行一次；需要自动结算支持。")]
        [SettingPropertyGroup("补充优化")]
        public bool AutoTradeDaily { get; set; } = false;

        [SettingPropertyBool("给自己的商队补给", Order = 87, RequireRestart = false,
            HintText = "在城镇时给玩家自己的商队补食物和所需货物。")]
        [SettingPropertyGroup("补充优化")]
        public bool SupplyOwnCaravans { get; set; } = false;

        // ---------------- 其他 ----------------
        [SettingPropertyBool("交易明细显示到信息栏", Order = 90, RequireRestart = false,
            HintText = "每次自动交易后在信息栏显示买了什么、各花多少钱、卖了什么、净收支。")]
        [SettingPropertyGroup("其他")]
        public bool ShowTradeSummary { get; set; } = true;

        [SettingPropertyBool("调试日志", Order = 91, RequireRestart = false,
            HintText = "输出详细交易日志到 Configs/ModLogs；会显著拖慢自动交易。")]
        [SettingPropertyGroup("其他")]
        public bool DebugMode { get; set; } = false;
    }
}
