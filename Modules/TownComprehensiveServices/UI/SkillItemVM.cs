using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 技能图标格子 ViewModel（v0.4）。
    /// 对应原版 SkillIconVisualWidget：SkillId=技能 StringId，Value=技能值。
    /// </summary>
    public class SkillItemVM : ViewModel
    {
        private readonly string _skillId;
        private readonly string _nameText;
        private readonly int _value;

        private readonly BasicTooltipViewModel _hint;

        public SkillItemVM(string skillId, string nameText, int value)
        {
            _skillId = skillId;
            _nameText = nameText;
            _value = value;

            // 照抄原版 EncyclopediaSkillVM.RefreshValues（ASSEMBLY_CONFIRMED）：
            // Hint = SkillObject.Name + SkillObject.Description，悬停显示技能介绍。
            // SkillItemVM 的 HintWidget DataSource="{Hint}" 绑定此属性。
            _hint = new BasicTooltipViewModel(() =>
            {
                string text = nameText;
                SkillObject skill = Game.Current == null || Game.Current.ObjectManager == null
                    ? null : Game.Current.ObjectManager.GetObject<SkillObject>(skillId);
                if (skill != null)
                {
                    string name = skill.Name == null ? "" : skill.Name.ToString();
                    string desc = skill.Description == null ? "" : skill.Description.ToString();
                    text = string.IsNullOrEmpty(name) ? nameText : name;
                    if (!string.IsNullOrEmpty(desc)) { text += "\n" + desc; }
                }
                return text;
            });
        }

        /// <summary>悬停技能图标显示的介绍（原版 HintWidget 绑定）。</summary>
        [DataSourceProperty]
        public BasicTooltipViewModel Hint { get { return _hint; } }

        /// <summary>原版 SkillIconVisualWidget 绑定用（如 "OneHanded"）。</summary>
        [DataSourceProperty]
        public string SkillId { get { return _skillId; } }

        [DataSourceProperty]
        public string NameText { get { return _nameText; } }

        [DataSourceProperty]
        public int Value { get { return _value; } }
    }
}
