using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 大地图左下角常驻任务面板：注入到 MapBar.xml 的 Window/Widget/Children。
    /// 放在 MapBar 导航条上方（MarginBottom=110），不与原版 MapBar 信息干扰。
    /// v2 API + PrefabExtensionFileName（ASSEMBLY_CONFIRMED，UIExtenderEx 3.0.3）。
    /// </summary>
    [PrefabExtension("MapBar", "descendant::Widget[@Id='MapBarScreenCenterScopeTarget']")]
    internal sealed class MapQuestPanelPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type { get { return InsertType.Prepend; } }

        [PrefabExtensionFileName(false)]
        public string Content { get { return "MapQuestPanel"; } }
    }
}
