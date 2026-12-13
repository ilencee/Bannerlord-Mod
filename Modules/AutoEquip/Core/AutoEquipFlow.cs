using System;
using System.Text;
using TaleWorlds.Core;
using TaleWorlds.Library;
using AutoEquip.Settings;

namespace AutoEquip.Core
{
    /// <summary>UI 入口流程：扫描 → Inquiry 批量确认 → 执行 → 刷新物品栏 UI。含防重入。</summary>
    public static class AutoEquipFlow
    {
        private static bool _confirmPending;

        // 物品栏 mixin 挂载时注册：
        // - _getActiveEquipment：返回当前界面正在查看的装备集（Battle/Civilian/Stealth）；
        // - _refreshInventory：替换后刷新装备槽显示（官方 UpdateCharacterEquipment）。
        private static Func<Equipment> _getActiveEquipment;
        private static Action _refreshInventory;

        public static void RegisterInventory(Func<Equipment> getEquipment, Action refresh)
        {
            _getActiveEquipment = getEquipment;
            _refreshInventory = refresh;
        }
        public static void UnregisterInventory()
        {
            _getActiveEquipment = null;
            _refreshInventory = null;
        }

        private static Equipment CurrentEquipment
        {
            get { return _getActiveEquipment == null ? null : _getActiveEquipment(); }
        }

        public static void OpenScanAndConfirm()
        {
            if (_confirmPending) { return; }
            AutoEquipSettings s = AutoEquipSettings.Instance;
            if (s == null || !s.EnableAutoEquip) { return; }

            Equipment target = CurrentEquipment; // 只处理当前界面那一套
            var suggestions = AutoEquipService.Scan(target);
            if (suggestions == null || suggestions.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "未发现背包里有更高 Tier/品质的可替换装备。"));
                ModLogger.Log("扫描完成：无可替换项");
                return;
            }

            var body = new StringBuilder();
            body.AppendLine("背包中发现 " + suggestions.Count + " 件更好的装备：");
            foreach (EquipSuggestion sug in suggestions)
            {
                body.AppendLine();
                body.AppendLine("【" + sug.SlotName + "】 " + sug.Reason);
                body.AppendLine("  旧：" + EquipDescription.Describe(sug.Current));
                body.AppendLine("  新：" + EquipDescription.Describe(sug.Better));
            }
            body.AppendLine();
            body.AppendLine("确认后替换以上装备，旧装备退回背包。");

            _confirmPending = true;
            try
            {
                InformationManager.ShowInquiry(new InquiryData(
                    "自动装备",
                    body.ToString(),
                    true,
                    true,
                    "全部替换",
                    "取消",
                    () =>
                    {
                        _confirmPending = false;
                        int n = AutoEquipService.Apply(suggestions, target);
                        InformationManager.DisplayMessage(new InformationMessage("已替换 " + n + " 件装备。"));
                        // 刷新物品栏装备槽显示（数据已写入，但 VM 缓存未更新）
                        try
                        {
                            Action refresh = _refreshInventory;
                            if (refresh != null) { refresh(); ModLogger.Log("已刷新物品栏装备显示"); }
                        }
                        catch (Exception e) { ModLogger.Warn("刷新物品栏失败", e); }
                    },
                    () => { _confirmPending = false; }), true);
            }
            catch (Exception e)
            {
                _confirmPending = false;
                ModLogger.Error("弹出确认框失败", e);
            }
        }
    }
}
