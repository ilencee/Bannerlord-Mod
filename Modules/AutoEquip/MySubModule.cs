using System;
using Bannerlord.UIExtenderEx;
using TaleWorlds.MountAndBlade;
using AutoEquip.Core;

namespace AutoEquip
{
    /// <summary>自动装备 Mod 入口。UIExtenderEx 注入部队界面按钮；无 Harmony 补丁、无存档。</summary>
    public class MySubModule : MBSubModuleBase
    {
        private UIExtender _uiExtender;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            ModLogger.SessionStart(ModLogger.Version);
            try
            {
                var s = Settings.AutoEquipSettings.Instance;
                if (s != null)
                {
                    ModLogger.Log("设置：启用=" + s.EnableAutoEquip + " Tier差=" + s.MinTierGap
                        + " 品质差=" + s.MinQualityGap + " 武器=" + s.IncludeWeapons
                        + " 防具=" + s.IncludeArmors + " 坐骑=" + s.IncludeMounts);
                }
            }
            catch (Exception e)
            {
                ModLogger.Warn("设置快照读取失败", e);
            }

            try
            {
                _uiExtender = UIExtender.Create("AutoEquip");
                _uiExtender.Register(typeof(MySubModule).Assembly);
                _uiExtender.Enable();
                ModLogger.Log("UIExtenderEx 已注册（部队界面自动装备按钮）");
            }
            catch (Exception e)
            {
                ModLogger.Error("UIExtenderEx 注册失败（按钮将不显示）", e);
            }
        }
    }
}
