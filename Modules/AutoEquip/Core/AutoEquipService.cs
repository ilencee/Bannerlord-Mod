using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using AutoEquip.Settings;

namespace AutoEquip.Core
{
    /// <summary>一次候选替换：把背包里的 BetterItem 装到 Slot，旧装备退回背包。</summary>
    public sealed class EquipSuggestion
    {
        public EquipmentIndex Slot;
        public EquipmentElement Current;
        public EquipmentElement Better;
        public string SlotName;
        public string Reason;
    }

    /// <summary>
    /// 自动装备核心：扫描主角背包与战斗装备槽，找出"更高 Tier/品质"的可替换项，
    /// 玩家确认后执行替换（旧装备回背包，新装备从背包扣除并写入装备槽）。
    /// </summary>
    public static class AutoEquipService
    {
        private static readonly EquipmentIndex[] WeaponSlots =
        {
            EquipmentIndex.Weapon0, EquipmentIndex.Weapon1,
            EquipmentIndex.Weapon2, EquipmentIndex.Weapon3, EquipmentIndex.ExtraWeaponSlot
        };
        private static readonly EquipmentIndex[] ArmorSlots =
        {
            EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Leg,
            EquipmentIndex.Gloves, EquipmentIndex.Cape
        };
        private static readonly EquipmentIndex[] MountSlots =
        {
            EquipmentIndex.Horse, EquipmentIndex.HorseHarness
        };

        public static string SlotDisplayName(EquipmentIndex slot)
        {
            switch (slot)
            {
                case EquipmentIndex.Head: return "头盔";
                case EquipmentIndex.Body: return "身体";
                case EquipmentIndex.Leg: return "腿甲";
                case EquipmentIndex.Gloves: return "手套";
                case EquipmentIndex.Cape: return "披风";
                case EquipmentIndex.Horse: return "坐骑";
                case EquipmentIndex.HorseHarness: return "马具";
                case EquipmentIndex.Weapon0: return "武器1";
                case EquipmentIndex.Weapon1: return "武器2";
                case EquipmentIndex.Weapon2: return "武器3";
                case EquipmentIndex.Weapon3: return "武器4";
                case EquipmentIndex.ExtraWeaponSlot: return "盾/额外";
                default: return slot.ToString();
            }
        }

        /// <summary>
        /// 扫描并生成替换建议（不修改任何数据）。
        /// targetEquipment = 当前界面正在查看的装备集（ActiveEquipment），只改这一套。
        /// 传 null 时回退到 BattleEquipment（无 UI 场景的兜底）。
        /// </summary>
        public static List<EquipSuggestion> Scan(Equipment targetEquipment = null)
        {
            var result = new List<EquipSuggestion>();
            try
            {
                AutoEquipSettings s = AutoEquipSettings.Instance;
                if (s == null || !s.EnableAutoEquip) { return result; }
                Equipment eq = targetEquipment;
                if (eq == null && Hero.MainHero != null) { eq = Hero.MainHero.BattleEquipment; }
                if (eq == null) { return result; }
                ItemRoster bag = PartyBase.MainParty == null ? null : PartyBase.MainParty.ItemRoster;
                if (bag == null) { return result; }

                var slots = new List<EquipmentIndex>();
                if (s.IncludeWeapons) { slots.AddRange(WeaponSlots); }
                if (s.IncludeArmors) { slots.AddRange(ArmorSlots); }
                if (s.IncludeMounts) { slots.AddRange(MountSlots); }

                // 每件背包物品只能分配一次：记录各背包元素已被"预订"的数量。
                // 之前的 bug：同一把鱼叉被武器2/3/4 同时选中，执行时第一件扣掉后其余全失败。
                var usedByIndex = new Dictionary<int, int>();

                foreach (EquipmentIndex slot in slots)
                {
                    EquipmentElement current = eq.GetEquipmentFromSlot(slot);
                    bool slotEmpty = current.IsEmpty || current.Item == null;

                    EquipmentElement best = current;
                    int bestBagIndex = -1;
                    string reason = null;
                    for (int i = 0; i < bag.Count; i++)
                    {
                        ItemRosterElement el = bag.GetElementCopyAtIndex(i);
                        ItemObject item = el.EquipmentElement.Item;
                        if (item == null || el.Amount <= 0) { continue; }
                        int used;
                        if (usedByIndex.TryGetValue(i, out used) && used >= el.Amount) { continue; }
                        if (!Equipment.IsItemFitsToSlot(slot, item)) { continue; }

                        string why;
                        if (slotEmpty)
                        {
                            why = "空槽填充";
                        }
                        else
                        {
                            if (!IsBetter(el.EquipmentElement, current, s, out why)) { continue; }
                        }

                        if (bestBagIndex < 0 || best.IsEmpty || best.Item == null
                            || IsBetter(el.EquipmentElement, best, s, out _))
                        {
                            best = el.EquipmentElement;
                            bestBagIndex = i;
                            reason = why;
                        }
                    }

                    if (reason != null && !best.IsEmpty && bestBagIndex >= 0)
                    {
                        int used;
                        usedByIndex.TryGetValue(bestBagIndex, out used);
                        usedByIndex[bestBagIndex] = used + 1;
                        result.Add(new EquipSuggestion
                        {
                            Slot = slot,
                            SlotName = SlotDisplayName(slot),
                            Current = current,
                            Better = best,
                            Reason = reason
                        });
                        ModLogger.Verbose("候选 " + SlotDisplayName(slot) + "："
                            + (slotEmpty ? "（空）" : current.Item.Name)
                            + " -> " + best.Item.Name + "（" + reason + "）");
                    }
                }
            }
            catch (Exception e)
            {
                ModLogger.Error("扫描装备失败", e);
            }
            return result;
        }

        /// <summary>better 是否明显优于 base。优先级：Tier 差 → 品质差 → 价值。</summary>
        private static bool IsBetter(EquipmentElement better, EquipmentElement baseline,
            AutoEquipSettings s, out string reason)
        {
            reason = null;
            ItemObject a = better.Item;
            ItemObject b = baseline.Item;
            if (a == null || b == null) { return false; }
            if (a == b && SameModifier(better, baseline)) { return false; }

            int tierDiff = (int)a.Tier - (int)b.Tier;
            if (tierDiff >= s.MinTierGap && tierDiff > 0)
            {
                reason = "Tier +" + tierDiff;
                return true;
            }
            if (tierDiff < 0) { return false; } // Tier 更低，不考虑

            // Tier 相同：比品质
            int qualityDiff = QualityOf(better) - QualityOf(baseline);
            if (qualityDiff >= s.MinQualityGap && qualityDiff > 0)
            {
                reason = "品质 +" + qualityDiff;
                return true;
            }
            if (qualityDiff < 0) { return false; }

            // Tier/品质都相同：价值明显更高（>10%）才提示，避免频繁打扰
            if (better.ItemValue > baseline.ItemValue * 1.1f)
            {
                reason = "价值更高";
                return true;
            }
            return false;
        }

        private static bool SameModifier(EquipmentElement x, EquipmentElement y)
        {
            string xs = x.ItemModifier == null ? "" : x.ItemModifier.StringId;
            string ys = y.ItemModifier == null ? "" : y.ItemModifier.StringId;
            return string.Equals(xs, ys, StringComparison.Ordinal);
        }

        private static int QualityOf(EquipmentElement e)
        {
            if (e.ItemModifier == null) { return 0; }
            switch (e.ItemModifier.ItemQuality)
            {
                case ItemQuality.Poor: return 0;
                case ItemQuality.Inferior: return 1;
                case ItemQuality.Common: return 2;
                case ItemQuality.Fine: return 3;
                case ItemQuality.Masterwork: return 4;
                case ItemQuality.Legendary: return 5;
                default: return 0;
            }
        }

        /// <summary>
        /// 执行替换：只改当前界面正在查看的那一套装备（targetEquipment），不动其它两套。
        /// 旧装备退回背包，新装备从背包扣除。
        /// </summary>
        public static int Apply(List<EquipSuggestion> suggestions, Equipment targetEquipment = null)
        {
            int applied = 0;
            if (suggestions == null || suggestions.Count == 0) { return 0; }
            try
            {
                ItemRoster bag = PartyBase.MainParty == null ? null : PartyBase.MainParty.ItemRoster;
                Equipment eq = targetEquipment;
                if (eq == null && Hero.MainHero != null) { eq = Hero.MainHero.BattleEquipment; }
                if (bag == null || eq == null) { return 0; }

                string setName = eq.IsBattle ? "战斗" : eq.IsCivilian ? "日常" : eq.IsStealth ? "潜行" : "装备";
                foreach (EquipSuggestion sug in suggestions)
                {
                    int have = bag.GetItemNumber(sug.Better.Item);
                    if (have <= 0) { ModLogger.Warn("替换取消（背包已无）：" + sug.Better.Item.Name); continue; }

                    EquipmentElement old = eq.GetEquipmentFromSlot(sug.Slot);
                    string oldName = (old.IsEmpty || old.Item == null) ? "（空）" : old.Item.Name.ToString();
                    if (!old.IsEmpty && old.Item != null) { bag.AddToCounts(old, 1); }
                    eq.AddEquipmentToSlotWithoutAgent(sug.Slot, sug.Better);
                    bag.AddToCounts(sug.Better, -1);
                    applied++;

                    EquipmentElement verify = eq.GetEquipmentFromSlot(sug.Slot);
                    ModLogger.Log("已替换[" + setName + "] " + sug.SlotName + "：" + oldName + " -> "
                        + sug.Better.Item.Name + (verify.Item == sug.Better.Item ? "（验证OK）" : "（验证不一致!）"));
                }
            }
            catch (Exception e)
            {
                ModLogger.Error("执行替换失败", e);
            }
            return applied;
        }

    }
}
