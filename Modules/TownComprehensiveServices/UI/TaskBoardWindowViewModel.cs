using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Services;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 任务面板数据源（v0.5）：左侧类型 tab + 中间任务列表（任务名+城镇，一屏6条可滚动）
    /// + 右侧详情（委托人/城镇/距离/难度/奖励/天数）+ 交谈接取（走原版对话）。
    /// </summary>
    public sealed class TaskBoardWindowViewModel : ViewModel
    {
        private readonly TaskBoardService _service;
        private MBBindingList<TaskItemVM> _tasks;
        private TaskItemVM _selectedTask;
        private int _selectedCategory;
        private string _statusText;
        private string _detailTitleText;
        private string _detailSubText;
        private string _giverText;
        private string _whereText;
        private string _rewardText;
        private string _daysText;
        private string _descText;
        private string _conditionText;

        // 分类关键词（匹配 IssueType/IssueId 名称）
        private static readonly string[] CategoryKeywords = new string[]
        {
            "", "Bandit|Robber|强盗|匪", "Caravan|Merchant|商队|护送", "Lost|Stolen|货物|寻回", "Feud|Revenge|世仇|仇"
        };

        public TaskBoardWindowViewModel()
        {
            _service = ServiceRegistry.Get<TaskBoardService>();
            _selectedCategory = 0;
            _tasks = new MBBindingList<TaskItemVM>();
            RefreshValues();
        }

        // ---------- 列表 ----------
        [DataSourceProperty]
        public MBBindingList<TaskItemVM> Tasks
        {
            get { return _tasks; }
            set { if (_tasks != value) { _tasks = value; OnPropertyChanged("Tasks"); } }
        }

        [DataSourceProperty]
        public TaskItemVM SelectedTask
        {
            get { return _selectedTask; }
            set
            {
                if (_selectedTask != value)
                {
                    _selectedTask = value;
                    OnPropertyChanged("SelectedTask");
                    UpdateDetail();
                }
            }
        }

        // ---------- 文本 ----------
        [DataSourceProperty] public string TitleText { get { return "任务面板 · 附近委托"; } }
        [DataSourceProperty] public string CategoryTitleText { get { return "委托类型"; } }
        [DataSourceProperty] public string StatusText { get { return _statusText; } }
        [DataSourceProperty] public string DetailTitleText { get { return _detailTitleText; } }
        [DataSourceProperty] public string DetailSubText { get { return _detailSubText; } }
        [DataSourceProperty] public string GiverText { get { return _giverText; } }
        [DataSourceProperty] public string WhereText { get { return _whereText; } }
        [DataSourceProperty] public string RewardText { get { return _rewardText; } }
        [DataSourceProperty] public string DaysText { get { return _daysText; } }
        [DataSourceProperty] public string DescText { get { return _descText; } }
        [DataSourceProperty] public string ConditionText { get { return _conditionText; } }
        [DataSourceProperty] public string AcceptButtonText { get { return "交谈接取"; } }
        [DataSourceProperty] public string CloseText { get { return "关闭"; } }
        [DataSourceProperty] public string Tab0Text { get { return "全部委托"; } }
        [DataSourceProperty] public string Tab1Text { get { return "剿灭强盗"; } }
        [DataSourceProperty] public string Tab2Text { get { return "护送商队"; } }
        [DataSourceProperty] public string Tab3Text { get { return "寻回货物"; } }
        [DataSourceProperty] public string Tab4Text { get { return "家族世仇"; } }
        [DataSourceProperty] public bool IsCat0Selected { get { return _selectedCategory == 0; } }
        [DataSourceProperty] public bool IsCat1Selected { get { return _selectedCategory == 1; } }
        [DataSourceProperty] public bool IsCat2Selected { get { return _selectedCategory == 2; } }
        [DataSourceProperty] public bool IsCat3Selected { get { return _selectedCategory == 3; } }
        [DataSourceProperty] public bool IsCat4Selected { get { return _selectedCategory == 4; } }

        public override void RefreshValues()
        {
            base.RefreshValues();
            RefreshList();
        }

        private void RefreshList()
        {
            _tasks.Clear();
            _selectedTask = null;
            OnPropertyChanged("SelectedTask");
            if (_service == null) { return; }

            var givers = _service.GetNearbyTaskGivers();
            for (int i = 0; i < givers.Count; i++)
            {
                Hero h = givers[i];
                if (h == null) { continue; }

                // v0.4.1：改用 GetCachedTaskInfo——GetNearbyTaskGivers 已算过一次，
                // 这里直接命中缓存，避免对每个委托人重复 CheckForIssues + 构造 IssueBase。
                TaskBoardService.TaskDisplayInfo info = _service.GetCachedTaskInfo(h);
                string typeName = h.StringId;
                // 用 IssueType 名做分类（从 display info 的 title 兜底）
                if (_selectedCategory > 0 && !MatchesCategory(info.Title, _selectedCategory)) { continue; }

                Settlement at = h.StayingInSettlement;
                string where = at == null ? "流浪四方" : at.Name.ToString();
                string dist = PigeonService.GetDistanceText(h);
                string name = string.IsNullOrEmpty(info.Title) ? "委托" : info.Title;
                // 去掉硬截断 Substring(0,18)——用户零容忍文字截断，完整显示（列宽已加宽到210）。

                _tasks.Add(new TaskItemVM(h, this, i, name, where,
                    h.Name.ToString(), dist, info.Title, info.RewardText, info.DaysText, info.DescText, info.ConditionText));
            }

            TownComprehensiveServicesSettings cfg = TownComprehensiveServicesSettings.Instance;
            string scope = cfg == null || cfg.TaskBoardScope == null ? "全部" : cfg.TaskBoardScope.SelectedValue;
            int per = cfg == null ? 12 : cfg.TaskBoardPerCategoryLimit;
            _statusText = "委托范围：" + scope + " · 每类最多 " + per + " 条 · 本页 " + _tasks.Count + " 条";
            _detailTitleText = "委托详情";
            _detailSubText = "从左侧选择一条委托";
            NotifyTexts();
        }

        /// <summary>
        /// v0.7.1：按标题把委托归入 1..4 类，0=未匹配。
        /// 服务层按类分桶限额时需要同一套规则，所以公开为静态，避免两边关键词漂移。
        /// </summary>
        public static int CategoryOf(string title)
        {
            if (string.IsNullOrEmpty(title)) { return 0; }
            for (int cat = 1; cat < CategoryKeywords.Length; cat++)
            {
                string[] keys = CategoryKeywords[cat].Split('|');
                for (int i = 0; i < keys.Length; i++)
                {
                    if (title.IndexOf(keys[i], StringComparison.OrdinalIgnoreCase) >= 0) { return cat; }
                }
            }
            return 0;
        }

        private static bool MatchesCategory(string title, int cat)
        {
            if (cat <= 0 || cat >= CategoryKeywords.Length) { return true; }
            return CategoryOf(title) == cat;
        }

        public void SelectTask(TaskItemVM item)
        {
            for (int i = 0; i < _tasks.Count; i++) { _tasks[i].IsSelected = false; }
            SelectedTask = item;
            if (item != null) { item.IsSelected = true; }
        }

        private void UpdateDetail()
        {
            if (_selectedTask == null)
            {
                _detailTitleText = "委托详情";
                _detailSubText = "从左侧选择一条委托";
                _giverText = ""; _whereText = ""; _rewardText = ""; _daysText = ""; _descText = ""; _conditionText = "";
            }
            else
            {
                _detailTitleText = _selectedTask.TitleText;
                _detailSubText = _selectedTask.NameText;
                _giverText = _selectedTask.GiverText;
                _whereText = _selectedTask.WhereText + " · " + _selectedTask.DistanceText;
                _rewardText = _selectedTask.RewardText;
                _daysText = _selectedTask.DaysText;
                _descText = _selectedTask.DescText;
                _conditionText = _selectedTask.ConditionText;
            }
            NotifyTexts();
        }

        private void NotifyTexts()
        {
            OnPropertyChanged("StatusText");
            OnPropertyChanged("DetailTitleText");
            OnPropertyChanged("DetailSubText");
            OnPropertyChanged("GiverText");
            OnPropertyChanged("WhereText");
            OnPropertyChanged("RewardText");
            OnPropertyChanged("DaysText");
            OnPropertyChanged("DescText");
            OnPropertyChanged("ConditionText");
        }

        public void SetSelectedCategory(int category)
        {
            _selectedCategory = category;
            OnPropertyChanged("IsCat0Selected"); OnPropertyChanged("IsCat1Selected");
            OnPropertyChanged("IsCat2Selected"); OnPropertyChanged("IsCat3Selected");
            OnPropertyChanged("IsCat4Selected");
            RefreshList();
        }

        public void ExecuteSelectCategory0() { SetSelectedCategory(0); }
        public void ExecuteSelectCategory1() { SetSelectedCategory(1); }
        public void ExecuteSelectCategory2() { SetSelectedCategory(2); }
        public void ExecuteSelectCategory3() { SetSelectedCategory(3); }
        public void ExecuteSelectCategory4() { SetSelectedCategory(4); }

        /// <summary>交谈接取：走原版对话，不硬调 issue API。</summary>
        public void ExecuteAcceptTask()
        {
            if (_selectedTask == null || _selectedTask.Giver == null || _service == null) { return; }
            _service.TalkToGiver(_selectedTask.Giver);
        }

        /// <summary>定位任务：在地图上显示追踪标记（原版 ToggleTrackedObjects）。</summary>
        public void ExecuteLocate()
        {
            if (_selectedTask == null || _selectedTask.Giver == null || _service == null) { return; }
            _service.ToggleLocate(_selectedTask.Giver);
        }

        public void ExecuteRefresh() { RefreshList(); }
        public void ExecuteClose() { TaskBoardWindow.Hide(); }
    }
}
