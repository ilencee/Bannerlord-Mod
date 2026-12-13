using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace AutoEquip.Settings
{
    /// <summary>自动装备 MCM 配置（全局设置，所有存档共享）。</summary>
    public class AutoEquipSettings : AttributeGlobalSettings<AutoEquipSettings>
    {
        public override string Id { get { return "AutoEquip_v1"; } }
        public override string DisplayName { get { return "自动装备"; } }
        public override string FolderName { get { return "AutoEquip"; } }
        public override string FormatType { get { return "xml"; } }

        [SettingPropertyBool("启用自动装备", Order = 0, RequireRestart = false,
            HintText = "关闭后菜单入口不显示。开启后通过城镇/营地菜单手动扫描背包并提示替换。")]
        [SettingPropertyGroup("功能")]
        public bool EnableAutoEquip { get; set; } = true;

        [SettingPropertyInteger("最低 Tier 差", 0, 6, Order = 1, RequireRestart = false,
            HintText = "背包物品比当前装备高至少多少 Tier 才提示。0=只要高一档就提示；默认 1。")]
        [SettingPropertyGroup("规则")]
        public int MinTierGap { get; set; } = 1;

        [SettingPropertyInteger("最低品质差", 0, 5, Order = 2, RequireRestart = false,
            HintText = "Tier 相同时，背包物品品质需高至少多少级才提示（Poor=0 … Legendary=5）。0=不比较品质；默认 1。品质顺序：Poor<Inferior<Common<Fine<Masterwork<Legendary。")]
        [SettingPropertyGroup("规则")]
        public int MinQualityGap { get; set; } = 1;

        [SettingPropertyBool("整理武器槽", Order = 3, RequireRestart = false,
            HintText = "扫描主武器/副武器/额外武器/盾等武器槽。")]
        [SettingPropertyGroup("规则")]
        public bool IncludeWeapons { get; set; } = true;

        [SettingPropertyBool("整理防具槽", Order = 4, RequireRestart = false,
            HintText = "扫描头盔/身体/腿/手套/披风槽。")]
        [SettingPropertyGroup("规则")]
        public bool IncludeArmors { get; set; } = true;

        [SettingPropertyBool("整理坐骑槽", Order = 5, RequireRestart = false,
            HintText = "扫描坐骑与马具槽。坐骑价值高，默认关闭，按需开启。")]
        [SettingPropertyGroup("规则")]
        public bool IncludeMounts { get; set; } = false;

        [SettingPropertyBool("详细日志（调试）", Order = 90, RequireRestart = false,
            HintText = "记录每次扫描的候选与替换明细。日志：文档\\Mount and Blade II Bannerlord\\Configs\\ModLogs\\AutoEquip.log。")]
        [SettingPropertyGroup("调试")]
        public bool EnableVerboseLog { get; set; } = false;
    }
}
