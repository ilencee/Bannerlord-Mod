using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using PartyExperiencePool.Core;
using PartyExperiencePool.Settings;

namespace PartyExperiencePool.Behaviors
{
    /// <summary>
    /// 经验池兼容层。
    ///
    /// 运行时真相源已改为士兵原生的 TroopRosterElement.Xp（见 VirtualXpLedger）。
    /// 本 Behavior 只保留旧版 _poolXp 作为一次性迁移来源：读档后把旧池经验分配回士兵，
    /// 分配不完的余数继续存着并在日志中提示。移除 Mod 后，已迁移的 XP 仍是原生存档数据。
    /// </summary>
    public class ExperiencePoolBehavior : CampaignBehaviorBase
    {
        private const int CurrentDataVersion = 2;
        // 存档键沿用旧模块名，保证从 TownComprehensiveServices 拆出后老存档的经验不丢。
        private const string DataVersionKey = "TownComprehensiveServices_Pool_DataVersion";
        private const string PoolXpKey = "TownComprehensiveServices_Pool_Xp";

        private int _dataVersion;
        // 旧版全局池余额，仅用于迁移到士兵原生 XP；迁移后应为 0。
        private int _poolXp;

        // 战斗快照：兵种 -> 战前(人数, 该栈经验)。只在战斗中比较，避免把解散/卖兵算成阵亡。
        private struct PreBattleSnapshot
        {
            public int Number;
            public int Xp;
        }
        private readonly Dictionary<CharacterObject, PreBattleSnapshot> _preBattle =
            new Dictionary<CharacterObject, PreBattleSnapshot>();
        private bool _battleTracked;
        // 当前正在跟踪的 MapEvent。连续遭遇战时 Started 会高频触发，
        // 用实例比对避免把同一场战斗反复记快照、也避免多事件互相覆盖。
        private MapEvent _trackedEvent;

        /// <summary>
        /// 当前战役的经验池实例。每次进入战役/读档时 RegisterEvents 会刷新。
        /// 静态持有的是"当前实例"，旧实例被覆盖后可被回收，不会跨档串数据
        /// （池值本身存在存档里，不依赖静态字段）。
        /// </summary>
        public static ExperiencePoolBehavior Instance { get; private set; }

        public int PoolXp { get { return _poolXp; } }

        public override void RegisterEvents()
        {
            Instance = this;

            // 阵亡扣回：战斗开始记快照，战斗结束比人数差，按「人数 × 升级成本 × 系数」从池里扣。
            // 只用战斗事件，所以主动解散/卖兵/送人不会扣（那些不经过 MapEvent）。
            CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);

            // 读档/新战役完成后再重建基线（此时 roster 已可用，OnGameStart 时还太早）。
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);

            ModLogger.Log("[经验池] Behavior 已创建，绑定为当前实例（数据在存档，不依赖静态字段）；已订阅战斗事件");
        }

        public override void SyncData(IDataStore dataStore)
        {
            // 防御：SyncData 也可能在 RegisterEvents 之后被别的路径调用，这里再绑一次，
            // 避免出现「读档后 Instance 指向上一份存档的旧实例」导致池值读到 0。
            Instance = this;

            dataStore.SyncData(DataVersionKey, ref _dataVersion);
            dataStore.SyncData(PoolXpKey, ref _poolXp);

            if (dataStore.IsLoading)
            {
                if (_poolXp < 0) { _poolXp = 0; }
                if (_dataVersion < CurrentDataVersion) { _dataVersion = CurrentDataVersion; }
                ModLogger.Log("[经验池] 读档完成：池=" + _poolXp + " 存档版本=" + _dataVersion);
            }
            else
            {
                if (_poolXp < 0) { _poolXp = 0; }
                _dataVersion = CurrentDataVersion;
                ModLogger.Log("[经验池] 写档完成：池=" + _poolXp);
            }
        }

        // ------------------------------------------------------------------
        // 静态读写入口（供后续补丁、UI、调试命令使用）
        // ------------------------------------------------------------------

        /// <summary>尚未迁移到士兵身上的旧池余额（正常情况下应为 0）。</summary>
        public static int LegacyUnrealizedXp
        {
            get { return Instance == null ? 0 : Instance._poolXp; }
        }

        /// <summary>消费一部分旧池余额，返回实际消费量。</summary>
        public static int ConsumeLegacyXp(int amount)
        {
            if (Instance == null || amount <= 0) { return 0; }
            int used = Math.Min(amount, Instance._poolXp);
            Instance._poolXp -= used;
            return used;
        }

        /// <summary>当前可见经验：士兵原生经验 + 未迁移旧池余数。</summary>
        public static int CurrentXp
        {
            get
            {
                if (Instance == null) { return 0; }
                long total = VirtualXpLedger.GetAvailableXp(null, VirtualXpLedger.MainRoster)
                    + (long)Instance._poolXp;
                if (total >= int.MaxValue) { return int.MaxValue; }
                return (int)total;
            }
        }

        /// <summary>池上限。MCM 配 0 表示不限，此时返回 int.MaxValue。</summary>
        public static int Cap
        {
            get
            {
                PartyExperiencePoolSettings s = PartyExperiencePoolSettings.Instance;
                if (s == null || s.ExperiencePoolMax <= 0) { return int.MaxValue; }
                return s.ExperiencePoolMax;
            }
        }

        /// <summary>总开关（MCM）。关闭时上层逻辑应完全退回原版。</summary>
        public static bool IsEnabled
        {
            get
            {
                PartyExperiencePoolSettings s = PartyExperiencePoolSettings.Instance;
                return s != null && s.EnableExperiencePool;
            }
        }

        /// <summary>把经验加到士兵身上，返回实际增加量。</summary>
        public static int Add(int amount)
        {
            if (amount <= 0) { return 0; }
            return VirtualXpLedger.AddXp(VirtualXpLedger.MainRoster, amount);
        }

        /// <summary>从士兵经验里扣除；不足时不修改任何值。</summary>
        public static bool TrySpend(int amount)
        {
            if (amount <= 0) { return true; }
            TroopRoster roster = VirtualXpLedger.MainRoster;
            int native = VirtualXpLedger.GetAvailableXp(null, roster);
            if (native >= amount) { return VirtualXpLedger.DeductXp(roster, amount) >= amount; }

            int needLegacy = amount - native;
            if (native > 0) { VirtualXpLedger.DeductXp(roster, native); }
            int usedLegacy = ConsumeLegacyXp(needLegacy);
            if (usedLegacy < needLegacy)
            {
                // 旧池不足时不要留下半截扣款：把已扣的原生经验退回。
                VirtualXpLedger.AddXp(roster, native, true);
                if (Instance != null) { Instance._poolXp += usedLegacy; }
                return false;
            }
            return true;
        }

        /// <summary>调试用：把全队经验设成指定值。</summary>
        public static int SetTo(int value)
        {
            int target = value < 0 ? 0 : (value > Cap ? Cap : value);
            int before = CurrentXp;
            if (Instance != null) { Instance._poolXp = 0; }
            int after = VirtualXpLedger.SetTotalXp(VirtualXpLedger.MainRoster, target);
            ModLogger.Log("[经验池] MCM 调试设池 " + before + " -> " + after
                + "（请求 " + value + "，上限 " + Cap + "）");
            return after;
        }

        /// <summary>清零（调试用）。</summary>
        public static void Clear()
        {
            if (Instance != null) { Instance._poolXp = 0; }
            VirtualXpLedger.ClearXp(VirtualXpLedger.MainRoster);
            ModLogger.Log("[经验池] 已清零（旧池余数与士兵经验均已清）");
        }

        /// <summary>最多扣到 0（阵亡扣回用），返回实际扣除量。</summary>
        public static int DeductUpTo(int amount)
        {
            if (amount <= 0) { return 0; }
            TroopRoster roster = VirtualXpLedger.MainRoster;
            int deducted = VirtualXpLedger.DeductXp(roster, amount);
            if (deducted < amount) { deducted += ConsumeLegacyXp(amount - deducted); }
            return deducted;
        }

        // ------------------------------------------------------------------
        // 阵亡扣回：按「减员人数 × 该兵种升级成本 × 系数」从士兵原生经验里扣。
        // 系数 MCM 可调（0 = 死兵不扣，1 = 严格）。
        // ------------------------------------------------------------------

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            if (!IsEnabled)
            {
                ModLogger.Verbose("[经验池] 已关闭，跳过旧池迁移，士兵经验保持原样");
                return;
            }

            if (_poolXp > 0)
            {
                TroopRoster roster = VirtualXpLedger.MainRoster;
                int moved = VirtualXpLedger.MigrateLegacyXp(roster, _poolXp);
                _poolXp -= moved;
                ModLogger.Log("[经验池] 旧池迁移：分配 " + moved + " 到士兵，剩余未兑现 " + _poolXp);
            }
            if (_dataVersion < CurrentDataVersion) { _dataVersion = CurrentDataVersion; }

            ModLogger.Log("[经验池] 会话启动完成，可汇总经验=" + CurrentXp + " / " + CapText());
        }

        private static string CapText()
        {
            int cap = Cap;
            return cap == int.MaxValue ? "不限" : cap.ToString();
        }

        private void OnMapEventStarted(MapEvent mapEvent, PartyBase attackerParty, PartyBase defenderParty)
        {
            try
            {
                // 连续遭遇战里 Started 会高频触发（实测 0.5 秒一次），
                // 同一场战斗只记一次快照，且不打日志（否则刷屏把有效信息冲掉）。
                if (mapEvent != null && ReferenceEquals(_trackedEvent, mapEvent)) { return; }

                MobileParty party = MobileParty.MainParty;
                if (party == null || party.MemberRoster == null) { return; }

                // 只有玩家参战的 MapEvent 才值得快照。旧实现会接受任意 NPC 对 NPC 的事件，
                // 从而覆盖玩家正在进行的战斗记录，导致阵亡扣回错乱。
                if (mapEvent == null || mapEvent.InvolvedParties == null) { return; }
                bool playerInvolved = false;
                foreach (PartyBase involved in mapEvent.InvolvedParties)
                {
                    if (involved == party.Party) { playerInvolved = true; break; }
                }
                if (!playerInvolved) { return; }

                _preBattle.Clear();
                TroopRoster roster = party.MemberRoster;
                for (int i = 0; i < roster.Count; i++)
                {
                    TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                    if (el.Character == null || el.Character.IsHero) { continue; }
                    _preBattle[el.Character] = new PreBattleSnapshot { Number = el.Number, Xp = el.Xp };
                }
                _trackedEvent = mapEvent;
                _battleTracked = true;
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] 战斗快照失败", e);
            }
        }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            try
            {
                if (!_battleTracked) { return; }
                // 只处理我们跟踪的那一场；其它事件（NPC 互相打）直接忽略。
                if (mapEvent != null && _trackedEvent != null && !ReferenceEquals(_trackedEvent, mapEvent)) { return; }

                _trackedEvent = null;
                _battleTracked = false;

                if (!IsEnabled) { _preBattle.Clear(); return; }

                PartyExperiencePoolSettings s = PartyExperiencePoolSettings.Instance;
                int mode = s == null ? 0 : s.DeathXpMode;
                if (mode < 0 || mode > 2) { mode = 0; }
                if (mode == 0) { _preBattle.Clear(); return; } // 原版不干预

                MobileParty party = MobileParty.MainParty;
                if (party == null || party.MemberRoster == null) { _preBattle.Clear(); return; }
                TroopRoster roster = party.MemberRoster;

                if (mode == 1)
                {
                    ApplyDeathPenalty(roster, s == null ? 0f : s.PoolDeathPenaltyRatio);
                }
                else
                {
                    ApplyDeathInheritance(roster);
                }
                _preBattle.Clear();
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] 阵亡经验处理失败", e);
            }
        }

        /// <summary>模式1：按「减员人数 × 该兵种升级成本 × 系数」从存活士兵经验中扣回。</summary>
        private void ApplyDeathPenalty(TroopRoster roster, float ratio)
        {
            if (ratio <= 0f) { return; }
            int penalty = 0;
            int lostAll = 0;
            foreach (KeyValuePair<CharacterObject, PreBattleSnapshot> kv in _preBattle)
            {
                int now = roster.GetTroopCount(kv.Key);
                int lost = kv.Value.Number - now;
                if (lost <= 0) { continue; }
                int cost = PartyExperiencePool.Patches.ExperiencePoolRuntime.GetMaxUpgradeXpCost(kv.Key);
                if (cost <= 0) { continue; }
                penalty += (int)Math.Round(lost * cost * ratio);
                lostAll += lost;
            }
            if (penalty <= 0) { return; }
            int deducted = DeductUpTo(penalty);
            ModLogger.Log("[经验池] 阵亡扣回：减员 " + lostAll + " 人，应扣 " + penalty
                + "，实扣 " + deducted + "（系数 " + ratio + "），池=" + CurrentXp);
        }

        /// <summary>
        /// 模式2：兵种整栈打光时，把战前该栈的经验抢救出来，撒回仍存活的士兵。
        /// 单个士兵战死但栈还在的情况不处理——原版本来就把经验留在栈上，无需干预。
        /// </summary>
        private void ApplyDeathInheritance(TroopRoster roster)
        {
            long recovered = 0;
            int wipedStacks = 0;
            foreach (KeyValuePair<CharacterObject, PreBattleSnapshot> kv in _preBattle)
            {
                if (kv.Value.Number <= 0 || kv.Value.Xp <= 0) { continue; }
                int now = roster.GetTroopCount(kv.Key);
                if (now > 0) { continue; } // 栈还在，经验本就留在栈上

                recovered += kv.Value.Xp;
                wipedStacks++;
            }
            if (recovered <= 0) { return; }

            // 撒回存活士兵：AddXp 内部按调度上限与写入规则分配到各栈。
            int cap = Cap;
            long toAdd = recovered;
            if (cap > 0 && cap != int.MaxValue && toAdd > cap) { toAdd = cap; }
            int added = VirtualXpLedger.AddXp(roster, (int)Math.Min(toAdd, int.MaxValue));
            ModLogger.Log("[经验池] 阵亡继承：整栈打光 " + wipedStacks + " 个，抢救 " + recovered
                + "，实际撒回 " + added + "，池=" + CurrentXp);
        }
    }
}
