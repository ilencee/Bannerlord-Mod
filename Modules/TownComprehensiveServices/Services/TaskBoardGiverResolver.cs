using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// 任务委托人动态识别器。
    ///
    /// 旧版把「从任务板交谈过的 Hero.StringId」写进 Mod 存档，移除 Mod 后这份注册表会丢失。
    /// 现在完全从原版状态推导：任务板只列城镇/村庄的在世名人，奖励倍率作用域要求
    /// 该名人当前仍有活跃 Issue。已接任务本身由原版 IssueManager 保存，移除 Mod 不受影响。
    /// </summary>
    public static class TaskBoardGiverResolver
    {
        public static bool IsTaskBoardGiver(Hero hero)
        {
            if (hero == null || !hero.IsAlive) { return false; }
            if (!hero.IsNotable) { return false; }

            IssueManager manager = Campaign.Current == null ? null : Campaign.Current.IssueManager;
            if (manager == null) { return false; }

            var issues = manager.Issues;
            if (issues == null) { return false; }
            foreach (var pair in issues)
            {
                IssueBase issue = pair.Value;
                if (issue == null) { continue; }
                if (ReferenceEquals(issue.IssueOwner, hero)) { return true; }
            }
            return false;
        }
    }
}
