using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Services;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 招募人才窗口的列表项 ViewModel（v0.4 重做）。
    /// 精简列表：显示姓名/专长/综合分/来源等级；完整技能网格在详情区显示。
    /// </summary>
    public class RecruitItemVM : ViewModel
    {
        private readonly Hero _hero;
        private readonly RecruitWindowViewModel _owner;
        // v0.4.1：技能网格改为懒加载。原先每构造一个列表项就建 8 个 SkillItemVM（含 8 个工具提示闭包），
        // 30 人 = 240 个 VM/闭包，且只有被选中的那一个才会真正显示 —— 全是白分配。
        private MBBindingList<SkillItemVM> _skills;
        private string _nameText;
        private string _originText;
        private string _detailText;
        private string _costText;
        private string _specialtyText;
        private string _overallText;
        private string _cultureText;
        private bool _canRecruit;
        private bool _isSelected;
        private int _index;

        public RecruitItemVM(Hero hero, RecruitWindowViewModel owner, int index,
            string name, string origin, string culture, string detail, string cost, bool canRecruit)
        {
            _hero = hero;
            _owner = owner;
            _index = index;
            _nameText = name;
            _originText = origin;
            _detailText = detail;
            _costText = cost;
            _canRecruit = canRecruit;
            _cultureText = culture;

            // 综合分 + 专长（这两项列表行会显示，必须立刻算）
            int overall = PigeonService.GetOverallScore(hero);
            _overallText = overall.ToString();
            _specialtyText = "专长：" + PigeonService.GetBestSkillName(hero);
        }

        /// <summary>v0.4.1：技能网格按需构建（详情区绑定 SelectedRecruit.Skills 时才调用）。</summary>
        private MBBindingList<SkillItemVM> BuildSkills()
        {
            MBBindingList<SkillItemVM> list = new MBBindingList<SkillItemVM>();
            if (_hero == null) { return list; }
            var breakdown = PigeonService.GetSkillBreakdown(_hero);
            for (int i = 0; i < breakdown.Count; i++)
            {
                list.Add(new SkillItemVM(breakdown[i].Key, breakdown[i].Value.Key, breakdown[i].Value.Value));
            }
            return list;
        }

        public Hero Hero { get { return _hero; } }
        public int Index { get { return _index; } }

        [DataSourceProperty] public string NameText { get { return _nameText; } }
        [DataSourceProperty] public string OriginText { get { return _originText; } }
        [DataSourceProperty] public string CultureText { get { return _cultureText; } }
        [DataSourceProperty] public string DetailText { get { return _detailText; } }
        [DataSourceProperty] public string CostText { get { return _costText; } }
        [DataSourceProperty] public string SpecialtyText { get { return _specialtyText; } }
        [DataSourceProperty] public string OverallText { get { return _overallText; } }

        /// <summary>完整技能网格（详情区绑定 SkillIconVisualWidget），首次访问时才构建。</summary>
        [DataSourceProperty]
        public MBBindingList<SkillItemVM> Skills
        {
            get
            {
                if (_skills == null) { _skills = BuildSkills(); }
                return _skills;
            }
        }

        [DataSourceProperty]
        public bool CanRecruit { get { return _canRecruit; } set { _canRecruit = value; OnPropertyChanged("CanRecruit"); } }

        [DataSourceProperty]
        public bool IsSelected { get { return _isSelected; } set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged("IsSelected"); } } }

        public void ExecuteSelect()
        {
            ModLogger.Log("[TownComprehensiveServices] ExecuteSelect 命令到达 item=" + _nameText);
            if (_owner != null) { _owner.SelectRecruit(this); }
        }
    }
}
