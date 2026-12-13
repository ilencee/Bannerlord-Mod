using System;
using System.Reflection;
using TaleWorlds.Core;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Library;
using AutoEquip.Core;
using AutoEquip.Settings;

namespace AutoEquip.UI
{
    /// <summary>物品栏「自动装备」按钮的数据源（挂在 SPInventoryVM 上），与部队界面按钮共用流程。</summary>
    [ViewModelMixin]
    public sealed class InventoryEquipMixin : BaseViewModelMixin<SPInventoryVM>
    {
        private static readonly MethodInfo _getActiveEquipmentMethod =
            typeof(SPInventoryVM).GetProperty("ActiveEquipment", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetGetMethod(true);
        private static readonly MethodInfo _updateCharacterEquipmentMethod =
            typeof(SPInventoryVM).GetMethod("UpdateCharacterEquipment", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        public InventoryEquipMixin(SPInventoryVM vm) : base(vm)
        {
            // ActiveEquipment / UpdateCharacterEquipment 在原版是 internal，用反射调用。
            // ActiveEquipment = 玩家此刻查看的那套（战斗/日常/潜行），只改这一套。
            AutoEquipFlow.RegisterInventory(GetActiveEquipment, RefreshCharacterEquipment);
            ModLogger.Log("[自动装备] InventoryEquipMixin 已挂载（物品栏按钮 + 当前装备集/刷新）"
                + " 反射=" + (_getActiveEquipmentMethod != null && _updateCharacterEquipmentMethod != null ? "OK" : "失败"));
        }

        private Equipment GetActiveEquipment()
        {
            try
            {
                if (_getActiveEquipmentMethod == null) { return null; }
                return _getActiveEquipmentMethod.Invoke(ViewModel, null) as Equipment;
            }
            catch (Exception e) { ModLogger.Warn("读取当前装备集失败", e); return null; }
        }

        private void RefreshCharacterEquipment()
        {
            try
            {
                if (_updateCharacterEquipmentMethod != null) { _updateCharacterEquipmentMethod.Invoke(ViewModel, null); }
                else { ViewModel.RefreshValues(); }
            }
            catch (Exception e) { ModLogger.Warn("刷新装备槽失败", e); }
        }

        ~InventoryEquipMixin()
        {
            AutoEquipFlow.UnregisterInventory();
        }

        [DataSourceProperty]
        public bool ShowAutoEquipButton
        {
            get
            {
                AutoEquipSettings s = AutoEquipSettings.Instance;
                return s != null && s.EnableAutoEquip;
            }
        }

        [DataSourceMethod]
        public void ExecuteAutoEquip()
        {
            AutoEquipFlow.OpenScanAndConfirm();
        }

        public override void OnRefresh()
        {
            base.OnRefresh();
            OnPropertyChanged("ShowAutoEquipButton");
        }
    }
}
