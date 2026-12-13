using TownComprehensiveServices.Core;
using System;
using System.Diagnostics;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Patches
{
    /// <summary>
    /// 工坊战时保护的 Harmony 补丁（v0.2）。
    ///
    /// 目标：玩家在“交战方城镇”的工坊，战争期间所有权不丢失（硬保护），
    /// 或停业但所有权冻结（软保护）。
    ///
    /// 实现思路：
    /// - 原版在宣战/城镇易主时通过 ChangeOwnerOfWorkshopAction.ApplyByWar 把玩家工坊转给当地领主。
    ///   硬保护：Prefix 返回 false 直接阻止这次所有权转移（统计与工坊类型都不重置）。
    /// - 软保护：允许所有权流程但冻结（同样阻止 ApplyByWar），并通过 ChangeGold Prefix 把玩家的
    ///   日收益置零（停业）。需求明确“不做额外战时利润加成”，所以只置零，不额外补贴。
    /// - 保护模式由 MCM 的 WorkshopProtectionMode 决定：0=关闭，1=硬保护，2=软保护。
    ///
    /// 兼容性：ApplyByWar 签名在 v1.2.x / v1.3.x / v1.5.7 均为
    ///   static void ApplyByWar(Workshop workshop, Hero newOwner, WorkshopType workshopType)。
    /// Harmony 使用 0Harmony.dll（由玩家安装的 Bannerlord.Harmony 提供，不打包进本 Mod）。
    /// </summary>
    public static class WorkshopProtectionPatches
    {
        private const string HarmonyId = "TownComprehensiveServices.TownComprehensiveServices.workshopprotection";

        private static Harmony _harmonyInstance;
        private static bool _patched;

        public static bool IsPatched { get { return _patched; } }

        /// <summary>
        /// 在 SubModule.OnSubModuleLoad 中调用，幂等，避免重复 Patch 导致冲突。
        /// </summary>
        public static void ApplyPatches()
        {
            if (_patched) { return; }

            try
            {
                _harmonyInstance = new Harmony(HarmonyId);
                int patchedClasses = 0;
                int failedClasses = 0;

                // 逐个补丁类应用：单个目标方法变更不会中断其它补丁注册。
                foreach (Type type in typeof(WorkshopProtectionPatches).Assembly.GetTypes())
                {
                    if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) { continue; }
                    try
                    {
                        new PatchClassProcessor(_harmonyInstance, type).Patch();
                        patchedClasses++;
                    }
                    catch (Exception e)
                    {
                        failedClasses++;
                        ModLogger.Error("[TownComprehensiveServices] Harmony 补丁类失败：" + type.FullName, e);
                    }
                }

                int patchedMethods = 0;
                foreach (var method in _harmonyInstance.GetPatchedMethods()) { patchedMethods++; }
                _patched = failedClasses == 0;
                ModLogger.Log("[TownComprehensiveServices] Harmony 补丁应用完成：类 " + patchedClasses
                    + " 成功 / " + failedClasses + " 失败，已补丁方法 " + patchedMethods
                    + (_patched ? "" : "（将在下次游戏启动时重试）"));
            }
            catch (Exception e)
            {
                // 补丁失败不应导致 Mod 整体崩溃；保留 _patched=false，OnGameStart 可再试一次。
                _patched = false;
                ModLogger.Error("[TownComprehensiveServices] Harmony 补丁初始化失败", e);
            }
        }

        // 判断某工坊是否应受保护：模式开启 + 工坊属于玩家 + 城镇所有者与玩家阵营处于战争。
        private static bool ShouldProtect(Workshop workshop)
        {
            try
            {
                if (workshop == null || workshop.Owner == null) { return false; }
                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                if (s == null || !s.EnableWorkshopProtection) { return false; }

                int mode = s.WorkshopProtectionMode;
                if (mode != 1 && mode != 2) { return false; }

                // 只保护玩家自己的工坊。
                if (!workshop.Owner.IsHumanPlayerCharacter) { return false; }

                // 仅在战争的非常状态下介入：城镇所有者阵营与玩家阵营敌对。
                Hero settlementOwner = workshop.Settlement == null ? null : workshop.Settlement.Owner;
                if (settlementOwner == null) { return false; }

                IFaction playerFaction = Hero.MainHero == null ? null : Hero.MainHero.MapFaction;
                IFaction townFaction = settlementOwner.MapFaction;
                if (playerFaction == null || townFaction == null || playerFaction == townFaction) { return false; }

                return playerFaction.IsAtWarWith(townFaction);
            }
            catch (Exception e)
            {
                ModLogger.Log("[TownComprehensiveServices] ShouldProtect 异常", e);
                return false;
            }
        }

        /// <summary>
        /// 硬/软保护共用：阻止宣战导致的工坊所有权转移。
        /// Prefix 返回 false 会完全跳过原方法，工坊统计与类型保持不变。
        /// </summary>
        [HarmonyPatch(typeof(ChangeOwnerOfWorkshopAction), "ApplyByWar")]
        public static class ApplyByWarPatch
        {
            public static bool Prefix(Workshop workshop, Hero newOwner, WorkshopType workshopType)
            {
                if (!ShouldProtect(workshop)) { return true; }

                ModLogger.Log("[TownComprehensiveServices] 已阻止工坊因战争易主："
                            + (workshop.Name == null ? workshop.Tag : workshop.Name.ToString()));
                return false;
            }
        }

        /// <summary>
        /// 软保护（模式 2）：工坊停业，所有权冻结。
        /// ApplyByWar 已被阻止，这里再把玩家每日工坊收益置零，体现“停业”。
        /// 注意：ChangeGold 也被其他系统用于工坊注资，这里只在收益为正且处于软保护时归零，
        /// 不影响玩家主动投入。硬保护（模式 1）不拦截收益，工坊照常运营。
        /// </summary>
        [HarmonyPatch(typeof(Workshop), "ChangeGold")]
        public static class ChangeGoldPatch
        {
            public static void Prefix(Workshop __instance, ref int goldChange)
            {
                if (goldChange <= 0) { return; }

                try
                {
                    TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                    if (s == null || s.WorkshopProtectionMode != 2) { return; }
                    if (!s.EnableWorkshopProtection) { return; }
                    if (!ShouldProtect(__instance)) { return; }

                    ModLogger.Log("[TownComprehensiveServices] 软保护：工坊停业，收益 " + goldChange + " 置零");
                    goldChange = 0;
                }
                catch (Exception e)
                {
                    ModLogger.Log("[TownComprehensiveServices] ChangeGoldPatch 异常", e);
                }
            }
        }
    }
}
