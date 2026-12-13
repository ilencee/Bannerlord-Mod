using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 任务面板列表项（v0.5）：任务名 + 城镇（中间列），详情字段供右侧显示。
    /// 真实任务信息由 TaskBoardService 通过 PotentialIssueData.OnStartIssue 读取（不创建 issue、无副作用）。
    /// </summary>
    public sealed class TaskItemVM : ViewModel
    {
        private readonly Hero _giver;
        private readonly TaskBoardWindowViewModel _owner;
        private readonly int _index;
        private string _nameText;
        private string _whereText;
        private string _giverText;
        private string _distanceText;
        private string _titleText;
        private string _rewardText;
        private string _daysText;
        private string _descText;
        private string _conditionText;
        private bool _isSelected;

        public Hero Giver { get { return _giver; } }
        public int Index { get { return _index; } }

        public TaskItemVM(Hero giver, TaskBoardWindowViewModel owner, int index,
            string name, string where, string giverName, string distance,
            string title, string reward, string days, string desc, string condition)
        {
            _giver = giver;
            _owner = owner;
            _index = index;
            _nameText = name;
            _whereText = where;
            _giverText = giverName;
            _distanceText = distance;
            _titleText = title;
            _rewardText = reward;
            _daysText = days;
            _descText = desc;
            _conditionText = condition;
        }

        [DataSourceProperty] public string NameText { get { return _nameText; } }
        [DataSourceProperty] public string WhereText { get { return _whereText; } }
        [DataSourceProperty] public string GiverText { get { return _giverText; } }
        [DataSourceProperty] public string DistanceText { get { return _distanceText; } }
        [DataSourceProperty] public string TitleText { get { return _titleText; } }
        [DataSourceProperty] public string RewardText { get { return _rewardText; } }
        [DataSourceProperty] public string DaysText { get { return _daysText; } }
        [DataSourceProperty] public string DescText { get { return _descText; } }
        [DataSourceProperty] public string ConditionText { get { return _conditionText; } }

        [DataSourceProperty]
        public bool IsSelected
        {
            get { return _isSelected; }
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged("IsSelected"); } }
        }

        public void ExecuteSelect() { if (_owner != null) { _owner.SelectTask(this); } }
    }
}
