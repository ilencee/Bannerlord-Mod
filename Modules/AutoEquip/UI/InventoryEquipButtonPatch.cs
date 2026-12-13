using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace AutoEquip.UI
{
    /// <summary>物品栏注入「自动装备」按钮，锚点 CenterPanel（交易/背包/装备模式都存在）。</summary>
    [PrefabExtension("Inventory", "descendant::InventoryCenterPanelWidget[@Id='CenterPanel']/Children/*[last()]")]
    internal sealed class InventoryEquipButtonPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type { get { return InsertType.Append; } }

        [PrefabExtensionFileName(false)]
        public string Content { get { return "InventoryEquipButton"; } }
    }
}
