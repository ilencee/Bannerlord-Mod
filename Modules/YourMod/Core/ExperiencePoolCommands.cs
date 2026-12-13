using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using YourMod.Behaviors;
using YourMod.Settings;

namespace YourMod.Core
{
    /// <summary>
    /// 经验池调试命令（开发期免打仗攒经验）。
    ///
    /// 用法（游戏内开发者控制台）：
    ///   yourmod.pool_show            查看当前余额 / 上限 / 开关
    ///   yourmod.pool_add 5000        加 5000（受上限约束，返回实际增加量）
    ///   yourmod.pool_clear           清零
    ///
    /// 前提：
    /// 1. MCM → 调试 → 「启用经验池调试命令」打开（默认关，避免正式档误操作）；
    /// 2. 游戏已开启开发者控制台。
    ///
    /// 命名方式说明：Bannerlord 的 `CommandLineArgumentFunction` 是
    /// (函数名, 分组名)，调用写作 `分组名.函数名`。这里分组名固定 "yourmod"，
    /// 与内置 `campaign.xxx` 同一形态，避免多点号解析歧义。
    /// </summary>
    public static class ExperiencePoolCommands
    {
        private static bool DebugEnabled
        {
            get
            {
                TownServicesSettings s = TownServicesSettings.Instance;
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

        [CommandLineFunctionality.CommandLineArgumentFunction("pool_show", "yourmod")]
        public static string Show(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }
            return "经验池：" + ExperiencePoolBehavior.CurrentXp + " / " + CapText
                + "（总开关=" + (ExperiencePoolBehavior.IsEnabled ? "开" : "关") + "）";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("pool_add", "yourmod")]
        public static string Add(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }
            if (args == null || args.Count == 0)
            {
                return "用法：yourmod.pool_add <正整数>，例如 yourmod.pool_add 5000";
            }

            int value;
            if (!int.TryParse(args[0], out value) || value <= 0)
            {
                return "数值无效，需要正整数：" + args[0];
            }

            int added = ExperiencePoolBehavior.Add(value);
            return "经验池 +" + added + "（请求 " + value + "），当前 " + ExperiencePoolBehavior.CurrentXp + " / " + CapText;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("pool_clear", "yourmod")]
        public static string Clear(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }
            ExperiencePoolBehavior.Clear();
            return "经验池已清零（士兵经验本来就恒为 0，无需额外处理）";
        }

        /// <summary>
        /// 卸载前清理：池清零 + 全队经验清零。
        /// v0.6.0 起士兵经验本来就恒为 0（经验全在池里），这里做一次兜底，
        /// 确保任何残留（比如升级瞬间被打断、旧版镜像值）都不会留在存档里。
        /// </summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("pool_uninstall", "yourmod")]
        public static string Uninstall(List<string> args)
        {
            if (!Ready()) { return NotReadyText(); }

            int before = ExperiencePoolBehavior.CurrentXp;
            ExperiencePoolBehavior.Clear();
            YourMod.Patches.ExperiencePoolRuntime.ClearAllXp();

            return "清理完成：池 " + before + " -> 0，全队经验已清零。"
                + "请现在存一次档，再退出游戏并移除 Mod。";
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
            return "经验池 Behavior 未初始化（可能未进战役或注册失败，见 YourMod.log）";
        }
    }
}
