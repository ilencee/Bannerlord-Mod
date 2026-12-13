using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.ViewModelCollection.Map.MapBar;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;
using TownComprehensiveServices.Core;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 大地图左下角常驻任务面板的数据源（挂在 MapBarVM 上）。
    /// 从 IssueManager.Issues 读全部已接取任务（IsSolvingWithQuest），显示名称/地点/奖励。
    /// 性能：Tick 每帧调用，用低价签名比较，只在任务集合变化时重建列表。
    /// </summary>
    [ViewModelMixin("Tick")]
    public sealed class MapBarQuestMixin : BaseViewModelMixin<MapBarVM>
    {
        private readonly MBBindingList<MapQuestItemVM> _items = new MBBindingList<MapQuestItemVM>();
        // v0.4.1 修正：1.5.7 的 IssueBase.RewardGold 是【属性且 getter 非 public】，不是字段。
        private static readonly PropertyInfo RewardGoldProperty = typeof(IssueBase).GetProperty(
            "RewardGold", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private string _lastSignature = "";
        private int _tickCounter;

        // v0.4.1：面板无滚动、CoverChildren 会长到屏幕外，限制最多显示 6 条，其余折叠成一行汇总。
        private const int MaxDisplayItems = 6;

        public MapBarQuestMixin(MapBarVM vm) : base(vm) { }

        [DataSourceProperty] public MBBindingList<MapQuestItemVM> MapQuestPanelItems { get { return _items; } }
        [DataSourceProperty] public bool HasMapQuests { get { return _items.Count > 0; } }

        // v0.4.2：面板只在大地图上显示。
        // 之前只绑 HasMapQuests，结果进入城镇菜单、对话、战斗模拟等界面时仍飘在画面左上角。
        // 现在要求：有委托 + 当前状态是 MapState + 没有开菜单/对话/模拟 + 栈顶屏幕就是大地图。
        private bool _lastPanelVisible;
        private string _lastVisibleReason = "-";

        [DataSourceProperty] public bool IsQuestPanelVisible { get { return ComputePanelVisible(); } }

        private bool ComputePanelVisible()
        {
            if (_items.Count == 0) { _lastVisibleReason = "无已接取委托"; return false; }
            try
            {
                GameStateManager gsm = GameStateManager.Current;
                MapState mapState = gsm == null ? null : gsm.ActiveState as MapState;
                if (mapState == null)
                {
                    _lastVisibleReason = "当前游戏状态不是 MapState（" + StateName(gsm) + "）";
                    return false;          // 已在别的游戏状态（遭遇战/战场/城镇场景）
                }

                // 城镇/村庄菜单打开时 AtMenu=true；大地图对话时 MapConversationActive=true
                if (mapState.AtMenu) { _lastVisibleReason = "城镇/村庄菜单已打开(AtMenu)"; return false; }
                if (mapState.MapConversationActive) { _lastVisibleReason = "大地图对话中"; return false; }
                if (mapState.IsSimulationActive) { _lastVisibleReason = "战斗推演中"; return false; }

                // 背包/角色/家族等界面是压在 MapScreen 之上的独立 Screen，此时栈顶不是 MapScreen
                ScreenBase top = ScreenManager.TopScreen;
                if (top != null && top.GetType().Name != "MapScreen")
                {
                    _lastVisibleReason = "栈顶屏幕是 " + top.GetType().Name;
                    return false;
                }

                _lastVisibleReason = "大地图空闲";
                return true;
            }
            catch (Exception e)
            {
                _lastVisibleReason = "判定异常 " + e.GetType().Name;
                return false;
            }
        }

        private static string StateName(GameStateManager gsm)
        {
            try { return gsm == null || gsm.ActiveState == null ? "null" : gsm.ActiveState.GetType().Name; }
            catch (Exception) { return "?"; }
        }

        private void UpdatePanelVisibility()
        {
            bool now = ComputePanelVisible();
            if (now != _lastPanelVisible)
            {
                _lastPanelVisible = now;
                ModLogger.Verbose("[地图面板] 可见性 -> " + (now ? "显示" : "隐藏") + "（" + _lastVisibleReason + "）");
                OnPropertyChanged("IsQuestPanelVisible");
            }
        }

        public override void OnRefresh() { RefreshQuests(true); UpdatePanelVisibility(); }

        // UIExtenderEx 3.0：拦截 MapBarVM.Tick。
        // 签名 = 原方法参数 + 末尾 Action original（DOC_CONFIRMED：UIX0008）。
        [BUTRViewModelOverride("Tick")]
        private void Tick(float dt, Action<float> original)
        {
            original(dt); // 先跑原版逻辑，绝不能丢
            _tickCounter++;
            // v0.4.1：从 30 帧(0.5s) 放宽到 60 帧(1s)，减少每半秒的 List/VM 分配。
            if (_tickCounter % 60 == 0) { RefreshQuests(false); }
            // 每帧只是几个 bool 判断，仅在可见性真正翻转时才通知 UI
            UpdatePanelVisibility();
        }

        private void RefreshQuests(bool force)
        {
            try
            {
                if (Campaign.Current == null || Campaign.Current.IssueManager == null)
                {
                    if (_items.Count > 0) { _items.Clear(); OnPropertyChanged("HasMapQuests"); }
                    UpdatePanelVisibility();
                    return;
                }

                // 先只收集轻量数据并算签名，签名不变就不构造任何 VM。
                var specs = new List<string[]>();
                var sigBuilder = new StringBuilder();
                foreach (KeyValuePair<Hero, IssueBase> kv in Campaign.Current.IssueManager.Issues)
                {
                    IssueBase issue = kv.Value;
                    if (issue == null || !issue.IsSolvingWithQuest) { continue; } // 仅已接取
                    string title = issue.Title == null ? "委托" : issue.Title.ToString();
                    string place = issue.IssueSettlement == null ? ""
                        : issue.IssueSettlement.Name == null ? "" : issue.IssueSettlement.Name.ToString();
                    int reward = 0;
                    if (RewardGoldProperty != null)
                    {
                        object v = RewardGoldProperty.GetValue(issue, null);
                        if (v is int) { reward = (int)v; }
                    }
                    string rewardText = reward > 0 ? reward + " 第纳尔" : "对话中查看";
                    specs.Add(new[] { title, place, rewardText });
                    sigBuilder.Append(title).Append('|').Append(place).Append('|').Append(rewardText).Append(';');
                }

                // v0.4.1：面板是 CoverChildren 且没有滚动区，任务多时会一直长到屏幕外（底部被裁掉）。
                // 只显示前 MaxDisplayItems 条，其余折叠成一行汇总。
                if (specs.Count > MaxDisplayItems)
                {
                    int hidden = specs.Count - MaxDisplayItems;
                    specs.RemoveRange(MaxDisplayItems, hidden);
                    specs.Add(new[] { "+" + hidden, "还有 " + hidden + " 条委托", "" });
                    sigBuilder.Append('+').Append(hidden).Append(';');
                }

                string sig = sigBuilder.ToString();
                if (!force && sig == _lastSignature) { return; }
                _lastSignature = sig;

                _items.Clear();
                for (int i = 0; i < specs.Count; i++)
                {
                    string[] spec = specs[i];
                    _items.Add(new MapQuestItemVM(spec[0], spec[1], spec[2]));
                }
                OnPropertyChanged("HasMapQuests");
                UpdatePanelVisibility();
            }
            catch (Exception e)
            {
                ModLogger.Log("[TownComprehensiveServices] 大地图任务面板刷新异常", e);
            }
        }
    }
}
