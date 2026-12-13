using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 通用交易增强 v0.7：在原版交易界面注入「售卖 / 捐赠」两个 Radio 按钮。
    ///
    /// v2 API（ASSEMBLY_CONFIRMED，UIExtenderEx 3.0.3）：
    /// - Prefabs2.PrefabExtensionInsertPatch 抽象属性 InsertType Type / virtual int Index；
    /// - 内容用 [PrefabExtensionFileName] 指向 GUI/PrefabExtensions/TradeEnhanceToggle.xml（独立文件，Analyzer 可校验）；
    /// - InsertType.Prepend = 插到 xpath 命中节点之前。
    ///
    /// 锚点：TradeLabelContainer（交易标签，CenterPanel 底部居中 MarginBottom=100）。
    /// 用 Prepend 把按钮插到它之前 = 显示在交易标签 / 重置按钮上方，居中。
    /// 只用 @Id 定位（带点属性名 @Command.Click 实测 UIExtenderEx 解析失败）。
    /// </summary>
    [PrefabExtension("Inventory", "descendant::Widget[@Id='TradeLabelContainer']")]
    internal sealed class TradeEnhancePrefabPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type { get { return InsertType.Prepend; } }

        [PrefabExtensionFileName(false)]
        public string Content { get { return "TradeEnhanceToggle"; } }
    }
}
