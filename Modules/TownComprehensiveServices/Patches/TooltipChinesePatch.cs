using HarmonyLib;
using TaleWorlds.Core.ViewModelCollection.Information.RundownTooltip;
using TaleWorlds.Library;

namespace TownComprehensiveServices.Patches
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
                // 只替换确切的原版提示，避免误伤其他含 Hold/info 的文本。
                if (text.IndexOf("Hold [Alt] for more info.", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __instance.ExtendText = "按住 Alt 查看详情";
                }
            }
            catch { }
        }
    }
}
