using YourMod.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using YourMod.Settings;

// 注意：IDataStore 位于 TaleWorlds.CampaignSystem 命名空间，
// 而非 TaleWorlds.SaveSystem（后者是 SaveableTypeDefiner / SaveableField 所在）。

namespace YourMod.Behaviors
{
    /// <summary>
    /// 承载需要随存档持久化的数据，并驱动定时逻辑：
    /// - DataVersion / BankBalances：银行存款（key = Hero.StringId）。
    /// - Loans / BorrowedFunds：贷款记录（分隔符字符串）与「剩余本金」镜像。
    /// - PendingRecruits：**已废弃**（v0.7.1 删流程 / v0.7.7 清数据），字段仅保留旧档结构兼容。
    ///
    /// v0.3 起诊所改为瞬间治疗、招募取消冷却，ClinicCooldowns 与 LastRecruitTime 不再写入存档。
    /// 时间统一用 float 绝对小时（CampaignTime.Now.ToHours）存储，
    /// 避免 CampaignTime struct 在不同版本间序列化行为差异。
    /// </summary>
    public class TownServicesBehavior : CampaignBehaviorBase
    {
        // 当前存档结构版本。v0.3 移除冷却字段(2→3)；v0.4 增加工坊模式/贷款/借入资金(3→4)。
        private const int CurrentDataVersion = 4;

        private const string DataVersionKey = "TownServices_DataVersion";
        private const string BankBalancesKey = "TownServices_BankBalances";
        private const string PendingRecruitsKey = "TownServices_PendingRecruits";
        private const string WorkshopModesKey = "TownServices_WorkshopModes";
        // 贷款记录：为避免自定义类型存档风险，用 唯一ID -> 分隔符字符串 存储。
        private const string LoansKey = "TownServices_Loans";
        // 借入资金：heroId -> 未偿借入本金（额度评估时剔除，防套利）。
        private const string BorrowedFundsKey = "TownServices_BorrowedFunds";
        // v0.7.1：从任务面板交谈过的委托人。任务奖励倍率只对这批人发起的任务生效。
        private const string TaskBoardGiversKey = "TownServices_TaskBoardGivers";

        public int DataVersion { get; private set; } = 0;

        public Dictionary<string, int> BankBalances { get; private set; } = new Dictionary<string, int>();

        public Dictionary<string, float> PendingRecruits { get; private set; } = new Dictionary<string, float>();

        public Dictionary<string, int> WorkshopModes { get; private set; } = new Dictionary<string, int>();

        // key = 贷款唯一ID（自增字符串），value = 以 '|' 分隔的字段串：
        // borrowerId|principal|remainingPeriods|ratePerPeriod|nextPayHour|overduePrincipal|totalPenalty
        public Dictionary<string, string> Loans { get; private set; } = new Dictionary<string, string>();

        public Dictionary<string, int> BorrowedFunds { get; private set; } = new Dictionary<string, int>();

        public Dictionary<string, bool> TaskBoardGivers { get; private set; } = new Dictionary<string, bool>();

        /// <summary>记录“从任务面板交谈过”的委托人（写入存档）。</summary>
        public void MarkTaskBoardGiver(string heroId)
        {
            if (string.IsNullOrEmpty(heroId)) { return; }
            TaskBoardGivers[heroId] = true;
            _taskBoardGivers = TaskBoardGivers;
        }

        public bool IsTaskBoardGiver(string heroId)
        {
            return !string.IsNullOrEmpty(heroId) && TaskBoardGivers != null && TaskBoardGivers.ContainsKey(heroId);
        }

        // 供 SyncData 使用的底层字段（引擎要求 ref 字段而非属性）。
        private int _dataVersion = 0;
        private Dictionary<string, int> _bankBalances = new Dictionary<string, int>();
        private Dictionary<string, float> _pendingRecruits = new Dictionary<string, float>();
        private Dictionary<string, int> _workshopModes = new Dictionary<string, int>();
        private Dictionary<string, string> _loans = new Dictionary<string, string>();
        private Dictionary<string, int> _borrowedFunds = new Dictionary<string, int>();
        private Dictionary<string, bool> _taskBoardGivers = new Dictionary<string, bool>();

        private bool _menusRegistered;

        public override void RegisterEvents()
        {
            // 每日计息 + 工坊维护费 + 贷款结算。
            // v0.7.7（P1-5）：v0.7.1 已删掉「赶路到达」的招募流程，小时 tick 没有别的事可做，
            // 不再订阅 HourlyTickEvent —— 旧存档里残留的 PendingRecruits 会在读档时清空（见 SyncData）。
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);

            // v0.4 修复（依据 TaleWorlds 官方论坛 + Fourberie 等成熟 Mod 范式）：
            // 菜单选项必须在原版 "town" 等 GameMenu 创建之后才能挂接；
            // 在 OnGameStart 里直接注册太早（原版 PlayerTownVisitCampaignBehavior 可能还没建菜单），
            // 导致"注册成功"但游戏内看不到。改用 OnSessionLaunchedEvent（晚于原版菜单创建）。
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.OnAfterSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);

            ModLogger.Log("TownServicesBehavior.RegisterEvents 已订阅 DailyTick / OnSessionLaunched(+After)");
        }

        /// <summary>
        /// 会话启动时注册商业街菜单（成熟 Mod 范式，晚于原版菜单创建）。
        /// 用 _menusRegistered 保证只注册一次（OnSessionLaunched 与 OnAfter 都可能触发）。
        /// </summary>
        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            try
            {
                if (_menusRegistered || starter == null)
                {
                    ModLogger.Log("OnSessionLaunched 跳过（重复或 starter 空）registered=" + _menusRegistered);
                    return;
                }
                YourMod.Menus.CommercialStreetMenus.RegisterMenus(starter);
                _menusRegistered = true;
                ModLogger.Log("OnSessionLaunched 商业街菜单注册完成");
                YourMod.Menus.CommercialStreetMenus.DumpGameMenus("SessionLaunched");
            }
            catch (Exception e)
            {
                ModLogger.Error("OnSessionLaunched 菜单注册失败", e);
            }
        }

        public override void SyncData(IDataStore dataStore)
        {
            ModLogger.Log("[YourMod] TownServicesBehavior.SyncData (isLoading=" + dataStore.IsLoading + ")");

            dataStore.SyncData(DataVersionKey, ref _dataVersion);
            dataStore.SyncData(BankBalancesKey, ref _bankBalances);
            dataStore.SyncData(PendingRecruitsKey, ref _pendingRecruits);
            dataStore.SyncData(WorkshopModesKey, ref _workshopModes);
            dataStore.SyncData(LoansKey, ref _loans);
            dataStore.SyncData(BorrowedFundsKey, ref _borrowedFunds);
            dataStore.SyncData(TaskBoardGiversKey, ref _taskBoardGivers);

            if (dataStore.IsLoading)
            {
                // 旧档缺少新字段时，SyncData 不会改动初始值，这里保证非空。
                if (_bankBalances == null) { _bankBalances = new Dictionary<string, int>(); }
                if (_pendingRecruits == null) { _pendingRecruits = new Dictionary<string, float>(); }
                if (_workshopModes == null) { _workshopModes = new Dictionary<string, int>(); }
                if (_loans == null) { _loans = new Dictionary<string, string>(); }
                if (_borrowedFunds == null) { _borrowedFunds = new Dictionary<string, int>(); }
                if (_taskBoardGivers == null) { _taskBoardGivers = new Dictionary<string, bool>(); }

                // v0.7.7（P1-5）：v0.7.1 起「赶路到达」招募已删除，但旧档里可能还有待办条目。
                // 若继续保留，一旦以后有人重新接上处理逻辑，旧档会突然冒出一批同伴（可能超上限）。
                // 这里在读档时一次性清空，并记一条日志，行为可追溯。
                if (_pendingRecruits.Count > 0)
                {
                    ModLogger.Log("[YourMod] 清除废弃的赶路招募队列 " + _pendingRecruits.Count
                        + " 条（该流程已于 v0.7.1 移除，不会自动入队）");
                    _pendingRecruits.Clear();
                }

                if (_dataVersion < CurrentDataVersion)
                {
                    ModLogger.Log("[YourMod] 存档版本 " + _dataVersion + " 升级到 " + CurrentDataVersion);
                    _dataVersion = CurrentDataVersion;
                }

                DataVersion = _dataVersion;
                BankBalances = _bankBalances;
                PendingRecruits = _pendingRecruits;
                WorkshopModes = _workshopModes;
                Loans = _loans;
                BorrowedFunds = _borrowedFunds;
                TaskBoardGivers = _taskBoardGivers;
            }
            else
            {
                _dataVersion = CurrentDataVersion;
                _bankBalances = BankBalances ?? new Dictionary<string, int>();
                _pendingRecruits = PendingRecruits ?? new Dictionary<string, float>();
                _workshopModes = WorkshopModes ?? new Dictionary<string, int>();
                _loans = Loans ?? new Dictionary<string, string>();
                _borrowedFunds = BorrowedFunds ?? new Dictionary<string, int>();
                _taskBoardGivers = TaskBoardGivers ?? new Dictionary<string, bool>();
            }
        }

        // ------------------------------------------------------------------
        // 每日结算：银行计息 + 硬保护维持费
        // ------------------------------------------------------------------

        private void OnDailyTick()
        {
            // P0-5：DailyTickEvent 是全游戏共享的链。这里漏一个异常出去，
            // 同一次 tick 里后续 Mod 的每日逻辑都会被跳过（比本 Mod 失效严重得多）。
            // 所以：整段兜底 + 每个步骤单独兜底 + MCM 设置判空，三层都不许漏。
            try
            {
                if (Campaign.Current == null) { return; }

                TownServicesSettings s = TownServicesSettings.Instance;
                if (s == null) { return; }   // MCM 未初始化 / 加载失败 / 被禁用

                SafeRun("银行计息", ApplyBankInterest);
                SafeRun("工坊维护费", ApplyWorkshopMaintenance);

                if (s.EnableBank)
                {
                    if (_loanService == null) { _loanService = new YourMod.Services.LoanService(); }
                    SafeRun("贷款结算", _loanService.DailyTick);
                }
            }
            catch (Exception e)
            {
                ModLogger.Error("[YourMod] 每日结算整体异常（已拦截，不污染全局 tick）", e);
            }
        }

        /// <summary>单步兜底：一个步骤失败不影响同一天其它步骤，更不影响其它 Mod。</summary>
        private static void SafeRun(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                ModLogger.Error("[YourMod] 每日结算步骤失败：" + what + "（已跳过）", e);
            }
        }

        private YourMod.Services.LoanService _loanService;

        /// <summary>
        /// 实际利率 = 基准利率 × 经济系数。
        /// 社区范式（Xorberax）：繁荣/忠诚高 → 利率低；动荡 → 利率高。
        /// 银行全大陆统一，故取全境已探明城镇的平均值。取不到数据时退回基准利率。
        /// ASSEMBLY_CONFIRMED：Town.Prosperity / Town.Loyalty 均为 float 属性。
        /// </summary>
        private float GetEffectiveInterestRate()
        {
            TownServicesSettings s = TownServicesSettings.Instance;
            if (s == null) { return 0f; }
            float baseRate = s.BankInterestRate;
            if (!s.BankDynamicInterest || baseRate <= 0f) { return baseRate; }

            float totalProsperity = 0f;
            float totalLoyalty = 0f;
            int townCount = 0;
            for (int i = 0; i < Settlement.All.Count; i++)
            {
                Town t = Settlement.All[i] == null ? null : Settlement.All[i].Town;
                if (t == null) { continue; }
                totalProsperity += t.Prosperity;
                totalLoyalty += t.Loyalty;
                townCount++;
            }
            if (townCount == 0) { return baseRate; }

            float avgProsperity = totalProsperity / townCount;
            float avgLoyalty = totalLoyalty / townCount;

            // 经济健康度 0~1：繁荣基准 5000、忠诚基准 50 映射； clamp 到 [0.5,1.5] 防极端
            float prosperityFactor = Math.Max(0f, Math.Min(1f, avgProsperity / 5000f));
            float loyaltyFactor = Math.Max(0f, Math.Min(1f, avgLoyalty / 50f));
            float health = (prosperityFactor + loyaltyFactor) * 0.5f; // 0(动荡) ~ 1(繁荣)
            float multiplier = 1.5f - health; // 动荡 1.5x，繁荣 0.5x
            multiplier = Math.Max(0.5f, Math.Min(1.5f, multiplier));

            return baseRate * multiplier;
        }

        private void ApplyBankInterest()
        {
            TownServicesSettings s = TownServicesSettings.Instance;
            if (s == null || !s.EnableBank) { return; }

            float rate = GetEffectiveInterestRate();
            if (rate <= 0f || BankBalances == null || BankBalances.Count == 0) { return; }
            ModLogger.Log("[YourMod] 银行今日利率=" + rate.ToString("0.0000"));

            // 遍历快照，避免在遍历字典时改值引发版本检查异常。
            List<string> ids = new List<string>(BankBalances.Keys);
            for (int i = 0; i < ids.Count; i++)
            {
                string heroId = ids[i];
                int balance;
                if (!BankBalances.TryGetValue(heroId, out balance) || balance <= 0) { continue; }

                Hero hero = Hero.FindFirst(h => h != null && h.StringId == heroId);
                if (hero == null || !hero.IsAlive) { continue; }

                int interest = (int)Math.Floor(balance * rate);
                if (interest > 0)
                {
                    BankBalances[heroId] = balance + interest;
                    ModLogger.Log("[YourMod] 银行计息 hero=" + heroId + " +" + interest);
                }
            }

            _bankBalances = BankBalances;
        }

        private void ApplyWorkshopMaintenance()
        {
            TownServicesSettings s = TownServicesSettings.Instance;
            if (s == null) { return; }
            if (!s.EnableWorkshopProtection) { return; }
            if (s.WorkshopProtectionMode != 1) { return; }

            Hero mainHero = Hero.MainHero;
            if (mainHero == null || mainHero.OwnedWorkshops == null) { return; }

            int workshopCount = mainHero.OwnedWorkshops.Count;
            if (workshopCount <= 0) { return; }

            int cost = workshopCount * s.WorkshopProtectionDailyCost;
            if (cost <= 0) { return; }

            if (mainHero.Gold >= cost)
            {
                mainHero.Gold -= cost;
                ModLogger.Log("[YourMod] 工坊硬保护维持费 -" + cost + "，工坊数=" + workshopCount);
            }
            else
            {
                // 金币不足：当天不扣费并提示，不修改玩家的 MCM 设置。
                InformationManager.DisplayMessage(new InformationMessage(
                    "工坊硬保护维持费不足，今日保护免费顺延。请准备 " + cost + " 第纳尔。"));
                ModLogger.Log("[YourMod] 工坊硬保护维持费不足，跳过本次扣费");
            }
        }

        // ------------------------------------------------------------------
        // v0.7.7（P1-5）：原来的 OnHourlyTick + CompleteRecruit（赶路到达自动入队）已整体删除。
        // 该流程在 v0.7.1 就换成了「对话中即时招募」，但处理逻辑一直留着 ——
        // 旧存档里的待办条目会在某个整点突然把流浪者塞进队伍、绕过同伴上限校验。
        // 现在改为：不再订阅 HourlyTick，读档时清空 PendingRecruits（见 SyncData）。
        // 注意：PendingRecruits 字段仍保留序列化（旧档结构不变），PigeonService 用它过滤"已在途中的人"，
        // 清空后该过滤为无操作，不影响新流程。
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // 供服务层调用的读写接口
        // ------------------------------------------------------------------

        public int GetBalance(string heroId)
        {
            int value;
            if (heroId != null && BankBalances != null && BankBalances.TryGetValue(heroId, out value))
            {
                return value;
            }
            return 0;
        }

        public void SetBalance(string heroId, int value)
        {
            if (heroId == null || BankBalances == null) { return; }
            BankBalances[heroId] = value;
            _bankBalances = BankBalances;
        }

        // v0.7.7（P1-5）：AddPendingRecruit 已删除 —— 队列不再有人消费，写入只会留下永不过期的脏数据。

        // ---- v0.4 新增：工坊模式 ----
        public int GetWorkshopMode(string settlementId)
        {
            int value;
            if (settlementId != null && WorkshopModes != null && WorkshopModes.TryGetValue(settlementId, out value)) { return value; }
            return -1; // -1 表示未记录，调用方按 MCM 默认模式处理
        }

        public void SetWorkshopMode(string settlementId, int mode)
        {
            if (settlementId == null || WorkshopModes == null) { return; }
            WorkshopModes[settlementId] = mode;
            _workshopModes = WorkshopModes;
        }

        // ---- v0.4 新增：借入资金（额度评估用） ----
        public int GetBorrowedFunds(string heroId)
        {
            int value;
            if (heroId != null && BorrowedFunds != null && BorrowedFunds.TryGetValue(heroId, out value)) { return value; }
            return 0;
        }

        public void SetBorrowedFunds(string heroId, int amount)
        {
            if (heroId == null || BorrowedFunds == null) { return; }
            if (amount <= 0) { BorrowedFunds.Remove(heroId); }
            else { BorrowedFunds[heroId] = amount; }
            _borrowedFunds = BorrowedFunds;
        }

        // ---- v0.4 新增：贷款记录（字符串序列化，规避自定义类型存档风险） ----
        public string GetLoan(string loanId)
        {
            string value;
            if (loanId != null && Loans != null && Loans.TryGetValue(loanId, out value)) { return value; }
            return null;
        }

        public void SetLoan(string loanId, string data)
        {
            if (loanId == null || Loans == null) { return; }
            if (string.IsNullOrEmpty(data)) { Loans.Remove(loanId); }
            else { Loans[loanId] = data; }
            _loans = Loans;
        }

        public List<KeyValuePair<string, string>> GetAllLoans()
        {
            return Loans == null ? new List<KeyValuePair<string, string>>() : new List<KeyValuePair<string, string>>(Loans);
        }

        public int GetNextLoanId()
        {
            int max = 0;
            if (Loans != null)
            {
                foreach (string key in Loans.Keys)
                {
                    int id;
                    if (int.TryParse(key, out id) && id > max) { max = id; }
                }
            }
            return max + 1;
        }
    }
}
