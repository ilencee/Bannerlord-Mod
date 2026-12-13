using System;
using Bannerlord.UIExtenderEx;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using PartyExperiencePool.Behaviors;
using PartyExperiencePool.Core;
using PartyExperiencePool.Patches;

namespace PartyExperiencePool
{
    /// <summary>
    /// 部队经验池 Mod 入口。
    /// 从 TownComprehensiveServices 拆出，只保留经验池所需的初始化：
    /// - Harmony 补丁靠 [HarmonyPatch] 特性自动应用（无显式 PatchAll）。
    /// - UIExtenderEx 注册本程序集的 [ViewModelMixin]/[PrefabExtension]（部队界面顶部条/消耗行）。
    /// - 注册 ExperiencePoolBehavior（存档 + 阵亡经验处理）。
    /// </summary>
    public class MySubModule : MBSubModuleBase
    {
        private UIExtender _uiExtender;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            ModLogger.SessionStart(ModLogger.Version);
            ModLogger.Log("OnSubModuleLoad 开始");

            try
            {
                _uiExtender = UIExtender.Create("PartyExperiencePool");
                _uiExtender.Register(typeof(MySubModule).Assembly);
                _uiExtender.Enable();
                ModLogger.Log("UIExtenderEx 已注册（部队界面经验汇总条）");
            }
            catch (Exception e)
            {
                ModLogger.Error("UIExtenderEx 注册失败（经验汇总条将不显示）", e);
            }

            DumpSettingsSnapshot();
            ModLogger.Log("OnSubModuleLoad 结束");
        }

        private static void DumpSettingsSnapshot()
        {
            try
            {
                var s = PartyExperiencePool.Settings.PartyExperiencePoolSettings.Instance;
                if (s == null)
                {
                    ModLogger.Warn("MCM 设置实例为空（可能 MCM 尚未初始化），暂用默认值");
                    return;
                }
                ModLogger.Log("设置快照：启用=" + s.EnableExperiencePool
                    + " 上限=" + s.ExperiencePoolMax
                    + " 调度策略=" + s.XpContributionStrategy
                    + " 阵亡模式=" + s.DeathXpMode
                    + " 扣回系数=" + s.PoolDeathPenaltyRatio
                    + " 显示=" + s.ShowExperiencePool
                    + " 详细日志=" + s.EnableVerboseLog);
            }
            catch (Exception e)
            {
                ModLogger.Warn("设置快照读取失败", e);
            }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            if (!(game.GameType is Campaign)) { return; }

            // 进新战役/读档前复位经验池运行态，避免上一份存档的临时标志串到新档。
            try
            {
                ExperiencePoolRuntime.ResetAll();
                ModLogger.Log("跨存档经验池运行态已清空");
            }
            catch (Exception e)
            {
                ModLogger.Warn("清理经验池运行态失败", e);
            }

            CampaignGameStarter campaignStarter = gameStarterObject as CampaignGameStarter;
            if (campaignStarter == null)
            {
                ModLogger.Warn("gameStarterObject 不是 CampaignGameStarter，跳过 Behavior 注册");
                return;
            }

            try
            {
                campaignStarter.AddBehavior(new ExperiencePoolBehavior());
                ModLogger.Log("ExperiencePoolBehavior 已注册");
            }
            catch (Exception e)
            {
                ModLogger.Error("ExperiencePoolBehavior 注册失败", e);
            }
        }
    }
}
