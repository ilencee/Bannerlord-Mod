using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;

namespace TownComprehensiveServices.Core
{
    /// <summary>一次跨士兵调度中，从某个士兵栈扣除的经验。</summary>
    public sealed class XpContribution
    {
        public CharacterObject Character;
        public int RosterIndex;
        public int Amount;
    }

    /// <summary>
    /// 一次命令的经验调度计划。经验暂时仍留在来源士兵身上，只在本次界面确认（Done）时才扣除。
    /// Cancel/Reset 时原版会恢复名册快照，这里只需丢弃计划，绝不能二次退款。
    /// </summary>
    public sealed class XpSpendPlan
    {
        public TroopRoster Roster;

        public CharacterObject TargetTroop;
        public CharacterObject UpgradedTroop;
        public int TargetIndex;
        public int TargetOriginalXp;
        public int BoostedXp;
        public bool Boosted;
        public bool CanUpgrade;

        public int SourceCountBefore;
        public int UpgradedCountBefore;

        // 劝降/其它不补 XP 的调度：Done 时用于确认原版命令真的执行了。
        // （RecruitPrisoner 是 private void，没有 __result，只能在落账时比较名册数量。）
        public TroopRoster VerifyRoster;
        public CharacterObject VerifyCharacter;
        public int VerifyCountBefore;
        public TroopRoster VerifyMemberRoster;
        public int VerifyMemberCountBefore;

        public readonly List<XpContribution> Contributions = new List<XpContribution>();

        public int TotalContributed
        {
            get
            {
                int total = 0;
                for (int i = 0; i < Contributions.Count; i++) { total += Contributions[i].Amount; }
                return total;
            }
        }
    }
}
