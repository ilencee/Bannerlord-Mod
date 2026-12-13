using System;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using MCM.Common;
using TaleWorlds.Library;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;

namespace TownComprehensiveServices.Settings
{
    /// <summary>
    /// 城镇综合服务 Mod 的 MCM 配置。
    ///
    /// 关于 AttributeGlobalSettings 与 AttributePerSaveSettings 的区别（MCM v5，含 5.13.1）：
    /// - AttributeGlobalSettings&lt;T&gt;：全局设置，所有角色/所有存档共享，配置文件在 Configs 目录，不随存档走。
    /// - AttributePerSaveSettings&lt;T&gt;：每个存档独立一份，数据写入存档文件。
    /// 本 Mod 用 AttributeGlobalSettings，通过 TownComprehensiveServicesSettings.Instance 访问。
    ///
    /// v2 特性（SettingPropertyBool / Integer / FloatingInteger / Group）
    /// 需要 using MCM.Abstractions.Attributes.v2。
    /// </summary>
    public class TownComprehensiveServicesSettings : AttributeGlobalSettings<TownComprehensiveServicesSettings>
    {
        public override string Id { get { return "TownComprehensiveServices_v1"; } }
        public override string DisplayName { get { return "城镇综合服务"; } }
        public override string FolderName { get { return "TownComprehensiveServices"; } }
        public override string FormatType { get { return "xml"; } }

        // -------------------------------------------------------------------
        // 功能开关分组
        // -------------------------------------------------------------------

        [SettingPropertyBool("启用银行", Order = 0, RequireRestart = false, HintText = "存款/取款（可输入任意面额）、余额查询与每日计息。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableBank { get; set; } = true;

        [SettingPropertyBool("启用交易增强", Order = 1, RequireRestart = false, HintText = "开启原版物品栏交易的售卖倍率与捐赠功能（对所有可交易物品生效）。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableGranary { get; set; } = true;

        [SettingPropertyBool("启用捐赠体系", Order = 6, RequireRestart = false, HintText = "开启物资/部队/俘虏三类捐赠，可自选关系/繁荣/影响力/部队经验回报。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableDonation { get; set; } = true;

        [SettingPropertyBool("启用诊所", Order = 2, RequireRestart = false, HintText = "开启战地诊所：瞬间治疗主角、同伴与伤兵。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableClinic { get; set; } = true;

        [SettingPropertyBool("启用boss直聘", Order = 3, RequireRestart = false, HintText = "开启当地情报与全大陆人才招募。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnablePigeon { get; set; } = true;

        [SettingPropertyBool("启用工坊战时保护", Order = 4, RequireRestart = false, HintText = "开启工坊战时保护；具体模式见“工坊保护”分组。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableWorkshopProtection { get; set; } = true;

        [SettingPropertyBool("启用任务面板", Order = 5, RequireRestart = false, HintText = "开启附近委托汇总与直接接取。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableTaskBoard { get; set; } = true;

        [SettingPropertyBool("启用部队经验池", Order = 8, RequireRestart = false,
            HintText = "全队共享经验：士兵获得的经验进入公共池，任何士兵升级都从池中扣除。关闭后完全走原版按兵种累计，池数据保留不清空。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableExperiencePool { get; set; } = true;

        // -------------------------------------------------------------------
        // 银行分组
        // -------------------------------------------------------------------

        [SettingPropertyFloatingInteger("银行基准日利率", 0f, 0.1f, Order = 10, RequireRestart = false, HintText = "每日基准利率，默认 0.005（0.5%）。实际利率随全境城镇繁荣/忠诚浮动，本值是锚点。")]
        [SettingPropertyGroup("银行")]
        public float BankInterestRate { get; set; } = 0.005f;

        [SettingPropertyBool("利率随经济浮动", Order = 11, RequireRestart = false, HintText = "开启后：繁荣/忠诚高则利率低于基准，动荡则高于基准。关闭则固定用基准利率。")]
        [SettingPropertyGroup("银行·贷款")]
        public bool BankDynamicInterest { get; set; } = true;

        // ---- 贷款 ----
        [SettingPropertyInteger("贷款固定上限", 0, 1000000, Order = 12, RequireRestart = false, HintText = "单笔贷款绝对上限（第纳尔）。实际额度 = min(本值, 净资产×资产比例)。默认 50000。")]
        [SettingPropertyGroup("银行·贷款")]
        public int LoanMaxAmount { get; set; } = 50000;

        [SettingPropertyFloatingInteger("贷款资产比例", 0f, 5f, Order = 13, RequireRestart = false, HintText = "可贷额度 = 净资产 × 本比例。净资产=现金+存款-未偿本金。默认 2.0。")]
        [SettingPropertyGroup("银行·贷款")]
        public float LoanAssetRatio { get; set; } = 2f;

        [SettingPropertyFloatingInteger("贷款利息倍率", 0f, 10f, Order = 14, RequireRestart = false, HintText = "实际每期利率 = 该期基础利率 × 本倍率。默认 1.0。")]
        [SettingPropertyGroup("银行·贷款")]
        public float LoanInterestMultiplier { get; set; } = 1f;

        [SettingPropertyFloatingInteger("3期每期利率", 0f, 0.5f, Order = 15, RequireRestart = false, HintText = "3 期贷款的每期基础利率，默认 0.01（1%）。")]
        [SettingPropertyGroup("银行·贷款")]
        public float LoanRate3 { get; set; } = 0.01f;

        [SettingPropertyFloatingInteger("6期每期利率", 0f, 0.5f, Order = 16, RequireRestart = false, HintText = "6 期贷款的每期基础利率，默认 0.015（1.5%）。")]
        [SettingPropertyGroup("银行·贷款")]
        public float LoanRate6 { get; set; } = 0.015f;

        [SettingPropertyFloatingInteger("12期每期利率", 0f, 0.5f, Order = 17, RequireRestart = false, HintText = "12 期贷款的每期基础利率，默认 0.02（2%）。")]
        [SettingPropertyGroup("银行·贷款")]
        public float LoanRate12 { get; set; } = 0.02f;

        [SettingPropertyInteger("每期间隔天数", 1, 60, Order = 18, RequireRestart = false, HintText = "相邻两个还款日相隔的游戏天数，默认 7。")]
        [SettingPropertyGroup("银行·贷款")]
        public int LoanPeriodDays { get; set; } = 7;

        [SettingPropertyFloatingInteger("逾期罚息日利率", 0f, 0.5f, Order = 19, RequireRestart = false, HintText = "逾期本金每日累加的罚息比例，默认 0.005（0.5%/天）。")]
        [SettingPropertyGroup("银行·贷款")]
        public float LoanLateFeeDailyRate { get; set; } = 0.005f;

        [SettingPropertyInteger("逾期扣声望", 0, 100, Order = 20, RequireRestart = false, HintText = "每次逾期扣除的家族声望，默认 1。")]
        [SettingPropertyGroup("银行·贷款")]
        public int LoanLateRenownPenalty { get; set; } = 1;

        // ---- 逾期讨债匪徒（v0.7.1）----
        [SettingPropertyBool("逾期讨债匪徒", Order = 21, RequireRestart = false,
            HintText = "贷款逾期满 7 天后，在玩家附近生成一支匪徒讨债队（会主动攻击）。默认开启。结清贷款后已生成的队伍不会消失，只是不再新增。")]
        [SettingPropertyGroup("银行·贷款")]
        public bool LoanDebtCollectorEnabled { get; set; } = true;

        [SettingPropertyInteger("讨债队人数倍数", 1, 20, Order = 22, RequireRestart = false,
            HintText = "讨债队人数 = 当前玩家队伍总人数 × 本倍数（整数倍，至少 1）。例如玩家 20 人、倍数 1 → 20 人讨债队。默认 1。")]
        [SettingPropertyGroup("银行·贷款")]
        public int LoanDebtCollectorSizeMultiplier { get; set; } = 1;

        // -------------------------------------------------------------------
        // 粮仓分组
        // -------------------------------------------------------------------

        // ---- 交易增强：按原版物品栏 6 类中的 5 个实际品类设倍率（All 不设）；默认 1.0 = 完全原版 ----
        [SettingPropertyFloatingInteger("盔甲售卖倍率", 0.1f, 5f, Order = 20, RequireRestart = false, HintText = "盔甲类：售卖金币 = 原版报价 × 本倍率。1.0=原版。")]
        [SettingPropertyGroup("交易增强")]
        public float SellMultArmors { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("武器售卖倍率", 0.1f, 5f, Order = 21, RequireRestart = false, HintText = "武器类：售卖金币 = 原版报价 × 本倍率。1.0=原版。")]
        [SettingPropertyGroup("交易增强")]
        public float SellMultWeapon { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("盾牌售卖倍率", 0.1f, 5f, Order = 22, RequireRestart = false, HintText = "盾牌类：售卖金币 = 原版报价 × 本倍率。1.0=原版。")]
        [SettingPropertyGroup("交易增强")]
        public float SellMultShield { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("马匹售卖倍率", 0.1f, 5f, Order = 23, RequireRestart = false, HintText = "马匹类：售卖金币 = 原版报价 × 本倍率。1.0=原版。")]
        [SettingPropertyGroup("交易增强")]
        public float SellMultHorse { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("货物售卖倍率", 0.1f, 5f, Order = 24, RequireRestart = false, HintText = "货物类（含谷物/食物/原料）：售卖金币 = 原版报价 × 本倍率。1.0=原版。")]
        [SettingPropertyGroup("交易增强")]
        public float SellMultGoods { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("捐赠声望倍率", 0f, 2f, Order = 25, RequireRestart = false, HintText = "捐赠声望 = 物品基准价 × 数量 × 本倍率。默认 0.1。")]
        [SettingPropertyGroup("交易增强")]
        public float DonateRenownMultiplier { get; set; } = 0.1f;

        // 兼容旧配置读取：保留旧属性名但不再有独立 SettingProperty，映射至货物倍率
        public float GranarySellMultiplier { get { return SellMultGoods; } set { SellMultGoods = value; } }
        public float GranaryDonateRenownMultiplier { get { return DonateRenownMultiplier; } set { DonateRenownMultiplier = value; } }

        // -------------------------------------------------------------------
        // 诊所分组
        // -------------------------------------------------------------------

        [SettingPropertyFloatingInteger("每点生命收费", 0f, 50f, Order = 30, RequireRestart = false, HintText = "每缺失 1 点生命或每名伤兵收费，默认 2 第纳尔。")]
        [SettingPropertyGroup("诊所")]
        public float ClinicFeePerHitPoint { get; set; } = 2f;

        [SettingPropertyFloatingInteger("医术每级折扣", 0f, 0.05f, Order = 31, RequireRestart = false, HintText = "玩家医术每高 1 级，治疗费减少的比例；累计最多减免 50%。")]
        [SettingPropertyGroup("诊所")]
        public float ClinicSkillDiscountPerLevel { get; set; } = 0.01f;

        [SettingPropertyBool("可治疗伤兵", Order = 32, RequireRestart = false, HintText = "关闭后“治疗队伍全体人员”只治疗英雄，不治愈伤兵。")]
        [SettingPropertyGroup("诊所")]
        public bool ClinicTreatTroops { get; set; } = true;

        // -------------------------------------------------------------------
        // boss直聘分组
        // -------------------------------------------------------------------

        // v0.7.1：招募费用 / 赶路时间 / 额外同伴上限已删除。
        // boss直聘现在只走原版流浪者对话：价格、同伴上限、入队时机全部由原版决定。

        // -------------------------------------------------------------------
        // 工坊保护分组
        // -------------------------------------------------------------------

        [SettingPropertyInteger("保护模式", 0, 2, Order = 50, RequireRestart = false, HintText = "0=关闭；1=硬保护（阻止战争易主，收维持费）；2=软保护（停业但所有权冻结）。默认 0。")]
        [SettingPropertyGroup("工坊保护")]
        public int WorkshopProtectionMode { get; set; } = 0;

        [SettingPropertyInteger("硬保护每日维持费", 0, 10000, Order = 51, RequireRestart = false, HintText = "硬保护模式下每个玩家工坊每日扣除的维持费；金币不足时当天免费顺延，模式不变。默认 100。")]
        [SettingPropertyGroup("工坊保护")]
        public int WorkshopProtectionDailyCost { get; set; } = 100;

        // -------------------------------------------------------------------
        // 任务面板分组
        // -------------------------------------------------------------------

        [SettingPropertyDropdown("委托范围", Order = 60, RequireRestart = false,
            HintText = "筛选任务面板里出现哪些定居点的委托：全部 / 同王国 / 非敌对（含中立盟友）/ 仅城镇 / 仅村庄。距离只用于排序，不再做硬门槛。")]
        [SettingPropertyGroup("任务面板")]
        public Dropdown<string> TaskBoardScope { get; set; } = new Dropdown<string>(
            new[] { "全部", "同王国", "非敌对", "仅城镇", "仅村庄" }, 0);

        [SettingPropertyInteger("每类最多显示委托数", 4, 30, Order = 61, RequireRestart = false,
            HintText = "四个类型页签（剿灭强盗/护送商队/寻回货物/家族世仇）各自最多显示多少条，默认 12。注意是按类计数，不是总数。")]
        [SettingPropertyGroup("任务面板")]
        public int TaskBoardPerCategoryLimit { get; set; } = 12;

        [SettingPropertyFloatingInteger("任务奖励倍率", 0.1f, 10f, Order = 62, RequireRestart = false,
            HintText = "仅对从任务面板交谈接取的委托生效：金币、声望、影响力、物品数量等正向奖励乘本倍率；关系惩罚与士兵经验不乘。0.5=只拿一半，1.0=原版。")]
        [SettingPropertyGroup("任务面板")]
        public float TaskRewardMultiplier { get; set; } = 1f;

        // -------------------------------------------------------------------
        // 捐赠体系（物资/部队/俘虏 × 四项回报）
        // -------------------------------------------------------------------

        [SettingPropertyInteger("交易捐赠回报类型", 0, 4, Order = 68, RequireRestart = false,
            HintText = "交易界面捐赠物品时的主要回报：0=城镇所有人好感、1=城镇繁荣、2=家族影响力、3=部队经验、4=均衡（四项混合）。默认 0。")]
        [SettingPropertyGroup("捐赠体系")]
        public int TradeDonationRewardType { get; set; } = 0;

        [SettingPropertyFloatingInteger("交易捐赠回报数量倍率", 0f, 10f, Order = 69, RequireRestart = false,
            HintText = "交易捐赠的回报数量倍率：在选定回报类型的基础数值上再乘本系数。默认 1.0。")]
        [SettingPropertyGroup("捐赠体系")]
        public float TradeDonationRewardCount { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("捐赠关系倍率", 0f, 10f, Order = 70, RequireRestart = false, HintText = "要人/城镇关系回报 = 捐赠价值 × 本倍率 × 玩家设定比例。")]
        [SettingPropertyGroup("捐赠体系")]
        public float DonateRelationMult { get; set; } = 0.012f;

        [SettingPropertyFloatingInteger("捐赠繁荣倍率", 0f, 10f, Order = 71, RequireRestart = false, HintText = "城镇繁荣回报 = 捐赠价值 × 本倍率 × 玩家设定比例。")]
        [SettingPropertyGroup("捐赠体系")]
        public float DonateProsperityMult { get; set; } = 0.01f;

        [SettingPropertyFloatingInteger("捐赠影响力倍率", 0f, 10f, Order = 72, RequireRestart = false, HintText = "家族影响力回报 = 捐赠价值 × 本倍率 × 玩家设定比例。")]
        [SettingPropertyGroup("捐赠体系")]
        public float DonateInfluenceMult { get; set; } = 0.01f;

        [SettingPropertyFloatingInteger("捐赠经验倍率", 0f, 10f, Order = 73, RequireRestart = false, HintText = "部队经验回报 = 捐赠价值 × 本倍率 × 玩家设定比例。")]
        [SettingPropertyGroup("捐赠体系")]
        public float DonateXpMult { get; set; } = 0.5f;

        [SettingPropertyInteger("要人关系上限", 0, 100, Order = 74, RequireRestart = false, HintText = "捐赠可提升的要人关系上限，默认 50（社区范式）。")]
        [SettingPropertyGroup("捐赠体系")]
        public int DonateRelationCap { get; set; } = 50;

        [SettingPropertyInteger("俘虏基础单价", 0, 10000, Order = 75, RequireRestart = false, HintText = "捐赠俘虏时每个俘虏的估算价值（第纳尔），默认 100。")]
        [SettingPropertyGroup("捐赠体系")]
        public int DonatePrisonerBaseValue { get; set; } = 100;

        // v0.7.1：「部队训练」整组已删除（服务类、训练费倍率、跨级惩罚、
        // 两个从未实现的“强制升级”设置）。部队变强只走经验池 + 原版升级链。

        // -------------------------------------------------------------------
        // 经验池
        // -------------------------------------------------------------------

        [SettingPropertyInteger("经验池上限", 0, 999999, Order = 100, RequireRestart = false,
            HintText = "经验池能囤积的上限（点数）。0 = 不限制。默认 100000，约够把一支满编队从 1 级推到 6 级。调低后按新上限夹取，已超出的部分在下次入池时丢弃。")]
        [SettingPropertyGroup("经验池")]
        public int ExperiencePoolMax { get; set; } = 100000;

        [SettingPropertyFloatingInteger("阵亡扣回系数", 0f, 1f, Order = 101, RequireRestart = false,
            HintText = "战斗阵亡时按「减员人数 × 该兵种升级经验成本 × 本系数」从池中扣回。默认 0 = 死兵不损失经验。实测 0.5 时一场败仗会扣掉数场胜仗的收益，建议保持 0 或 0.1。主动解散/卖兵/送人不扣。")]
        [SettingPropertyGroup("经验池")]
        public float PoolDeathPenaltyRatio { get; set; } = 0f;

        // -------------------------------------------------------------------
        // 调试
        // -------------------------------------------------------------------

        [SettingPropertyBool("详细日志（调试）", Order = 90, RequireRestart = false,
            HintText = "开启后记录每个物品成交、每次判定跳过原因、UI 可见性翻转等明细。日志在 文档\\Mount and Blade II Bannerlord\\Configs\\ModLogs\\TownComprehensiveServices.log。默认关闭；排障时再开启，改完立即生效。")]
        [SettingPropertyGroup("调试")]
        public bool EnableVerboseLog { get; set; } = false;

        [SettingPropertyBool("显示可汇总经验", Order = 91, RequireRestart = false,
            HintText = "在部队界面顶部显示全队士兵原生经验的汇总与「可升 N 名」。关闭只是不显示，不影响经验本身。")]
        [SettingPropertyGroup("调试")]
        public bool ShowExperiencePool { get; set; } = true;

        [SettingPropertyBool("启用经验池调试命令", Order = 92, RequireRestart = false,
            HintText = "开启后可在游戏开发者控制台使用：TownComprehensiveServices.pool_show / TownComprehensiveServices.pool_add 5000 / TownComprehensiveServices.pool_clear。默认关闭，避免正式存档误操作。")]
        [SettingPropertyGroup("调试")]
        public bool EnablePoolDebugCommands { get; set; } = false;

        // -------------------------------------------------------------------
        // 调试：直接在 MCM 里设池（v0.7.0）
        // 这个数值本身只是「待应用的输入」，不会在载入设置时自动生效；
        // 只有点下面的按钮才会真正写进池，避免每次启动游戏都把存档里的池覆盖掉。
        // -------------------------------------------------------------------

        [SettingPropertyInteger("调试用可汇总经验", 0, 999999, "0 点", Order = 93, RequireRestart = false,
            HintText = "想让全队士兵经验汇总变成多少就填多少（会按「经验池上限」截断）。填完点下面的按钮。仅调试用，别在正式存档乱点。")]
        [SettingPropertyGroup("调试")]
        public int DebugPoolValue { get; set; } = 10000;

        [SettingPropertyButton("应用可汇总经验", Content = "点击设置", Order = 94, RequireRestart = false,
            HintText = "清空当前士兵经验并把上方数值分配到士兵身上。不打仗也能立刻测升级。")]
        [SettingPropertyGroup("调试")]
        public Action ApplyDebugPoolValue { get; set; } = () => ApplyDebugPoolValueImpl();

        private static void ApplyDebugPoolValueImpl()
        {
            try
            {
                TownComprehensiveServicesSettings s = Instance;
                if (s == null)
                {
                    ModLogger.Warn("[经验池] MCM 调试设池失败：设置实例为空");
                    return;
                }

                if (ExperiencePoolBehavior.Instance == null)
                {
                    InformationManager.DisplayMessage(new InformationMessage("请先进入战役，再设置经验池"));
                    ModLogger.Warn("[经验池] MCM 调试设池失败：尚未进入战役（Behavior 未创建）");
                    return;
                }

                int after = ExperiencePoolBehavior.SetTo(s.DebugPoolValue);
                InformationManager.DisplayMessage(new InformationMessage(
                    "经验池已设为 " + after.ToString("N0") + " 点（调试）"));
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] MCM 调试设池异常", e);
            }
        }
    }
}
