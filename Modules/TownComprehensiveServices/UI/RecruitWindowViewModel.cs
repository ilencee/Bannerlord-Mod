using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Services;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 招募人才窗口数据源（v0.4 重做）。
    /// 范式参考 ImprovedGarrisons 主窗口 + 原版 ClanScreen：
    /// 左侧竖排 tab 侧边栏（IsSelected 高亮 + SetSelectedCategory 命令），
    /// 右侧人才列表（MBBindingList），选中人才后显示详情并可招募。
    /// </summary>
    public sealed class RecruitWindowViewModel : ViewModel
    {
        private readonly PigeonService _service;
        private MBBindingList<RecruitItemVM> _recruits;
        private RecruitItemVM _selectedRecruit;
        private int _selectedCategory;
        private bool _nearbyOnly;
        private string _statusText;
        private string _hintText;
        private string _detailText;
        private string _detailCostText;

        public RecruitWindowViewModel()
        {
            _service = ServiceRegistry.Get<PigeonService>();
            _selectedCategory = 0;
            _recruits = new MBBindingList<RecruitItemVM>();
            RefreshValues();
        }

        // ---------- 列表 ----------
        [DataSourceProperty]
        public MBBindingList<RecruitItemVM> Recruits
        {
            get { return _recruits; }
            set { if (_recruits != value) { _recruits = value; OnPropertyChanged("Recruits"); } }
        }

        // 当前选中人才（右侧详情区）
        [DataSourceProperty]
        public RecruitItemVM SelectedRecruit
        {
            get { return _selectedRecruit; }
            set
            {
                if (_selectedRecruit != value)
                {
                    _selectedRecruit = value;
                    OnPropertyChanged("SelectedRecruit");
                    UpdateDetail();
                }
            }
        }

        // ---------- 文本 ----------
        [DataSourceProperty] public string TitleText { get { return "boss直聘 · 人才名录"; } }
        [DataSourceProperty] public string CategoryTitleText { get { return "人才类型"; } }
        [DataSourceProperty] public string DetailTitleText { get { return "人才详情"; } }
        [DataSourceProperty] public string StatusText { get { return _statusText; } }
        [DataSourceProperty] public string HintText { get { return _hintText; } }
        [DataSourceProperty] public string DetailText { get { return _detailText; } }
        [DataSourceProperty] public string DetailCostText { get { return _detailCostText; } }
        [DataSourceProperty] public string RecruitButtonText { get { return "交谈招募"; } }
        [DataSourceProperty] public string CloseText { get { return "关闭"; } }
        [DataSourceProperty] public string NearbyFilterText { get { return "仅看附近"; } }
        [DataSourceProperty] public bool FilterNearby { get { return _nearbyOnly; } }

        /// <summary>切换"仅看附近"（150里程内）筛选。</summary>
        public void ExecuteToggleNearby()
        {
            _nearbyOnly = !_nearbyOnly;
            OnPropertyChanged("FilterNearby");
            RefreshList();
        }

        // ---------- 侧边栏 9 个 tab 的选中态（原版 IsSelected 范式） ----------
        // 编号沿用 PigeonService：4=外科医生，5=商贸，6=斥候，7=军需官，8=工程师。
        [DataSourceProperty] public bool IsAllSelected { get { return _selectedCategory == 0; } }
        [DataSourceProperty] public bool IsMeleeSelected { get { return _selectedCategory == 1; } }
        [DataSourceProperty] public bool IsRangedSelected { get { return _selectedCategory == 2; } }
        [DataSourceProperty] public bool IsRidingSelected { get { return _selectedCategory == 3; } }
        [DataSourceProperty] public bool IsQuartermasterSelected { get { return _selectedCategory == 7; } }
        [DataSourceProperty] public bool IsScoutSelected { get { return _selectedCategory == 6; } }
        [DataSourceProperty] public bool IsSurgeonSelected { get { return _selectedCategory == 4; } }
        [DataSourceProperty] public bool IsEngineerSelected { get { return _selectedCategory == 8; } }
        [DataSourceProperty] public bool IsTradeSelected { get { return _selectedCategory == 5; } }

        // 侧边栏文本（顺序与 XML 中的视觉顺序一致）
        [DataSourceProperty] public string AllText { get { return "不限类型"; } }
        [DataSourceProperty] public string MeleeText { get { return "近战强者"; } }
        [DataSourceProperty] public string RangedText { get { return "远程好手"; } }
        [DataSourceProperty] public string RidingText { get { return "骑术高手"; } }
        [DataSourceProperty] public string QuartermasterText { get { return "军需官"; } }
        [DataSourceProperty] public string ScoutText { get { return "斥候"; } }
        [DataSourceProperty] public string SurgeonText { get { return "外科医生"; } }
        [DataSourceProperty] public string EngineerText { get { return "工程师"; } }
        [DataSourceProperty] public string TradeText { get { return "商贸人才"; } }

        public override void RefreshValues()
        {
            base.RefreshValues();
            RefreshList();
        }

        /// <summary>侧边栏点击：切换分类（CommandParameter.Click 传入 0..8）。</summary>
        public void SetSelectedCategory(int index)
        {
            if (index < 0 || index > 8) { return; }
            _selectedCategory = index;
            NotifyCategorySelection();
            RefreshList();
        }

        private void NotifyCategorySelection()
        {
            OnPropertyChanged("IsAllSelected");
            OnPropertyChanged("IsMeleeSelected");
            OnPropertyChanged("IsRangedSelected");
            OnPropertyChanged("IsRidingSelected");
            OnPropertyChanged("IsQuartermasterSelected");
            OnPropertyChanged("IsScoutSelected");
            OnPropertyChanged("IsSurgeonSelected");
            OnPropertyChanged("IsEngineerSelected");
            OnPropertyChanged("IsTradeSelected");
        }

        private void RefreshList()
        {
            _recruits.Clear();
            _selectedRecruit = null;
            OnPropertyChanged("SelectedRecruit");

            if (_service == null)
            {
                _statusText = "招募服务未就绪。";
                _hintText = "";
            _detailText = "";
            _detailCostText = "";
            NotifyTexts();
                return;
            }

            List<Hero> heroes = _service.GetWanderersForWindow(_selectedCategory, _nearbyOnly);
            int count = _service.CompanionCount;
            int limit = _service.CompanionLimit;
            // v0.5：招募走原版对话议价，实际价格由原版按技能/文化决定，
            // 不再显示 MCM 的固定 2000（那是旧直接招募流程的遗留，与实际不符）。
            string costText = "对话中议价";
            bool slotsOk = count < limit;

            for (int i = 0; i < heroes.Count; i++)
            {
                Hero h = heroes[i];
                if (h == null) { continue; }
                string origin = h.StayingInSettlement == null ? "流浪四方" : h.StayingInSettlement.Name.ToString();
                string culture = h.Culture == null ? "未知" : h.Culture.Name.ToString();
                int score = PigeonService.CategoryScore(h, _selectedCategory);
                string detail = "Lv" + h.Level + " · 技能分 " + score + " · 年龄 " + (int)h.Age;
                // 始终可选中（查看属性）；能否招募由交谈按钮判断
                _recruits.Add(new RecruitItemVM(h, this, i,
                    h.Name.ToString(), origin, culture, detail, costText, true));
            }

            _statusText = "类型：" + PigeonService.CategoryName(_selectedCategory)
                + " · 名录 " + heroes.Count + " 人" + (_nearbyOnly ? "（附近）" : "（全图）")
                + " · 同伴 " + count + "/" + limit;
            _hintText = !slotsOk ? "同伴已满，无法招募。"
                : "选中人才后点「交谈招募」——任意城镇的流浪者都能直接对话招募。";
            _detailText = "选择左侧人才查看详情。";
            _detailCostText = "";
            NotifyTexts();
        }

        private void UpdateDetail()
        {
            // 详情区技能网格由 prefab 直接绑定 SelectedRecruit.Skills，这里只更新文字摘要
            if (_selectedRecruit == null)
            {
                _detailText = "从左侧名录中选择一位人才，查看其全部技能。";
                _detailCostText = "";
            }
            else
            {
                // 拆两行：地名/评分一行，费用单独一行（一行塞三段会换行挤在一起）
                _detailText = _selectedRecruit.CultureText + " · 综合评分 " + _selectedRecruit.OverallText;
                _detailCostText = "招募费用：" + _selectedRecruit.CostText;
            }
            OnPropertyChanged("DetailText");
            OnPropertyChanged("DetailCostText");
        }

        private void NotifyTexts()
        {
            OnPropertyChanged("StatusText");
            OnPropertyChanged("HintText");
            OnPropertyChanged("DetailText");
        }

        /// <summary>列表项点击：选中该人才（不直接招募）。</summary>
        public void SelectRecruit(RecruitItemVM item)
        {
            ModLogger.Log("[TownComprehensiveServices] SelectRecruit 触发 item=" + (item == null ? "null" : item.NameText));
            // 清除旧高亮，设置新高亮
            for (int i = 0; i < _recruits.Count; i++) { _recruits[i].IsSelected = false; }
            SelectedRecruit = item;
            if (item != null) { item.IsSelected = true; }
        }

        /// <summary>
        /// 详情区"交谈招募"按钮：走原版流浪者招募对话流程。
        ///
        /// IL 反编译确认（ASSEMBLY_CONFIRMED）：原版招募对话条件 conversation_wanderer_on_condition /
        /// conversation_hero_hire_on_condition 只检查"是流浪者/不是已有同伴/没在别的队伍"，
        /// 并【不】检查是否在当前城镇。因此外地流浪者也能直接对话招募，无需人在本地。
        ///
        /// 任何流浪者：关闭窗口 → 打开原版对话（谈价→入队）。
        /// </summary>
        public void ExecuteRecruitSelected()
        {
            if (_selectedRecruit == null || _selectedRecruit.Hero == null) { return; }

            // 界面已经提示「同伴已满」，按钮也必须真的拦住，不能只靠原版对话条件兜底。
            if (_service != null && _service.CompanionCount >= _service.CompanionLimit)
            {
                InformationManager.DisplayMessage(new InformationMessage("同伴已满，无法继续招募。"));
                return;
            }

            Hero hero = _selectedRecruit.Hero;

            // 已是同伴或已有队伍的，原版对话不会给招募选项，提前提示
            if (hero.IsPlayerCompanion || hero.PartyBelongedTo != null)
            {
                InformationManager.DisplayMessage(new InformationMessage(hero.Name + " 已经在队伍中了。"));
                return;
            }

            try
            {
                RecruitWindow.Hide();
                var playerData = new ConversationCharacterData(CharacterObject.PlayerCharacter, null);
                var heroData = new ConversationCharacterData(hero.CharacterObject, null);
                CampaignMapConversation.OpenConversation(playerData, heroData);
                string where = hero.StayingInSettlement == null ? "流浪四方" : hero.StayingInSettlement.Name.ToString();
                ModLogger.Log("[TownComprehensiveServices] 已打开与流浪者 " + hero.StringId + " 的原版招募对话（" + where + "）");
            }
            catch (System.Exception e)
            {
                ModLogger.Error("打开招募对话失败", e);
                InformationManager.DisplayMessage(new InformationMessage("打开对话失败：" + e.Message));
            }
        }

        public void ExecuteRefresh() { RefreshList(); }
        public void ExecuteClose() { RecruitWindow.Hide(); }
    }
}
