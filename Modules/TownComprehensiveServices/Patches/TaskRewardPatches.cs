using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Patches
{
    /// <summary>
    /// v0.7.1：任务奖励倍率重写。
    ///
    /// 旧实现只在 QuestBase.OnCompleteWithSuccess 的 Postfix 给主角补金币，
    /// 三个硬伤：① 覆盖不到替代方案/领主方案；② 声望/影响力/物品完全不碰；
    /// ③ 只处理倍率&gt;1。
    ///
    /// 新实现：在「任务面板接取」的任务完成期间打一个临时标记，
    /// 标记期内拦截原版几条集中发奖 API，把正向数值乘倍率。
    /// 委托人由 TaskBoardGiverResolver 根据原版 IssueManager 动态识别，不再写入 Mod 存档。
    ///
    /// 不乘：负数（关系惩罚等）、士兵经验（经验池已接管，避免双重记账）。
    /// ASSEMBLY_CONFIRMED（1.5.7 反编译）：
    ///   QuestBase.OnCompleteWithSuccess() / IssueBase.CompleteIssueWith*()
    ///   GiveGoldAction.ApplyBetweenCharacters(Hero, Hero, int, bool)
    ///   Clan.AddRenown(float, bool)
    ///   ChangeClanInfluenceAction.Apply(Clan, float)
    ///   ItemRoster.AddToCounts(EquipmentElement, int)
    /// </summary>
    internal static class TaskRewardRuntime
    {
        // P1-2：原来是「bool 栈 + 单个 float 倍率」。嵌套调用时
        // （QuestBase.OnCompleteWithSuccess 内部会再进 IssueBase.CompleteIssueWithQuest）
        // 内层把 _multiplier 覆盖成 1，内层 End 后外层就拿不回自己的倍率了。
        // 现在两个栈严格同进同出，倍率始终取栈顶。
        private static readonly List<bool> ActiveStack = new List<bool>();
        private static readonly List<float> MultiplierStack = new List<float>();
        private static readonly List<object> ScopeStack = new List<object>();

        internal static void Begin(object scope, Hero giver)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            bool active = s != null && s.TaskRewardMultiplier != 1f
                && TownComprehensiveServices.Services.TaskBoardGiverResolver.IsTaskBoardGiver(giver);

            ActiveStack.Add(active);
            MultiplierStack.Add(active ? s.TaskRewardMultiplier : 1f);
            ScopeStack.Add(active ? scope : null);
        }

        internal static void End()
        {
            if (ActiveStack.Count > 0) { ActiveStack.RemoveAt(ActiveStack.Count - 1); }
            if (MultiplierStack.Count > 0) { MultiplierStack.RemoveAt(MultiplierStack.Count - 1); }
            if (ScopeStack.Count > 0) { ScopeStack.RemoveAt(ScopeStack.Count - 1); }
        }

        /// <summary>
        /// 只放大“当前任务完成调用栈”里的奖励，不放大同一时间窗口内其它 Mod
        /// 或原版顺带触发的背包/金钱变动。
        /// </summary>
        private static bool IsCallerFromScope()
        {
            object scope = ScopeStack.Count > 0 ? ScopeStack[ScopeStack.Count - 1] : null;
            if (scope == null) { return true; }
            Type scopeType = scope.GetType();
            StackTrace trace = new StackTrace(2, false);
            for (int i = 0; i < trace.FrameCount; i++)
            {
                Type declaring = trace.GetFrame(i)?.GetMethod()?.DeclaringType;
                if (declaring == null) { continue; }
                if (declaring == scopeType || declaring.IsAssignableFrom(scopeType) || scopeType.IsAssignableFrom(declaring))
                { return true; }
            }
            return false;
        }

        private static bool IsActive
        {
            get { return ActiveStack.Count > 0 && ActiveStack[ActiveStack.Count - 1]; }
        }

        /// <summary>当前生效倍率 = 栈顶（与 IsActive 同源，不会串层）。</summary>
        private static float CurrentMultiplier
        {
            get { return MultiplierStack.Count > 0 ? MultiplierStack[MultiplierStack.Count - 1] : 1f; }
        }

        internal static int ScaleInt(int value, string channel)
        {
            if (!IsActive || !IsCallerFromScope() || value <= 0) { return value; }
            int result = (int)Math.Ceiling(value * CurrentMultiplier);
            if (result < 1) { result = 1; }
            Log(channel, value, result);
            return result;
        }

        internal static float ScaleFloat(float value, string channel)
        {
            if (!IsActive || !IsCallerFromScope() || value <= 0f) { return value; }
            float result = value * CurrentMultiplier;
            if (result < 0.01f) { result = 0.01f; }
            Log(channel, value, result);
            return result;
        }

        private static void Log(string channel, double before, double after)
        {
            ModLogger.Log("[任务奖励倍率] " + channel + " " + before.ToString("0.##")
                + " -> " + after.ToString("0.##") + "（×" + CurrentMultiplier.ToString("0.00") + "）");
        }
    }

    // ---- 标记窗口：四条完成入口都要覆盖 ----------------------------------

    [HarmonyPatch(typeof(QuestBase), "OnCompleteWithSuccess")]
    internal static class TaskRewardQuestScopePatch
    {
        static void Prefix(QuestBase __instance)
        {
            try { TaskRewardRuntime.Begin(__instance, __instance == null ? null : __instance.QuestGiver); }
            catch (Exception e) { ModLogger.Error("[任务奖励] QuestBase scope Begin 失败", e); }
        }
        static void Finalizer()
        {
            try { TaskRewardRuntime.End(); }
            catch (Exception e) { ModLogger.Error("[任务奖励] QuestBase scope End 失败", e); }
        }
    }

    [HarmonyPatch(typeof(IssueBase), "CompleteIssueWithQuest")]
    internal static class TaskRewardIssueScopePatch
    {
        static void Prefix(IssueBase __instance)
        {
            try { TaskRewardRuntime.Begin(__instance, __instance == null ? null : __instance.IssueOwner); }
            catch (Exception e) { ModLogger.Error("[任务奖励] IssueBase scope Begin 失败", e); }
        }
        static void Finalizer()
        {
            try { TaskRewardRuntime.End(); }
            catch (Exception e) { ModLogger.Error("[任务奖励] IssueBase scope End 失败", e); }
        }
    }

    [HarmonyPatch(typeof(IssueBase), "CompleteIssueWithAlternativeSolution")]
    internal static class TaskRewardAlternativeScopePatch
    {
        static void Prefix(IssueBase __instance)
        {
            try { TaskRewardRuntime.Begin(__instance, __instance == null ? null : __instance.IssueOwner); }
            catch (Exception e) { ModLogger.Error("[任务奖励] IssueBase scope Begin 失败", e); }
        }
        static void Finalizer()
        {
            try { TaskRewardRuntime.End(); }
            catch (Exception e) { ModLogger.Error("[任务奖励] IssueBase scope End 失败", e); }
        }
    }

    [HarmonyPatch(typeof(IssueBase), "CompleteIssueWithLordSolutionWithRefuseCounterOffer")]
    internal static class TaskRewardLordScopePatch
    {
        static void Prefix(IssueBase __instance)
        {
            try { TaskRewardRuntime.Begin(__instance, __instance == null ? null : __instance.IssueOwner); }
            catch (Exception e) { ModLogger.Error("[任务奖励] IssueBase scope Begin 失败", e); }
        }
        static void Finalizer()
        {
            try { TaskRewardRuntime.End(); }
            catch (Exception e) { ModLogger.Error("[任务奖励] IssueBase scope End 失败", e); }
        }
    }

    // ---- 奖励通道：只改正向数值，且只在标记窗口内 --------------------------

    [HarmonyPatch(typeof(GiveGoldAction), "ApplyBetweenCharacters")]
    internal static class TaskRewardGoldPatch
    {
        static void Prefix(Hero recipientHero, ref int amount)
        {
            if (recipientHero != Hero.MainHero) { return; }
            amount = TaskRewardRuntime.ScaleInt(amount, "金币");
        }
    }

    [HarmonyPatch(typeof(Clan), "AddRenown")]
    internal static class TaskRewardRenownPatch
    {
        static void Prefix(Clan __instance, ref float value)
        {
            if (__instance != Clan.PlayerClan) { return; }
            value = TaskRewardRuntime.ScaleFloat(value, "声望");
        }
    }

    [HarmonyPatch(typeof(ChangeClanInfluenceAction), "Apply")]
    internal static class TaskRewardInfluencePatch
    {
        static void Prefix(Clan clan, ref float amount)
        {
            if (clan != Clan.PlayerClan) { return; }
            amount = TaskRewardRuntime.ScaleFloat(amount, "影响力");
        }
    }

    [HarmonyPatch(typeof(ItemRoster), "AddToCounts", new[] { typeof(EquipmentElement), typeof(int) })]
    internal static class TaskRewardItemPatch
    {
        static void Prefix(ref int number)
        {
            number = TaskRewardRuntime.ScaleInt(number, "物品");
        }
    }
}
