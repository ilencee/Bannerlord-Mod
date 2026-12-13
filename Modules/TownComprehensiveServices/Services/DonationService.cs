using TownComprehensiveServices.Core;
using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using Debug = TaleWorlds.Library.Debug;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// 捐赠体系（v0.4 新增）：物资 / 部队 / 俘虏 三类捐赠物，
    /// 回报四项（要人城镇关系、城镇繁荣、家族影响力、部队经验）由玩家选配比。
    ///
    /// 影响对象（社区 Raise Relation 范式）：封地所有要人 + 封地所有者家族；声望归玩家家族。
    /// 关系封顶 MCM 可配（默认 50）。
    ///
    /// 注：物资类物品的完整实现在批次5的通用交易增强（物品栏售卖/捐赠开关）里；
    /// 本服务提供「城镇菜单里的捐赠入口」与统一回报计算，供各捐赠物调用。
    /// </summary>
    public class DonationService
    {
        // 回报配比预设：关系/繁荣/影响力/经验 四项的权重
        public enum Preset { Balanced, Relation, Prosperity, Influence, Experience }

        private static float[] GetWeights(Preset p)
        {
            switch (p)
            {
                case Preset.Relation: return new float[] { 1f, 0f, 0f, 0f };
                case Preset.Prosperity: return new float[] { 0f, 1f, 0f, 0f };
                case Preset.Influence: return new float[] { 0f, 0f, 1f, 0f };
                case Preset.Experience: return new float[] { 0f, 0f, 0f, 1f };
                default: return new float[] { 0.4f, 0.2f, 0.2f, 0.2f }; // Balanced
            }
        }

        public bool IsEnabled()
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return s != null && s.EnableDonation;
        }

        /// <summary>MCM 的整数类型 → 预设。</summary>
        public static Preset PresetFromType(int type)
        {
            switch (type)
            {
                case 1: return Preset.Prosperity;
                case 2: return Preset.Influence;
                case 3: return Preset.Experience;
                case 4: return Preset.Balanced;
                default: return Preset.Relation;
            }
        }

        /// <summary>
        /// 交易捐赠的最终计酬价值：预览与实发必须都走这里。
        /// 旧版只有实发乘了 TradeDonationRewardCount，预览漏乘，倍率非 1 时显示与实发不符。
        /// </summary>
        public static int GetEffectiveDonationValue(int value)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            float count = s == null ? 1f : Math.Max(0f, s.TradeDonationRewardCount);
            double effective = value * (double)count;
            if (effective <= 0d) { return 0; }
            if (effective >= int.MaxValue) { return int.MaxValue; }
            return (int)Math.Floor(effective);
        }

        /// <summary>按显示精度向下取整，保证预览不会高于实际发放。</summary>
        public static float RoundDown(float value, int digits)
        {
            if (value <= 0f) { return 0f; }
            double factor = Math.Pow(10d, digits);
            return (float)(Math.Floor(value * factor) / factor);
        }

        /// <summary>
        /// 交易界面中央大字的捐赠预览文案。
        /// 【关键】这里的算式必须与 GrantRewards 完全一致，否则玩家看到的数字和实发不符。
        /// value = 本次放入"卖出/捐赠"栏的物品按原版成交价合计的价值。
        /// </summary>
        public static string BuildTradeLabel(int value, int rewardType)
        {
            return BuildTradeLabel(value, rewardType, null);
        }

        public static string BuildTradeLabel(int value, int rewardType, Settlement settlement)
        {
            Preset preset = PresetFromType(rewardType);
            int effectiveValue = GetEffectiveDonationValue(value);
            if (value <= 0 || effectiveValue <= 0) { return "捐赠 · 放入物品后显示回报"; }
            return "捐赠 " + effectiveValue + " · " + DescribeRewards(effectiveValue, preset, settlement);
        }

        /// <summary>把一次捐赠的回报描述成具体数字（不发放，只用于 UI 预览）。</summary>
        public static string DescribeRewards(int value, Preset preset)
        {
            return DescribeRewards(value, preset, null);
        }

        public static string DescribeRewards(int value, Preset preset, Settlement settlement)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            if (s == null || value <= 0) { return ""; }

            float[] w = GetWeights(preset);
            List<string> parts = new List<string>();

            // 1) 要人关系：预览受当前城镇关系上限约束，取在场要人中实际可增加的最小值。
            if (w[0] > 0f)
            {
                int gain = (int)Math.Floor(value * s.DonateRelationMult * w[0]);
                if (settlement != null && settlement.Notables != null && gain > 0)
                {
                    // 预览必须和 GrantRewards 一致：每位要人都按 min(gain, 剩余关系空间) 增加。
                    // 旧实现第一位要人直接取 room，会把预览放大到 +room（实际只加 gain）。
                    for (int i = 0; i < settlement.Notables.Count; i++)
                    {
                        Hero notable = settlement.Notables[i];
                        if (notable == null || !notable.IsAlive) { continue; }
                        int room = (int)Math.Floor(s.DonateRelationCap - notable.GetRelationWithPlayer());
                        if (room < 0) { room = 0; }
                        gain = Math.Min(gain, room);
                    }
                }
                if (gain > 0) { parts.Add("每位要人关系 +" + gain); }
            }

            // 2) 城镇繁荣
            if (w[1] > 0f)
            {
                float gain = RoundDown(value * s.DonateProsperityMult * w[1], 1);
                if (gain > 0.05f) { parts.Add("城镇繁荣 +" + gain.ToString("0.#")); }
            }

            // 3) 家族影响力
            if (w[2] > 0f)
            {
                float gain = RoundDown(value * s.DonateInfluenceMult * w[2], 1);
                if (gain > 0.05f) { parts.Add("家族影响力 +" + gain.ToString("0.#")); }
            }

            // 4) 部队经验（按人头发放）
            if (w[3] > 0f)
            {
                int xp = (int)Math.Floor(value * s.DonateXpMult * w[3]);
                if (xp > 0) { parts.Add("每名士兵经验 +" + xp); }
            }

            // 附带：家族声望（固定按价值折算）
            float renown = RoundDown(value * s.DonateRenownMultiplier * 0.01f, 2);
            if (renown > 0.005f) { parts.Add("家族声望 +" + renown.ToString("0.00")); }

            if (parts.Count == 0) { return "无回报（检查 MCM 捐赠倍率是否全为 0）"; }
            return string.Join("、", parts.ToArray());
        }

        /// <summary>
        /// 按捐赠价值与配比发放四项回报。
        /// </summary>
        public void GrantRewards(Settlement settlement, int value, Preset preset, string what)
        {
            if (!IsEnabled() || settlement == null || value <= 0) { return; }
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            float[] w = GetWeights(preset);

            // 1) 要人/城镇关系
            if (w[0] > 0f)
            {
                int gain = (int)Math.Floor(value * s.DonateRelationMult * w[0]);
                if (gain > 0 && settlement.Notables != null)
                {
                    for (int i = 0; i < settlement.Notables.Count; i++)
                    {
                        Hero notable = settlement.Notables[i];
                        if (notable == null || !notable.IsAlive) { continue; }
                        // 封顶：超过上限则只补到上限
                        float cur = notable.GetRelationWithPlayer();
                        if (cur >= s.DonateRelationCap) { continue; }
                        int delta = Math.Min(gain, (int)(s.DonateRelationCap - cur));
                        ChangeRelationAction.ApplyPlayerRelation(notable, delta, true, true);
                    }
                    ModLogger.Log("[TownComprehensiveServices] 捐赠关系 +" + gain + " " + what);
                }
            }

            // 2) 城镇繁荣
            // v0.7.7（P0-4）：1.5.7 的 Town 没有 AddProsperityBonus（Cecil 实测成员只有
            // Prosperity {get; set;} / ProsperityChange {get} / ProsperityChangeExplanation {get}），
            // 旧实现反射找那个不存在的方法 → 永远跳过，「繁荣」预设 100% 白捐。
            // Prosperity 有 public setter，直接赋值即可。
            if (w[1] > 0f)
            {
                float gain = RoundDown(value * s.DonateProsperityMult * w[1], 1);
                if (gain > 0f)
                {
                    // 村庄没有 Town（Prosperity 在绑定的城镇上），按 MCM 承诺"城镇繁荣"的口径，
                    // 落到它所属的城镇，而不是静默不发放。
                    Town target = settlement.Town;
                    if (target == null && settlement.Village != null && settlement.Village.Bound != null)
                    {
                        // ASSEMBLY_CONFIRMED：Village.Bound 返回 Settlement，不是 Town。
                        target = settlement.Village.Bound.Town;
                    }
                    if (target != null) { ApplyProsperity(target, gain); }
                    else
                    {
                        ModLogger.Log("[TownComprehensiveServices] 捐赠繁荣：定居点无城镇可加（" + settlement.Name
                            + "），本次繁荣回报跳过");
                    }
                }
            }

            // 3) 家族影响力
            if (w[2] > 0f)
            {
                float gain = RoundDown(value * s.DonateInfluenceMult * w[2], 1);
                if (gain > 0f && Clan.PlayerClan != null)
                {
                    ChangeClanInfluenceAction.Apply(Clan.PlayerClan, gain);
                    ModLogger.Log("[TownComprehensiveServices] 捐赠影响力 +" + gain.ToString("0.0") + " " + what);
                }
            }

            // 4) 部队经验
            if (w[3] > 0f)
            {
                int xp = (int)Math.Floor(value * s.DonateXpMult * w[3]);
                if (xp > 0 && MobileParty.MainParty != null && MobileParty.MainParty.MemberRoster != null)
                {
                    TroopRoster roster = MobileParty.MainParty.MemberRoster;
                    long totalXp = 0L;
                    for (int i = 0; i < roster.Count; i++)
                    {
                        TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                        if (el.Character == null || el.Number <= 0) { continue; }
                        // 预览写的是「每名士兵经验」，这里必须按人头发放；旧实现每种兵只加一次。
                        long add = (long)xp * el.Number;
                        if (add > int.MaxValue) { add = int.MaxValue; }
                        roster.AddXpToTroop(el.Character, (int)add);
                        totalXp += add;
                    }
                    ModLogger.Log("[TownComprehensiveServices] 捐赠部队经验 每人+" + xp
                        + " 合计+" + totalXp + " " + what);
                }
            }

            // 家族声望（捐赠固定附带，社区范式）
            // P1-6：无家族（极端剧情状态）时跳过，别让 NRE 把上面已发放的回报变成"半途中断"。
            if (Clan.PlayerClan != null)
            {
                float renown = RoundDown(value * s.DonateRenownMultiplier * 0.01f, 2);
                if (renown > 0f) { Clan.PlayerClan.AddRenown(renown, true); }
            }

            InformationManager.DisplayMessage(new InformationMessage(
                "已捐赠" + what + "（价值 " + value + "），回报已按【" + PresetName(preset) + "】方案发放。"));
        }

        private static string PresetName(Preset p)
        {
            switch (p)
            {
                case Preset.Relation: return "关系";
                case Preset.Prosperity: return "繁荣";
                case Preset.Influence: return "影响力";
                case Preset.Experience: return "经验";
                default: return "均衡";
            }
        }

        /// <summary>
        /// 增加城镇繁荣。
        /// ASSEMBLY_CONFIRMED（1.5.7，Mono.Cecil 读取 TaleWorlds.CampaignSystem.dll）：
        ///   Town 只有 property Single Prosperity {get; set;}，**没有** AddProsperityBonus。
        /// 所以这里直接对公开 setter 赋值，不再反射、不再"失败则跳过"。
        /// </summary>
        private static void ApplyProsperity(Town town, float gain)
        {
            if (town == null || gain <= 0f) { return; }
            try
            {
                float before = town.Prosperity;
                float after = before + gain;
                if (after < 0f) { after = 0f; }
                town.Prosperity = after;
                ModLogger.Log("[TownComprehensiveServices] 捐赠繁荣 +" + gain.ToString("0.0")
                    + "（" + before.ToString("0.0") + " → " + town.Prosperity.ToString("0.0") + "）");
            }
            catch (Exception e)
            {
                // 赋值本身理论上不会抛；真抛了也不能中断后面的影响力/经验回报。
                ModLogger.Log("[TownComprehensiveServices] 繁荣回报异常（已跳过，其余回报继续）", e);
            }
        }

        /// <summary>
        /// 捐赠俘虏给城镇地牢：移除俘虏，按数量×单价计价值发回报。
        /// </summary>
        public bool DonatePrisoners(Settlement settlement, Preset preset, out string message)
        {
            message = "";
            if (!IsEnabled() || settlement == null || settlement.Town == null)
            {
                message = "需在城镇内捐赠。";
                return false;
            }
            MobileParty party = MobileParty.MainParty;
            if (party == null || party.PrisonRoster == null || party.PrisonRoster.Count <= 0)
            {
                message = "队伍里没有俘虏。";
                return false;
            }

            // P1-7：原来直接 PrisonRoster.Clear() —— 会把领主/英雄俘虏一起清掉，
            // 他们的 PlayerPrisoner 状态会留在错误值上（可能永久卡住），价值还按人头均一计价。
            // 现在：英雄俘虏一律不动；只捐普通兵，按实际人数计价。
            TroopRoster roster = party.PrisonRoster;
            List<TroopRosterElement> toRemove = new List<TroopRosterElement>();
            int count = 0;
            int value = 0;
            int heroCount = 0;
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            int baseValue = s == null ? 100 : s.DonatePrisonerBaseValue;

            for (int i = 0; i < roster.Count; i++)
            {
                TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                if (el.Character == null || el.Number <= 0) { continue; }
                if (el.Character.IsHero) { heroCount++; continue; }
                toRemove.Add(el);
                count += el.Number;
                value += el.Number * baseValue;
            }

            if (count <= 0)
            {
                message = heroCount > 0
                    ? "队伍里只有英雄俘虏，不能捐献（会打乱其关押状态）。"
                    : "没有可捐的俘虏。";
                return false;
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                roster.RemoveTroop(toRemove[i].Character, toRemove[i].Number);
            }

            GrantRewards(settlement, value, preset, "俘虏×" + count);
            message = "已捐出 " + count + " 名俘虏给当地地牢。"
                + (heroCount > 0 ? "（英雄俘虏 " + heroCount + " 名已保留）" : "");
            ModLogger.Log("[TownComprehensiveServices] 捐赠俘虏 count=" + count + " 保留英雄=" + heroCount
                + " settlement=" + settlement.Name);
            return true;
        }

        /// <summary>
        /// 捐赠部队给驻军或王国：移除士兵，按兵种价值计回报。
        /// </summary>
        public bool DonateTroops(Settlement settlement, Preset preset, bool toKingdom, out string message)
        {
            message = "";
            if (!IsEnabled() || settlement == null)
            {
                message = "需在城镇内捐赠。";
                return false;
            }
            MobileParty party = MobileParty.MainParty;
            if (party == null || party.MemberRoster == null || party.MemberRoster.TotalManCount <= 1)
            {
                message = "队伍里没有可捐的士兵（至少保留 1 人）。";
                return false;
            }

            // 简化：捐出每种普通兵各 1 名（不动英雄）
            int value = 0;
            int donated = 0;
            TroopRoster roster = party.MemberRoster;
            List<CharacterObject> toRemove = new List<CharacterObject>();
            for (int i = 0; i < roster.Count; i++)
            {
                CharacterObject troop = roster.GetCharacterAtIndex(i);
                if (troop == null || troop.IsHero) { continue; }
                if (toRemove.Count >= 5) { break; } // 每次最多 5 名，避免一次清空
                toRemove.Add(troop);
                value += Math.Max(50, troop.Level * 50);
            }
            if (toRemove.Count == 0) { message = "没有可捐的普通士兵。"; return false; }

            for (int i = 0; i < toRemove.Count; i++)
            {
                roster.RemoveTroop(toRemove[i], 1);
                donated++;
            }

            // 王国路径：额外给一点影响力（已在 GrantRewards 的 preset 里可体现）
            GrantRewards(settlement, value, preset, "士兵×" + donated + (toKingdom ? "(王国)" : "(驻军)"));
            message = "已捐出 " + donated + " 名士兵给" + (toKingdom ? "王国军队" : "当地驻军") + "。";
            ModLogger.Log("[TownComprehensiveServices] 捐赠部队 count=" + donated + " kingdom=" + toKingdom);
            return true;
        }
    }
}
