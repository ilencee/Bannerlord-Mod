using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;

namespace PartyExperiencePool.Core
{
    /// <summary>
    /// 虚拟经验账本：经验的唯一真相源是士兵原生的 TroopRosterElement.Xp。
    ///
    /// - 显示时汇总全队 XP；
    /// - 升级/劝降时只做“计划”，原版成功后再从来源士兵扣除；
    /// - Cancel/Reset 时原版会恢复名册快照，本账本只丢弃计划，不再退款；
    /// - 移除 Mod 后，未被消费的 XP 仍然留在士兵身上。
    /// </summary>
    public static class VirtualXpLedger
    {
        private sealed class Pending
        {
            public readonly List<XpSpendPlan> Plans = new List<XpSpendPlan>();
        }

        private static readonly ConditionalWeakTable<PartyScreenLogic, Pending> PendingByLogic =
            new ConditionalWeakTable<PartyScreenLogic, Pending>();

        private static Pending GetPending(PartyScreenLogic logic, bool create)
        {
            if (logic == null) { return create ? new Pending() : null; }
            Pending pending;
            if (PendingByLogic.TryGetValue(logic, out pending)) { return pending; }
            if (!create) { return null; }
            pending = new Pending();
            PendingByLogic.Add(logic, pending);
            return pending;
        }

        public static TroopRoster MainRoster
        {
            get
            {
                MobileParty party = MobileParty.MainParty;
                return party == null ? null : party.MemberRoster;
            }
        }

        /// <summary>当前名册里的原生经验总量（士兵身上的真实 XP）。</summary>
        public static long SumNativeXp(TroopRoster roster)
        {
            if (roster == null) { return 0L; }
            long total = 0L;
            for (int i = 0; i < roster.Count; i++)
            {
                TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                if (el.Character == null || el.Character.IsHero) { continue; }
                if (el.Xp > 0) { total += el.Xp; }
            }
            return total;
        }

        /// <summary>本次部队界面已计划但最终确认前不应重复使用的经验。</summary>
        public static int GetPendingTotal(PartyScreenLogic logic)
        {
            Pending pending = GetPending(logic, false);
            if (pending == null) { return 0; }
            long total = 0L;
            for (int i = 0; i < pending.Plans.Count; i++)
            {
                if (pending.Plans[i] != null) { total += pending.Plans[i].TotalContributed; }
            }
            return ToInt(total);
        }

        /// <summary>授权/显示用：名册原生经验减去已计划消耗。</summary>
        public static int GetAvailableXp(PartyScreenLogic logic, TroopRoster roster)
        {
            long total = SumNativeXp(roster) - GetPendingTotal(logic);
            if (total < 0L) { total = 0L; }
            return ToInt(total);
        }

        private static int ToInt(long value)
        {
            if (value <= 0L) { return 0; }
            if (value >= int.MaxValue) { return int.MaxValue; }
            return (int)value;
        }

        private static int CapValue
        {
            get
            {
                int cap = PartyExperiencePool.Behaviors.ExperiencePoolBehavior.Cap;
                return cap > 0 ? cap : int.MaxValue;
            }
        }

        private class Candidate
        {
            public int Index;
            public int Xp;
            public int Priority;
        }

        private static List<XpContribution> PickContributors(
            PartyScreenLogic logic, TroopRoster roster, int shortfall, int excludeIndex)
        {
            var result = new List<XpContribution>();
            if (roster == null || shortfall <= 0) { return result; }

            int[] planned = null;
            Pending pending = GetPending(logic, false);
            if (pending != null)
            {
                planned = new int[roster.Count];
                for (int p = 0; p < pending.Plans.Count; p++)
                {
                    XpSpendPlan plan = pending.Plans[p];
                    if (plan == null) { continue; }
                    for (int c = 0; c < plan.Contributions.Count; c++)
                    {
                        XpContribution contrib = plan.Contributions[c];
                        if (contrib != null && contrib.RosterIndex >= 0 && contrib.RosterIndex < planned.Length)
                        { planned[contrib.RosterIndex] += contrib.Amount; }
                    }
                }
            }

            int strategy = 0;
            PartyExperiencePool.Settings.PartyExperiencePoolSettings cfg =
                PartyExperiencePool.Settings.PartyExperiencePoolSettings.Instance;
            if (cfg != null) { strategy = cfg.XpContributionStrategy; }
            if (strategy < 0 || strategy > 2) { strategy = 0; }

            var candidates = new List<Candidate>();
            for (int i = 0; i < roster.Count; i++)
            {
                if (i == excludeIndex) { continue; }
                TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                if (el.Character == null || el.Character.IsHero) { continue; }
                int already = planned == null ? 0 : planned[i];
                int xp = el.Xp - already;
                if (xp <= 0) { continue; }
                bool canUpgrade = el.Character.UpgradeTargets != null && el.Character.UpgradeTargets.Length > 0;

                int priority;
                if (strategy == 1)
                {
                    // 策略1：优先抽经验最多的栈（priority 直接用负经验，升序即经验多的在前）。
                    priority = -xp;
                }
                else if (strategy == 2)
                {
                    // 策略2：平均摊薄——按人数多的先抽，让分摊结果更接近比例。
                    priority = -el.Number;
                }
                else
                {
                    // 策略0（默认）：优先抽无法升级的兵种，保留可升级兵种的经验。
                    priority = canUpgrade ? 1 : 0;
                }
                candidates.Add(new Candidate { Index = i, Xp = xp, Priority = priority });
            }

            candidates.Sort(delegate (Candidate a, Candidate b)
            {
                if (a.Priority != b.Priority) { return a.Priority.CompareTo(b.Priority); }
                return b.Xp.CompareTo(a.Xp);
            });

            // 策略2「平均摊薄」：不再一次性抽干单一栈，而是按轮次从所有候选里等比抽取，
            // 保证每个有经验的栈都被削到相近水位，避免一个兵种被抽空。
            if (strategy == 2)
            {
                return PickEvenly(candidates, roster, shortfall);
            }

            int remaining = shortfall;
            for (int i = 0; i < candidates.Count && remaining > 0; i++)
            {
                Candidate c = candidates[i];
                int take = Math.Min(c.Xp, remaining);
                if (take <= 0) { continue; }
                result.Add(new XpContribution
                {
                    Character = roster.GetElementCopyAtIndex(c.Index).Character,
                    RosterIndex = c.Index,
                    Amount = take
                });
                remaining -= take;
            }
            return remaining == 0 ? result : null;
        }

        /// <summary>
        /// 策略2「平均摊薄」：多轮等比抽取，每轮按各栈剩余经验占总量比例分摊，
        /// 谁都不会被一次抽干。最多 32 轮，避免极端小数导致的长循环。
        /// </summary>
        private static List<XpContribution> PickEvenly(
            List<Candidate> candidates, TroopRoster roster, int shortfall)
        {
            var result = new List<XpContribution>();
            var remainingByIndex = new Dictionary<int, int>();
            for (int i = 0; i < candidates.Count; i++)
            {
                remainingByIndex[candidates[i].Index] = candidates[i].Xp;
            }

            int need = shortfall;
            for (int round = 0; round < 32 && need > 0; round++)
            {
                long total = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    int left;
                    if (remainingByIndex.TryGetValue(candidates[i].Index, out left) && left > 0) { total += left; }
                }
                if (total <= 0) { break; }

                int takenThisRound = 0;
                for (int i = 0; i < candidates.Count && need > 0; i++)
                {
                    int idx = candidates[i].Index;
                    int left;
                    if (!remainingByIndex.TryGetValue(idx, out left) || left <= 0) { continue; }
                    int share = (int)Math.Floor((double)left / total * need);
                    if (share <= 0) { share = 1; }
                    if (share > left) { share = left; }
                    if (share > need) { share = need; }
                    if (share <= 0) { continue; }

                    Accumulate(result, idx, share, roster);
                    remainingByIndex[idx] = left - share;
                    takenThisRound += share;
                    need -= share;
                }
                if (takenThisRound <= 0) { break; }
            }
            return need == 0 ? result : null;
        }

        private static void Accumulate(List<XpContribution> result, int index, int amount, TroopRoster roster)
        {
            for (int i = 0; i < result.Count; i++)
            {
                if (result[i].RosterIndex == index) { result[i].Amount += amount; return; }
            }
            result.Add(new XpContribution
            {
                Character = roster.GetElementCopyAtIndex(index).Character,
                RosterIndex = index,
                Amount = amount
            });
        }

        /// <summary>
        /// 升级计划：目标自身 XP 不足时，安排从其他士兵扣回，并临时补足目标让原版流程通过。
        /// XP 只在计划里，不会在此刻从来源扣除。
        /// </summary>
        public static XpSpendPlan PlanUpgrade(
            PartyScreenLogic logic, TroopRoster roster, int targetIndex, CharacterObject upgraded, int need)
        {
            if (roster == null || targetIndex < 0 || targetIndex >= roster.Count || upgraded == null || need <= 0)
            { return null; }

            TroopRosterElement el = roster.GetElementCopyAtIndex(targetIndex);
            if (el.Character == null || el.Character.IsHero) { return null; }
            int have = el.Xp;
            int shortfall = need - have;
            if (shortfall <= 0) { return null; }

            List<XpContribution> contributions = PickContributors(logic, roster, shortfall, targetIndex);
            if (contributions == null)
            {
                ModLogger.Log("[经验池] 升级取消：全队可调度经验不足，还差 " + shortfall);
                return null;
            }

            XpSpendPlan plan = new XpSpendPlan
            {
                Roster = roster,
                TargetTroop = el.Character,
                UpgradedTroop = upgraded,
                TargetIndex = targetIndex,
                TargetOriginalXp = have,
                BoostedXp = need,
                Boosted = true,
                CanUpgrade = true,
                SourceCountBefore = roster.GetTroopCount(el.Character),
                UpgradedCountBefore = roster.GetTroopCount(upgraded)
            };
            plan.Contributions.AddRange(contributions);

            roster.SetElementXp(targetIndex, need);
            GetPending(logic, true).Plans.Add(plan);
            return plan;
        }

        /// <summary>劝降计划：不补目标 XP，只登记需要由来源士兵支付的 XP。</summary>
        public static XpSpendPlan PlanContributionOnly(
            PartyScreenLogic logic, TroopRoster roster, int need, string reason)
        {
            if (roster == null || need <= 0) { return null; }
            List<XpContribution> contributions = PickContributors(logic, roster, need, -1);
            if (contributions == null)
            {
                ModLogger.Log("[经验池] " + reason + "取消：全队可调度经验不足，还差 " + need);
                return null;
            }

            XpSpendPlan plan = new XpSpendPlan
            {
                Roster = roster,
                CanUpgrade = false,
                SourceCountBefore = -1,
                UpgradedCountBefore = -1
            };
            plan.Contributions.AddRange(contributions);
            GetPending(logic, true).Plans.Add(plan);
            return plan;
        }

        /// <summary>
        /// 原版升级命令执行后调用：若兵种数量没变化说明命令没成功，撤销临时补足。
        /// </summary>
        public static void AbortIfUpgradeFailed(PartyScreenLogic logic, XpSpendPlan plan)
        {
            if (plan == null || !plan.Boosted || plan.Roster == null) { return; }
            int sourceNow = plan.Roster.GetTroopCount(plan.TargetTroop);
            int upgradedNow = plan.Roster.GetTroopCount(plan.UpgradedTroop);
            bool success = sourceNow < plan.SourceCountBefore || upgradedNow > plan.UpgradedCountBefore;
            if (success) { return; }

            if (plan.TargetIndex >= 0 && plan.TargetIndex < plan.Roster.Count)
            {
                TroopRosterElement now = plan.Roster.GetElementCopyAtIndex(plan.TargetIndex);
                if (now.Character == plan.TargetTroop)
                {
                    plan.Roster.SetElementXp(plan.TargetIndex, plan.TargetOriginalXp);
                }
            }
            RemovePlan(logic, plan);
            ModLogger.Warn("[经验池] 升级未改变兵种数量，已撤销临时补足和本次调度计划");
        }

        private static void RemovePlan(PartyScreenLogic logic, XpSpendPlan plan)
        {
            Pending pending = GetPending(logic, false);
            if (pending == null) { return; }
            pending.Plans.Remove(plan);
        }

        /// <summary>Done 成功：真正从来源士兵扣除经验。</summary>
        public static void CommitAll(PartyScreenLogic logic)
        {
            Pending pending = GetPending(logic, false);
            if (pending == null || pending.Plans.Count == 0) { return; }

            int totalCommitted = 0;
            for (int i = 0; i < pending.Plans.Count; i++)
            {
                XpSpendPlan plan = pending.Plans[i];
                if (plan == null) { continue; }

                // 劝降命令可能被原版 ValidateCommand 拒绝（金币不足等），但 Prefix 已经登记了计划。
                // Done 落账时再确认一次：俘虏名册没减少、成员名册没增加 → 视为没招到，不扣经验。
                if (plan.VerifyCharacter != null)
                {
                    int prisonerNow = plan.VerifyRoster == null ? 0 : plan.VerifyRoster.GetTroopCount(plan.VerifyCharacter);
                    int memberNow = plan.VerifyMemberRoster == null ? 0 : plan.VerifyMemberRoster.GetTroopCount(plan.VerifyCharacter);
                    bool applied = prisonerNow < plan.VerifyCountBefore || memberNow > plan.VerifyMemberCountBefore;
                    if (!applied)
                    {
                        ModLogger.Warn("[经验池] 劝降未生效（名册数量未变化），本次不扣经验："
                            + plan.VerifyCharacter.Name);
                        continue;
                    }
                }

                for (int c = 0; c < plan.Contributions.Count; c++)
                {
                    XpContribution contrib = plan.Contributions[c];
                    if (contrib == null || contrib.Amount <= 0) { continue; }
                    totalCommitted += DeductByContribution(plan.Roster, contrib);
                }
            }
            pending.Plans.Clear();
            if (totalCommitted > 0)
            {
                ModLogger.Log("[经验池] 本次界面确认，从来源士兵扣除经验 " + totalCommitted);
            }
        }

        private static int DeductByContribution(TroopRoster roster, XpContribution contrib)
        {
            if (roster == null || contrib == null) { return 0; }
            int index = contrib.RosterIndex;
            if (index < 0 || index >= roster.Count || roster.GetElementCopyAtIndex(index).Character != contrib.Character)
            {
                index = roster.FindIndexOfTroop(contrib.Character);
            }
            if (index < 0) { return 0; }

            int current = roster.GetElementXp(index);
            int deduct = Math.Min(current, contrib.Amount);
            if (deduct > 0) { roster.SetElementXp(index, current - deduct); }
            return deduct;
        }

        /// <summary>Cancel/Reset：原版已恢复名册快照，直接丢弃计划，绝不二次退款。</summary>
        public static void ResetPending(PartyScreenLogic logic, string reason)
        {
            Pending pending = GetPending(logic, false);
            if (pending == null || pending.Plans.Count == 0) { return; }
            int total = GetPendingTotal(logic);
            pending.Plans.Clear();
            ModLogger.Log("[经验池] " + reason + "：已丢弃待扣计划 " + total
                + "（名册快照已恢复，无需退款）");
        }

        /// <summary>把经验加到士兵身上，返回实际加上的量。ignoreCap 仅用于回滚已扣经验。</summary>
        public static int AddXp(TroopRoster roster, int amount, bool ignoreCap = false)
        {
            if (roster == null || amount <= 0) { return 0; }
            long cap = ignoreCap ? int.MaxValue : CapValue;
            long current = SumNativeXp(roster);
            long room = cap - current;
            if (room <= 0L) { return 0; }
            long targetInitial = Math.Min(amount, room);
            long target = targetInitial;

            // 优先给可升级兵种，避免调试加经验后按钮仍然全灰。
            for (int pass = 0; pass < 2 && target > 0L; pass++)
            {
                for (int i = 0; i < roster.Count && target > 0L; i++)
                {
                    TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                    if (el.Character == null || el.Character.IsHero) { continue; }
                    bool upgradable = el.Character.UpgradeTargets != null && el.Character.UpgradeTargets.Length > 0;
                    if ((pass == 0) != upgradable) { continue; }

                    long xp = el.Xp;
                    if (xp >= int.MaxValue) { continue; }
                    long add = Math.Min(target, (long)int.MaxValue - xp);
                    if (add <= 0L) { continue; }
                    roster.SetElementXp(i, (int)(xp + add));
                    target -= add;
                }
            }

            // 注意：target 在循环中已被递减，实际加入量 = 初始可加量 - 剩余可加量。
            // 旧实现用 amount - target，当名册容量不足时会虚报加入量
            // （例如只加了 300 却返回 1000），导致旧池迁移把未兑现的经验直接清零。
            int added = (int)(targetInitial - target);
            if (added < amount)
            {
                ModLogger.Warn("[经验池] 名册可承载经验不足，本次只加入 " + added + " / " + amount);
            }
            return added;
        }

        /// <summary>调试：把全队经验直接设成指定值。</summary>
        public static int SetTotalXp(TroopRoster roster, int target)
        {
            ClearXp(roster);
            return AddXp(roster, target);
        }

        public static void ClearXp(TroopRoster roster)
        {
            if (roster == null) { return; }
            for (int i = 0; i < roster.Count; i++)
            {
                TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                if (el.Character == null || el.Character.IsHero) { continue; }
                if (el.Xp != 0) { roster.SetElementXp(i, 0); }
            }
        }

        /// <summary>阵亡扣回：从士兵原生经验里扣，返回实际扣除量。</summary>
        public static int DeductXp(TroopRoster roster, int amount)
        {
            if (roster == null || amount <= 0) { return 0; }
            int remaining = amount;
            for (int pass = 0; pass < 2 && remaining > 0; pass++)
            {
                for (int i = 0; i < roster.Count && remaining > 0; i++)
                {
                    TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                    if (el.Character == null || el.Character.IsHero) { continue; }
                    bool upgradable = el.Character.UpgradeTargets != null && el.Character.UpgradeTargets.Length > 0;
                    if ((pass == 0) == upgradable) { continue; }
                    int xp = el.Xp;
                    if (xp <= 0) { continue; }
                    int deduct = Math.Min(xp, remaining);
                    roster.SetElementXp(i, xp - deduct);
                    remaining -= deduct;
                }
            }
            return amount - remaining;
        }

        public static int MigrateLegacyXp(TroopRoster roster, int legacyAmount)
        {
            if (legacyAmount <= 0) { return 0; }
            int moved = AddXp(roster, legacyAmount);
            if (moved < legacyAmount)
            {
                ModLogger.Warn("[经验池] 旧池迁移：名册当前只能承载 " + moved + " / "
                    + legacyAmount + "，剩余 " + (legacyAmount - moved) + " 仍保留为旧池数据");
            }
            return moved;
        }
    }
}
