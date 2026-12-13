using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Core
{
    /// <summary>
    /// 经验池调试命令（开发期免打仗攒经验）。
    ///
    /// 用法（游戏内开发者控制台）：
    ///   TownComprehensiveServices.pool_show            查看当前余额 / 上限 / 开关
    ///   TownComprehensiveServices.pool_add 5000        加 5000（受上限约束，返回实际增加量）
    ///   TownComprehensiveServices.pool_clear           清零
    ///
    /// 前提：
    /// 1. MCM → 调试 → 「启用经验池调试命令」打开（默认关，避免正式档误操作）；
    /// 2. 游戏已开启开发者控制台。
    ///
    /// 命名方式说明：Bannerlord 的 `CommandLineArgumentFunction` 是
    /// (函数名, 分组名)，调用写作 `分组名.函数名`。这里分组名固定 "TownComprehensiveServices"，
    /// 与内置 `campaign.xxx` 同一形态，避免多点号解析歧义。
    /// </summary>
    public static class ExperiencePoolCommands
    {
        private static bool DebugEnabled
        {
            get
            {
                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                return s != null && s.EnablePoolDebugCommands;
            }
        }

        private static string CapText
        {
            get
            {
                int cap = ExperiencePoolBehavior.Cap;
                return cap == int.MaxValue ? "不限" : cap.ToString();
            }
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("pool_show", "TownComprehensiveServices")]
        public static string Show(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }
            return "经验池：" + ExperiencePoolBehavior.CurrentXp + " / " + CapText
                + "（总开关=" + (ExperiencePoolBehavior.IsEnabled ? "开" : "关") + "）";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("pool_add", "TownComprehensiveServices")]
        public static string Add(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }
            if (args == null || args.Count == 0)
            {
                return "用法：TownComprehensiveServices.pool_add <正整数>，例如 TownComprehensiveServices.pool_add 5000";
            }

            int value;
            if (!int.TryParse(args[0], out value) || value <= 0)
            {
                return "数值无效，需要正整数：" + args[0];
            }

            int added = ExperiencePoolBehavior.Add(value);
            return "经验池 +" + added + "（请求 " + value + "），当前 " + ExperiencePoolBehavior.CurrentXp + " / " + CapText;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("pool_clear", "TownComprehensiveServices")]
        public static string Clear(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }
            ExperiencePoolBehavior.Clear();
            return "可汇总经验已清零（士兵原生经验已清，包括旧池余数）";
        }

        /// <summary>
        /// 卸载检查：经验已经留在士兵身上，不再需要在卸载前清零。
        /// 本命令只做一次状态汇报，避免误删玩家经验。
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("pool_uninstall", "TownComprehensiveServices")]
        public static string Uninstall(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }

            int xp = ExperiencePoolBehavior.CurrentXp;
            int legacy = ExperiencePoolBehavior.LegacyUnrealizedXp;
            return "可汇总经验 " + xp + " 已全部保存在士兵身上；未迁移旧池余数="
                + legacy + "。直接存档并退出游戏即可安全移除 Mod。";
        }

        /// <summary>调试开关、战役、Behavior 实例三者都要就绪。</summary>
        private static bool Ready()
        {
            return DebugEnabled && ExperiencePoolBehavior.Instance != null && Campaign.Current != null;
        }

        private static string NotReadyText()
        {
            if (!DebugEnabled)
            {
                return "调试命令未启用：MCM → 调试 → 启用经验池调试命令（需先进战役）";
            }
            if (Campaign.Current == null)
            {
                return "当前不在战役中，命令不可用";
            }
            return "经验池 Behavior 未初始化（可能未进战役或注册失败，见 TownComprehensiveServices.log）";
        }
    }
}
