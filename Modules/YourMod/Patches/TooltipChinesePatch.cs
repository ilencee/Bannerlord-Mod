using HarmonyLib;
using TaleWorlds.Core.ViewModelCollection.Information.RundownTooltip;
using TaleWorlds.Library;

namespace YourMod.Patches
{
    /// <summary>
    /// 修复原版中文语言包缺失的英文提示：
    /// RundownTooltipVM.RefreshExtendText 用 str_map_tooltip_info 生成 "Hold [Alt] for more info."，
    /// 中文包未翻译。这里 Postfix 把 ExtendText 替换成中文。
    /// ASSEMBLY_CONFIRMED：RundownTooltipVM.ExtendText（public get/set，自动属性），
    /// RefreshExtendText() 是设置它的地方。
    /// </summary>
    [HarmonyPatch(typeof(RundownTooltipVM), "RefreshExtendText")]
    public static class TooltipChinesePatch
    {
        static void Postfix(RundownTooltipVM __instance)
        {
            try
            {
                string text = __instance.ExtendText;
                if (string.IsNullOrEmpty(text)) { return; }
                // 原版英文（中文包缺翻译）：Hold [Alt] for more info.
                if (text.IndexOf("Hold", System.StringComparison.OrdinalIgnoreCase) >= 0
                    && text.IndexOf("info", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __instance.ExtendText = "按住 Alt 查看详情";
                }
            }
            catch { }
        }
    }
}
