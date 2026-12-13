using System;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using TaleWorlds.Library;
using PartyExperiencePool.Behaviors;
using PartyExperiencePool.Core;

namespace PartyExperiencePool.Settings
{
    /// <summary>
    /// 部队经验池（Party Experience Pool）MCM 配置。
    ///
    /// 经验真相源是士兵原生的 TroopRosterElement.Xp；本 Mod 只做全队虚拟汇总与调度消费。
    /// 本类是从 TownComprehensiveServices 拆分出的独立设置，全局设置（所有存档共享）。
    /// </summary>
    public class PartyExperiencePoolSettings : AttributeGlobalSettings<PartyExperiencePoolSettings>
    {
        public override string Id { get { return "PartyExperiencePool_v1"; } }
        public override string DisplayName { get { return "部队经验池"; } }
        public override string FolderName { get { return "PartyExperiencePool"; } }
        public override string FormatType { get { return "xml"; } }

        // -------------------------------------------------------------------
        // 功能开关
        // -------------------------------------------------------------------

        [SettingPropertyBool("启用部队经验池", Order = 0, RequireRestart = false,
            HintText = "全队经验统一汇总显示；升级或劝降时自动从其他士兵的经验中调度扣除。关闭后完全走原版按兵种各自累计，经验本身保留不丢。")]
        [SettingPropertyGroup("功能开关")]
        public bool EnableExperiencePool { get; set; } = true;

        // -------------------------------------------------------------------
        // 经验池
        // -------------------------------------------------------------------

        [SettingPropertyInteger("经验调度上限", 0, 999999, Order = 10, RequireRestart = false,
            HintText = "单次调度允许使用的经验总量上限（点数）。0 = 不限制。此值只约束调度消费，不删改士兵已有经验。")]
        [SettingPropertyGroup("经验池")]
        public int ExperiencePoolMax { get; set; } = 100000;

        [SettingPropertyInteger("经验调度策略", 0, 2, Order = 11, RequireRestart = false,
            HintText = "升级缺经验时从哪些士兵身上抽取：0=保护可升级兵种（默认，优先抽无升级目标的兵）；1=优先抽经验最多的栈；2=平均摊薄（按人数比例分摊消耗）。")]
        [SettingPropertyGroup("经验池")]
        public int XpContributionStrategy { get; set; } = 0;

        // 阵亡经验模式：0=原版不干预  1=阵亡扣回  2=阵亡继承
        [SettingPropertyInteger("阵亡经验模式", 0, 2, Order = 12, RequireRestart = false,
            HintText = "0=原版不干预（默认）；1=阵亡扣回（按减员×升级成本×系数从存活士兵经验中扣）；2=阵亡继承（兵种整栈打光时把该栈经验抢救出来撒给存活士兵）。扣回与继承互斥。")]
        [SettingPropertyGroup("经验池")]
        public int DeathXpMode { get; set; } = 2;

        [SettingPropertyFloatingInteger("阵亡扣回系数", 0f, 1f, Order = 13, RequireRestart = false,
            HintText = "仅「阵亡扣回」模式生效：按「减员人数 × 该兵种升级经验成本 × 本系数」从存活士兵经验中扣回。默认 0。实测 0.5 时一场败仗会扣掉数场胜仗收益，建议 0 或 0.1。主动解散/卖兵/送人不扣。")]
        [SettingPropertyGroup("经验池")]
        public float PoolDeathPenaltyRatio { get; set; } = 0f;

        // -------------------------------------------------------------------
        // 调试
        // -------------------------------------------------------------------

        [SettingPropertyBool("详细日志（调试）", Order = 90, RequireRestart = false,
            HintText = "开启后记录调度、阵亡处理等明细。日志在 文档\\Mount and Blade II Bannerlord\\Configs\\ModLogs\\PartyExperiencePool.log。默认关闭，改完立即生效。")]
        [SettingPropertyGroup("调试")]
        public bool EnableVerboseLog { get; set; } = false;

        [SettingPropertyBool("显示可汇总经验", Order = 91, RequireRestart = false,
            HintText = "在部队界面顶部显示全队士兵原生经验的汇总与「可升 N 名」。关闭只是不显示，不影响经验本身。")]
        [SettingPropertyGroup("调试")]
        public bool ShowExperiencePool { get; set; } = true;

        [SettingPropertyBool("启用经验池调试命令", Order = 92, RequireRestart = false,
            HintText = "开启后可在开发者控制台使用：PartyExperiencePool.pool_show / pool_add 5000 / pool_clear。默认关闭，避免正式存档误操作。")]
        [SettingPropertyGroup("调试")]
        public bool EnablePoolDebugCommands { get; set; } = false;

        [SettingPropertyInteger("调试用可汇总经验", 0, 999999, "0 点", Order = 93, RequireRestart = false,
            HintText = "想让全队士兵经验汇总变成多少就填多少（会按「经验调度上限」截断）。填完点下面的按钮。仅调试用。")]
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
                PartyExperiencePoolSettings s = Instance;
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
