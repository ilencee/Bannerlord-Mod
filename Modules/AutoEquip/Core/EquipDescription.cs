using System;
using System.Text;
using TaleWorlds.Core;

namespace AutoEquip.Core
{
    /// <summary>
    /// 把一件装备格式化成「名称 [Tier · 品质] 数值」摘要，供确认弹窗展示新旧对比。
    /// 所有数值走 EquipmentElement 的 GetModified*（含品质加成），与游戏内一致。
    /// </summary>
    public static class EquipDescription
    {
        /// <summary>返回如：精锐帝国长矛 [T4 · 精良] 刺击 78 · 挥砍 54 · 速度 88 · 操控 72 · 值 3200</summary>
        public static string Describe(EquipmentElement e)
        {
            if (e.IsEmpty || e.Item == null) { return "（空）"; }
            ItemObject item = e.Item;

            var sb = new StringBuilder();
            sb.Append(e.GetModifiedItemName() != null ? e.GetModifiedItemName().ToString() : item.Name.ToString());
            sb.Append(" [T").Append((int)item.Tier + 1); // Tier1 枚举=0，显示成 T1 更直观
            string quality = QualityName(e);
            if (quality != null) { sb.Append(" · ").Append(quality); }
            sb.Append("] ");

            string stats = Stats(e, item);
            if (!string.IsNullOrEmpty(stats)) { sb.Append(stats); }
            sb.Append(" · 值 ").Append(e.ItemValue.ToString("N0"));
            return sb.ToString();
        }

        private static string QualityName(EquipmentElement e)
        {
            if (e.ItemModifier == null || e.ItemModifier.ItemQuality == ItemQuality.Common) { return null; }
            try
            {
                return e.ItemModifier.Name != null ? e.ItemModifier.Name.ToString() : e.ItemModifier.StringId;
            }
            catch (Exception) { return null; }
        }

        private static string Stats(EquipmentElement e, ItemObject item)
        {
            try
            {
                ItemObject.ItemTypeEnum t = item.ItemType;
                // 防具：按类型取对应护甲值
                if (t == ItemObject.ItemTypeEnum.HeadArmor) { return "护甲 " + e.GetModifiedHeadArmor(); }
                if (t == ItemObject.ItemTypeEnum.BodyArmor || t == ItemObject.ItemTypeEnum.ChestArmor) { return "护甲 " + e.GetModifiedBodyArmor(); }
                if (t == ItemObject.ItemTypeEnum.LegArmor) { return "护甲 " + e.GetModifiedLegArmor(); }
                if (t == ItemObject.ItemTypeEnum.HandArmor) { return "护甲 " + e.GetModifiedArmArmor(); }
                if (t == ItemObject.ItemTypeEnum.Cape) { return "护甲 +" + e.GetModifiedBodyArmor(); }
                if (t == ItemObject.ItemTypeEnum.HorseHarness) { return "马甲 " + e.GetModifiedMountBodyArmor(); }
                if (t == ItemObject.ItemTypeEnum.Horse)
                {
                    EquipmentElement noHarness = default(EquipmentElement);
                    return "生命 " + e.GetModifiedMountHitPoints()
                        + " · 速度 " + e.GetModifiedMountSpeed(noHarness)
                        + " · 操控 " + e.GetModifiedMountManeuver(noHarness)
                        + " · 冲撞 " + e.GetModifiedMountCharge(noHarness);
                }

                // 武器：遍历所有 usage（一把武器可能有刺/挥两种模式）
                var parts = new StringBuilder();
                var weapons = item.Weapons;
                if (weapons != null && weapons.Count > 0)
                {
                    for (int i = 0; i < weapons.Count; i++)
                    {
                        if (i > 0) { parts.Append(" / "); }
                        var w = weapons[i];
                        if (w.IsMeleeWeapon)
                        {
                            int thrust = e.GetModifiedThrustDamageForUsage(i);
                            int swing = e.GetModifiedSwingDamageForUsage(i);
                            parts.Append("刺 ").Append(thrust).Append(" · 挥 ").Append(swing);
                            parts.Append(" · 速 ").Append(e.GetModifiedThrustSpeedForUsage(i));
                        }
                        else if (w.IsRangedWeapon)
                        {
                            parts.Append("射 ").Append(e.GetModifiedMissileDamageForUsage(i));
                            parts.Append(" · 速 ").Append(e.GetModifiedMissileSpeedForUsage(i));
                        }
                        parts.Append(" · 操 ").Append(e.GetModifiedHandlingForUsage(i));
                    }
                    return parts.ToString();
                }
            }
            catch (Exception ex)
            {
                ModLogger.Verbose("读取装备数值失败：" + item.Name + " | " + ex.Message);
            }
            return "";
        }
    }
}
