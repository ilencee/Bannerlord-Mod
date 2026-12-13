using System;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.ViewModelCollection.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Patches;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 部队界面顶部「经验池」条的数据源（挂在 PartyVM 上）。
    ///
    /// 只做显示，不改任何原版判定：
    /// - 「最多可升 N 名」按队内所有可升级兵种里最便宜的那个算（同一兵种还受人数上限约束），
    ///   属于保守估算，用于让玩家知道池子的购买力，不影响实际升级。
    /// </summary>
    [ViewModelMixin]
    public sealed class PartyPoolMixin : BaseViewModelMixin<PartyVM>
    {
        // 性能：顶部条 getter 每次都要遍历全队名册（GetAvailableXp + EstimateMaxUpgradable，
        // 后者还对每种兵调 GetMaxUpgradeXpCost）。Gauntlet 可能一帧读取多次，这里做 200ms 短缓存；
        // 界面刷新（升级/劝降后）会走 OnRefresh 强制清空。
        private string _cachedPoolText;
        private int _cachedPoolTextAtMs;
        private const int PoolTextCacheMs = 200;

        public PartyPoolMixin(PartyVM vm) : base(vm)
        {
            ModLogger.Log("[经验池] PartyPoolMixin 已挂载（部队界面顶部条）");
        }

        public override void OnRefresh()
        {
            base.OnRefresh();
            _cachedPoolText = null;
            _cachedPoolTextAtMs = 0;
            SafeNotify("ExperiencePoolText");
            SafeNotify("ShowExperiencePoolBar");
            SafeNotify("ExperienceCostText");
        }

        private void SafeNotify(string name)
        {
            try { OnPropertyChanged(name); }
            catch (Exception e) { ModLogger.Verbose("[经验池] 通知 " + name + " 失败", e); }
        }

        [DataSourceProperty]
        public bool ShowExperiencePoolBar
        {
            get
            {
                if (!ExperiencePoolBehavior.IsEnabled) { return false; }
                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                return s == null || s.ShowExperiencePool;
            }
        }

        [DataSourceProperty]
        public string ExperiencePoolText
        {
            get
            {
                try
                {
                    if (!ExperiencePoolBehavior.IsEnabled) { return ""; }
                    TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                    if (s != null && !s.ShowExperiencePool) { return ""; }

                    int nowMs = Environment.TickCount;
                    int elapsed = unchecked(nowMs - _cachedPoolTextAtMs);
                    if (_cachedPoolText != null && elapsed >= 0 && elapsed < PoolTextCacheMs)
                    {
                        return _cachedPoolText;
                    }

                    int pool = VirtualXpLedger.GetAvailableXp(
                        ViewModel == null ? null : ViewModel.PartyScreenLogic,
                        VirtualXpLedger.MainRoster);
                    int best = EstimateMaxUpgradable(pool);

                    // 经验仍在士兵身上，这里只是全队汇总，移除 Mod 不会丢。
                    string text = "可汇总经验 " + pool.ToString("N0");
                    if (best > 0) { text += " · 可升 " + best + " 名"; }
                    _cachedPoolText = text;
                    _cachedPoolTextAtMs = nowMs;
                    return text;
                }
                catch (Exception e)
                {
                    ModLogger.Verbose("[经验池] 顶部条文本计算失败", e);
                    return "";
                }
            }
        }

        /// <summary>
        /// 底部「你将支付 N 经验」行（v0.6.7）。
        ///
        /// 与金币行同构：原版那行是 `你将支付 N{金币图标}`，这里换成 `你将支付N经验`，
        /// 无标点、无分隔符 —— 中文原版词条本身就是
        /// `你将{获得/支付}{TRADE_AMOUNT}{GOLD_ICON}`，同样不加标点。
        ///
        /// 只在本次界面真的花过池经验时返回非空；返回空串时
        /// AutoHideRichTextWidget 会连同它的深色底板一起隐藏，和金币行为空时一样。
        /// </summary>
        /// <summary>上一次打日志的文案，用于只在变化时记录（避免每帧刷屏）。</summary>
        private string _lastLoggedCostText;

        [DataSourceProperty]
        public string ExperienceCostText
        {
            get
            {
                try
                {
                    int spent = ExperiencePoolRuntime.GetPendingSpend(
                        ViewModel == null ? null : ViewModel.PartyScreenLogic);
                    string text = spent <= 0 ? "" : ("你将支付" + spent.ToString("N0") + "经验");

                    // 诊断：绑定是否真的在读这个属性、读到的值是什么。
                    // 只在变化时记一行，所以打开界面/升级/重置各留一条痕迹，不会刷屏。
                    if (!string.Equals(text, _lastLoggedCostText, StringComparison.Ordinal))
                    {
                        _lastLoggedCostText = text;
                        ModLogger.Log("[经验池] 经验消耗行 -> "
                            + (text.Length == 0 ? "(空，整行隐藏)" : text));
                    }
                    return text;
                }
                catch (Exception e)
                {
                    ModLogger.Verbose("[经验池] 经验消耗行文本计算失败", e);
                    return "";
                }
            }
        }

        /// <summary>池子最多能把多少名士兵升一级（遍历队内可升级兵种取最大）。</summary>
        private static int EstimateMaxUpgradable(int pool)
        {
            if (pool <= 0) { return 0; }

            MobileParty party = MobileParty.MainParty;
            if (party == null || party.MemberRoster == null) { return 0; }

            TroopRoster roster = party.MemberRoster;
            int best = 0;

            for (int i = 0; i < roster.Count; i++)
            {
                TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                CharacterObject ch = el.Character;
                if (ch == null || ch.IsHero || el.Number <= 0) { continue; }
                if (ch.UpgradeTargets == null || ch.UpgradeTargets.Length == 0) { continue; }

                int cost = ExperiencePoolRuntime.GetMaxUpgradeXpCost(ch);
                if (cost <= 0) { continue; }

                int n = pool / cost;
                if (n > el.Number) { n = el.Number; }
                if (n > best) { best = n; }
            }
            return best;
        }
    }
}
