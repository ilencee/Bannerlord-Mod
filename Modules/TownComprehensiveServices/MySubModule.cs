using System;
using System.Diagnostics;
using Bannerlord.UIExtenderEx;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Menus;
using TownComprehensiveServices.Patches;
using TownComprehensiveServices.UI;

namespace TownComprehensiveServices
{
    /// <summary>
    /// Mod 入口。使用官方 MBSubModuleBase 模板。
    /// v0.2 引入 Harmony 补丁（仅工坊战时保护），在 OnSubModuleLoad 中应用一次。
    /// </summary>
    public class MySubModule : MBSubModuleBase
    {
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            ModLogger.SessionStart(ModLogger.Version);
            ModLogger.Log("OnSubModuleLoad 开始");

            // 注册服务实例（单例式注册表）。菜单与存档行为都依赖它。
            try
            {
                ServiceRegistry.Initialize();
                ModLogger.Log("服务注册表初始化完成，服务数=" + ServiceRegistry.Services.Count);
            }
            catch (Exception e)
            {
                ModLogger.Error("服务注册表初始化失败", e);
            }

            // 环境快照：排查时第一眼要能看到"开关到底是什么值"
            DumpSettingsSnapshot();

            // v0.2：应用工坊保护补丁。幂等，失败不会导致 Mod 崩溃。
            WorkshopProtectionPatches.ApplyPatches();
            ModLogger.Log("OnSubModuleLoad 结束");
        }

        /// <summary>把所有功能开关与交易/捐赠关键参数打进日志，避免"先问用户设置是什么"。</summary>
        private static void DumpSettingsSnapshot()
        {
            try
            {
                var s = TownComprehensiveServices.Settings.TownComprehensiveServicesSettings.Instance;
                if (s == null)
                {
                    ModLogger.Warn("MCM 设置实例为空（可能 MCM 尚未初始化），日志开关暂用默认值 true");
                    return;
                }
                ModLogger.Log("设置快照：银行=" + s.EnableBank + " 交易=" + s.EnableGranary
                    + " 捐赠=" + s.EnableDonation + " 诊所=" + s.EnableClinic
                    + " 招募=" + s.EnablePigeon + " 工坊保护=" + s.EnableWorkshopProtection + "(" + s.WorkshopProtectionMode + ")"
                    + " 任务面板=" + s.EnableTaskBoard
                    + " 详细日志=" + s.EnableVerboseLog);
                ModLogger.Verbose("交易参数：倍率 武器=" + s.SellMultWeapon + " 甲=" + s.SellMultArmors
                    + " 盾=" + s.SellMultShield + " 马=" + s.SellMultHorse + " 货物=" + s.SellMultGoods
                    + " | 捐赠回报类型=" + s.TradeDonationRewardType
                    + " 回报倍率=" + s.TradeDonationRewardCount
                    + " 关系=" + s.DonateRelationMult + " 繁荣=" + s.DonateProsperityMult
                    + " 影响力=" + s.DonateInfluenceMult + " 经验=" + s.DonateXpMult
                    + " 关系上限=" + s.DonateRelationCap);
            }
            catch (Exception e)
            {
                ModLogger.Error("设置快照失败", e);
            }
        }

        // v0.4：UIExtenderEx 实例，用于注入交易增强开关（PrefabExtension + ViewModelMixin）
        private UIExtender _uiExtender;

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            ModLogger.Log("[TownComprehensiveServices] OnBeforeInitialModuleScreenSetAsRoot（MCM 设置应由框架自动扫描注册）");

            // v0.4：注册 UIExtenderEx 注入（交易增强开关）。
            // UIExtender.Register 会扫描本程序集的 [PrefabExtension]/[ViewModelMixin] 特性；
            // 注入失败（原版 prefab 结构变化）时 UIExtenderEx 只跳过，不影响原版交易。
            try
            {
                if (_uiExtender == null)
                {
                    _uiExtender = UIExtender.Create("TownComprehensiveServices");
                    _uiExtender.Register(typeof(MySubModule).Assembly);
                    _uiExtender.Enable();
                    ModLogger.Log("[TownComprehensiveServices] UIExtenderEx 已注册交易增强注入");
                }
            }
            catch (Exception e)
            {
                // 降级：UI 注入失败不影响 Mod 其余功能
                ModLogger.Log("[TownComprehensiveServices] UIExtenderEx 注册失败（交易增强开关将不显示）", e);
            }
        }

        // 金额输入面板需要每帧处理 Esc 关闭；未打开时立即返回，开销可忽略。
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            AmountInputScreen.Tick();
            RecruitWindow.Tick();
            TaskBoardWindow.Tick();
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);

            // OnSubModuleLoad 阶段类型可能尚未就绪；这里给失败过的补丁一次重试机会。
            if (!WorkshopProtectionPatches.IsPatched)
            {
                WorkshopProtectionPatches.ApplyPatches();
            }

            // 只在战役模式（Campaign）注册行为与菜单。
            // v1.5.7 中判断方式不变（v1.2.x / v1.3.x 亦如此）：game.GameType is Campaign。
            if (!(game.GameType is Campaign))
            {
                return;
            }

            ModLogger.Log("[TownComprehensiveServices] OnGameStart - Campaign");

            // v0.4.1：进入新战役/读档前清空跨存档静态缓存。
            // TaskBoardService._givers 会持有上一份存档的 Hero，
            // Hero→Clan→Campaign 引用链会把整片旧战役对象图钉在内存里无法回收。
            try
            {
                TownComprehensiveServices.Services.TaskBoardService.ClearCache();
                // 经验池运行时状态（镜像基线/抑制计数）也必须在进新战役前复位，
                // 否则上一份存档的 element 值会被当成本次新经验重复入池。
                TownComprehensiveServices.Patches.ExperiencePoolRuntime.ResetAll();
                ModLogger.Log("[TownComprehensiveServices] 跨存档静态缓存已清空（含经验池运行态）");
            }
            catch (Exception e)
            {
                ModLogger.Warn("[TownComprehensiveServices] 清理静态缓存失败", e);
            }

            CampaignGameStarter campaignStarter = gameStarterObject as CampaignGameStarter;
            if (campaignStarter == null)
            {
                ModLogger.Log("[TownComprehensiveServices] gameStarterObject 不是 CampaignGameStarter，跳过注册");
                return;
            }

            // 存档行为：承载 DataVersion、BankBalances、招募队列、治疗冷却，并驱动每日/每小时结算。
            try
            {
                campaignStarter.AddBehavior(new TownComprehensiveServicesBehavior());
                ModLogger.Log("TownComprehensiveServicesBehavior 已注册");
            }
            catch (Exception e)
            {
                ModLogger.Error("TownComprehensiveServicesBehavior 注册失败", e);
            }

            // v0.5 第 1 步：部队经验池存档行为。
            // 本步只做「存储 + 调试读写」，不 patch 任何原版升级逻辑，
            // 因此即使出问题也只影响池的数字，不影响原版升级。
            try
            {
                campaignStarter.AddBehavior(new ExperiencePoolBehavior());
                ModLogger.Log("ExperiencePoolBehavior 已注册（经验池存储层，未接入升级逻辑）");
            }
            catch (Exception e)
            {
                ModLogger.Error("ExperiencePoolBehavior 注册失败", e);
            }

            // v0.4 修复：菜单注册已移到 TownComprehensiveServicesBehavior 的 OnSessionLaunchedEvent 回调中，
            // 因为这里（OnGameStart）注册太早，原版 "town" 菜单可能尚未创建，
            // 导致选项挂到不存在的菜单上、游戏内看不到（官方论坛 + Fourberie 等成熟 Mod 范式）。
            ModLogger.Log("OnGameStart：菜单注册交由 OnSessionLaunchedEvent 处理（不在此处注册）");
        }

        public override void OnGameInitializationFinished(Game game)
        {
            base.OnGameInitializationFinished(game);
            // 诊断：此时所有原版菜单应已注册，确认城镇菜单真实 StringId
            if (game != null && game.GameType is Campaign)
            {
                CommercialStreetMenus.DumpGameMenus("OnInitFinished");
            }
        }
    }
}
