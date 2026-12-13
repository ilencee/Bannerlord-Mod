using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using YourMod.Core;
using YourMod.Settings;

namespace YourMod.Behaviors
{
    /// <summary>
    /// 部队经验池（全池模式）：全队共享一个经验账户，随存档持久化。
    ///
    /// 第 1 步只做「存储 + 读写接口 + 调试命令」，**不接入任何原版逻辑**：
    /// - 不 patch OnXpChanged，不碰 UpgradeTroop，不影响现有升级行为；
    /// - 本步目标是先证明「池能存住、能加减、读档不丢」，再往上叠逻辑。
    ///
    /// 存档写法沿用 TownServicesBehavior：SyncData + 字符串键 + ref 字段，
    /// 不引入 SaveableTypeDefiner（int 是基础类型，引擎直接序列化，风险最低）。
    /// </summary>
    public class ExperiencePoolBehavior : CampaignBehaviorBase
    {
        private const int CurrentDataVersion = 1;
        private const string DataVersionKey = "YourMod_Pool_DataVersion";
        private const string PoolXpKey = "YourMod_Pool_Xp";

        private int _dataVersion;
        private int _poolXp;

        // 战斗快照：兵种 -> 战前人数。只在战斗中比较，避免把解散/卖兵算成阵亡。
        private readonly Dictionary<CharacterObject, int> _preBattle = new Dictionary<CharacterObject, int>();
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

        /// <summary>当前池余额；无战役时返回 0。</summary>
        public static int CurrentXp
        {
            get { return Instance == null ? 0 : Instance._poolXp; }
        }

        /// <summary>池上限。MCM 配 0 表示不限，此时返回 int.MaxValue。</summary>
        public static int Cap
        {
            get
            {
                TownServicesSettings s = TownServicesSettings.Instance;
                if (s == null || s.ExperiencePoolMax <= 0) { return int.MaxValue; }
                return s.ExperiencePoolMax;
            }
        }

        /// <summary>总开关（MCM）。关闭时上层逻辑应完全退回原版。</summary>
        public static bool IsEnabled
        {
            get
            {
                TownServicesSettings s = TownServicesSettings.Instance;
                return s != null && s.EnableExperiencePool;
            }
        }

        /// <summary>
        /// 加池，返回**实际增加量**（可能因上限而被截断）。
        /// 负数或 0 直接忽略；超过上限的部分丢弃，不改池。
        /// </summary>
        public static int Add(int amount)
        {
            if (Instance == null || amount <= 0) { return 0; }
            return Instance.AddInternal(amount);
        }

        /// <summary>
        /// 扣池。不足时**不扣任何值**并返回 false（不做部分扣除，避免账目半截）。
        /// </summary>
        public static bool TrySpend(int amount)
        {
            if (Instance == null) { return false; }
            if (amount <= 0) { return true; }
            if (Instance._poolXp < amount) { return false; }
            Instance._poolXp -= amount;
            return true;
        }

        /// <summary>
        /// 调试用：把池直接设成指定值（截断到 0..Cap），返回设置后的实际值。
        /// 不碰名册、不入池、不触发任何经验回调 —— 纯粹改账本，方便不打仗也能测升级。
        /// </summary>
        public static int SetTo(int value)
        {
            if (Instance == null) { return 0; }

            int target = value < 0 ? 0 : (value > Cap ? Cap : value);
            int before = Instance._poolXp;
            if (target > before)
            {
                Instance.AddInternal(target - before);
            }
            else if (target < before)
            {
                Instance._poolXp = target;
            }

            int after = Instance._poolXp;
            ModLogger.Log("[经验池] MCM 调试设池 " + before + " -> " + after
                + "（请求 " + value + "，上限 " + Cap + "）");
            return after;
        }

        /// <summary>清零（调试用）。</summary>
        public static void Clear()
        {
            if (Instance != null)
            {
                Instance._poolXp = 0;
                ModLogger.Log("[经验池] 已清零");
            }
        }

        /// <summary>最多扣到 0（阵亡扣回用，不产生负数），返回实际扣除量。</summary>
        public static int DeductUpTo(int amount)
        {
            if (Instance == null || amount <= 0) { return 0; }
            int deduct = Math.Min(amount, Instance._poolXp);
            if (deduct > 0) { Instance._poolXp -= deduct; }
            return deduct;
        }

        // ------------------------------------------------------------------
        // 阵亡扣回
        //
        // 全池模式下经验已离开士兵，原版「人数减少 → 上限下降 → clamp 削掉超额经验」
        // 这条自然损失不会发生。这里按「减员人数 × 该兵种升级成本 × 系数」补扣，
        // 系数 MCM 可调（0 = 死兵不扣，1 = 严格）。
        // ------------------------------------------------------------------

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // 名册里可能残留「没装 Mod 前的真实经验」或「v0.5.x 的镜像值」：
            // 前者迁入池（不能凭空消失），后者直接清零（池已记过账），统一切到池化模型。
            YourMod.Patches.ExperiencePoolRuntime.MigrateExistingXp();
            ModLogger.Log("[经验池] 会话启动完成，当前池=" + CurrentXp + " / " + CapText());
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

                _preBattle.Clear();
                TroopRoster roster = party.MemberRoster;
                for (int i = 0; i < roster.Count; i++)
                {
                    TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                    if (el.Character == null || el.Character.IsHero) { continue; }
                    _preBattle[el.Character] = el.Number;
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

                float ratio = 0.5f;
                TownServicesSettings s = TownServicesSettings.Instance;
                if (s != null) { ratio = s.PoolDeathPenaltyRatio; }
                if (ratio <= 0f) { _preBattle.Clear(); return; }

                MobileParty party = MobileParty.MainParty;
                if (party == null || party.MemberRoster == null) { _preBattle.Clear(); return; }

                TroopRoster roster = party.MemberRoster;
                int penalty = 0;
                int lostAll = 0;

                foreach (KeyValuePair<CharacterObject, int> kv in _preBattle)
                {
                    int now = roster.GetTroopCount(kv.Key);
                    int lost = kv.Value - now;
                    if (lost <= 0) { continue; }

                    int cost = YourMod.Patches.ExperiencePoolRuntime.GetMaxUpgradeXpCost(kv.Key);
                    if (cost <= 0) { continue; }

                    penalty += (int)Math.Round(lost * cost * ratio);
                    lostAll += lost;
                }
                _preBattle.Clear();

                if (penalty <= 0) { return; }

                int deducted = DeductUpTo(penalty);
                ModLogger.Log("[经验池] 阵亡扣回：减员 " + lostAll + " 人，应扣 " + penalty
                    + "，实扣 " + deducted + "（系数 " + ratio + "），池=" + CurrentXp);
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] 阵亡扣回失败", e);
            }
        }

        private int AddInternal(int amount)
        {
            int cap = Cap;
            int before = _poolXp;
            long target = (long)_poolXp + amount;
            if (target > cap) { target = cap; }
            if (target < 0) { target = 0; }
            _poolXp = (int)target;

            int added = _poolXp - before;
            if (added < amount)
            {
                ModLogger.Warn("[经验池] 触及上限 " + (cap == int.MaxValue ? "不限" : cap.ToString())
                    + "，本次只收入 " + added + " / " + amount);
            }
            return added;
        }
    }
}
