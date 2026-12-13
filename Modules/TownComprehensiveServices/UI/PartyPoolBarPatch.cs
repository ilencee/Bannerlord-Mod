using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 部队界面注入「经验池余额」条。
    ///
    /// 插入点：PartyScreenWidget/Children 的最后一个子元素之后，Append。
    ///
    /// ASSEMBLY_CONFIRMED（反编译 Bannerlord.UIExtenderEx.Prefabs2.PrefabComponent.PlaceNodes）：
    ///   InsertType.Append = node.ParentNode.InsertAfter(新节点, node)，
    ///   即「插到匹配节点之后的同级位置」。所以 xpath 必须落到**容器内最后一个子元素**上；
    ///   直接选容器本身会把节点插到容器外面（静默失效）。
    ///
    /// 该层级的父容器是整屏 PartyScreenWidget，Alignment 按屏幕坐标算。
    /// v0.6.1 曾把 xpath 指向顶部标签栏内部并改 Bottom 对齐，实测掉到屏幕底部按钮栏上，
    /// 因此改回根级 + 屏幕绝对坐标（坐标计算写在 PartyPoolBar.xml 注释里）。
    /// </summary>
    [PrefabExtension("PartyScreen", "descendant::PartyScreenWidget[@Id='PartyScreen']/Children/*[last()]")]
    internal sealed class PartyPoolBarPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type { get { return InsertType.Append; } }

        [PrefabExtensionFileName(false)]
        public string Content { get { return "PartyPoolBar"; } }
    }

    /// <summary>
    /// 部队界面底部注入「你将支付 N 经验」行（v0.6.7）。
    ///
    /// 插入点：原版四个变动标签所在 ListPanel 内、`TradeLabelContainer`（「你将支付 N💰」）
    /// 之后的同级位置 —— 于是它正好排在那行的下方，同一套竖排与底板样式。
    ///
    /// 为什么不选整屏根级：这里要的是「嵌进原版那组标签之间」，必须落在 ListPanel 内部，
    /// 根级 Append 会跑到整屏末尾，位置就和金币行无关了。
    ///
    /// xpath 命中校验（离线 XPathCheck 实测）：命中 1 个节点
    ///   Widget Id=TradeLabelContainer，父链 PartyScreenWidget/Children/ListPanel/Children。
    /// </summary>
    [PrefabExtension("PartyScreen", "descendant::PartyScreenWidget[@Id='PartyScreen']/Children/ListPanel"
        + "[Children/Widget[@Id='TradeLabelContainer']]/Children/Widget[@Id='TradeLabelContainer']")]
    internal sealed class PartyXpCostLinePatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type { get { return InsertType.Append; } }

        [PrefabExtensionFileName(false)]
        public string Content { get { return "PartyXpCostLine"; } }
    }
}
