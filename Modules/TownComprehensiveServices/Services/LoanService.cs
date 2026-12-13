using TownComprehensiveServices.Core;
using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using Helpers;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using Debug = TaleWorlds.Library.Debug;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// 银行贷款 / 分期（v0.4 新增）。
    ///
    /// 设计要点：
    /// - 全大陆统一银行，不按城镇独立开户；
    /// - 额度 = min(固定上限, 净资产×资产比例)，其中净资产剔除未偿借入资金（防循环借贷套利）；
    /// - 贷款记录以 '|' 分隔字符串存于 TownComprehensiveServicesBehavior（规避自定义类型存档风险；移除 Mod 后不可用）；
    /// - 每期自动从借款人金币扣；逾期累计罚息 + 扣家族声望；
    /// - 人死债消：借款人死亡时其名下贷款直接清零，不转移不追偿；
    /// - 利率随全境繁荣/忠诚浮动（可关），并有利息倍率。
    /// </summary>
    public class LoanService
    {
        private const char Sep = '|';
        private static TownComprehensiveServicesBehavior Behavior
        {
            get { return Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<TownComprehensiveServicesBehavior>(); }
        }

        // ---- 贷款记录字段索引 ----
        // borrowerId|principal|remainingPeriods|ratePerPeriod|nextPayHour|overduePrincipal|totalPenalty
        // |overdueSinceHour|collectorsSpawned|balance
        private const int F_BORROWER = 0;
        private const int F_PRINCIPAL = 1;
        private const int F_PERIODS = 2;
        private const int F_RATE = 3;
        private const int F_NEXTPAY = 4;
        private const int F_OVERDUE = 5;
        private const int F_PENALTY = 6;
        // v0.7.1：开始逾期的绝对游戏小时；是否已为这笔贷款生成过讨债队（0/1）
        private const int F_OVERDUE_SINCE = 7;
        private const int F_COLLECTORS_SPAWNED = 8;
        // v0.7.7（P0-1）：剩余未还本金。旧档没有这一段，解析时按 Principal 兜底。
        private const int F_BALANCE = 9;

        private class LoanRec
        {
            public string Id;
            public string BorrowerId;
            /// <summary>原始放款额（只用于展示与旧档兜底，不再参与计息）。</summary>
            public int Principal;
            /// <summary>当前剩余未还本金 —— 计息、每期本金、提前结清的唯一基准。</summary>
            public int Balance;
            public int RemainingPeriods;
            public float RatePerPeriod;
            public float NextPayHour;
            public int OverduePrincipal;
            public int TotalPenalty;
            public float OverdueSinceHour;
            public int CollectorsSpawned;

            public string Serialize()
            {
                return string.Join(Sep.ToString(), new string[] {
                    BorrowerId, Principal.ToString(), RemainingPeriods.ToString(),
                    RatePerPeriod.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    NextPayHour.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    OverduePrincipal.ToString(), TotalPenalty.ToString(),
                    OverdueSinceHour.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    CollectorsSpawned.ToString(), Balance.ToString()
                });
            }

            public static LoanRec Parse(string id, string data)
            {
                if (string.IsNullOrEmpty(data)) { return null; }
                string[] p = data.Split(Sep);
                if (p.Length < 7) { return null; }
                LoanRec r = new LoanRec();
                r.Id = id;
                r.BorrowerId = p[F_BORROWER];
                r.Principal = ParseInt(p[F_PRINCIPAL]);
                r.RemainingPeriods = ParseInt(p[F_PERIODS]);
                r.RatePerPeriod = ParseFloat(p[F_RATE]);
                r.NextPayHour = ParseFloat(p[F_NEXTPAY]);
                r.OverduePrincipal = ParseInt(p[F_OVERDUE]);
                r.TotalPenalty = ParseInt(p[F_PENALTY]);
                // 旧档只有 7 段，缺失字段保持 0（尚未开始逾期 / 未生成讨债队）
                if (p.Length > F_OVERDUE_SINCE) { r.OverdueSinceHour = ParseFloat(p[F_OVERDUE_SINCE]); }
                if (p.Length > F_COLLECTORS_SPAWNED) { r.CollectorsSpawned = ParseInt(p[F_COLLECTORS_SPAWNED]); }

                // 剩余本金：新档直接读；旧档（<10 段）没有这一段，只能拿原始本金兜底
                // ——旧档此前从未摊销过本金，Principal 就是当时的实际欠款，兜底是正确的。
                if (p.Length > F_BALANCE) { r.Balance = ParseInt(p[F_BALANCE]); }
                else { r.Balance = r.Principal; }
                if (r.Balance < 0) { r.Balance = 0; }
                if (r.Balance > r.Principal) { r.Balance = r.Principal; }
                return r;
            }

            private static int ParseInt(string s) { int v; return int.TryParse(s, out v) ? v : 0; }
            private static float ParseFloat(string s)
            {
                float v;
                return float.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0f;
            }
        }

        public bool IsEnabled()
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return s != null && s.EnableBank;
        }

        /// <summary>
        /// 实际每期利率 = 期数基础利率 × 利息倍率（外部经济因素作用于基准，这里只按期数取基础值）。
        /// </summary>
        private float GetPeriodRate(int periods)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            if (s == null) { return 0f; }
            float baseRate = periods == 3 ? s.LoanRate3 : (periods == 6 ? s.LoanRate6 : s.LoanRate12);
            return baseRate * s.LoanInterestMultiplier;
        }

        /// <summary>
        /// 净资产 = 现金 + 银行存款 - 未偿贷款本金额。
        ///
        /// v0.7.7（P0-3）：未偿额改读贷款记录的「剩余本金」。
        /// 旧实现同时扣了 BorrowedFunds 和 LoanRec.Principal，而两者记的是同一笔钱，
        /// 等于双倍扣除；且 Principal 永不摊销 → 还了一半额度也不回升。
        /// 现在以贷款记录为唯一真相源（BorrowedFunds 只做兼容镜像，不再参与计算），
        /// 每还一期本金，额度就按比例恢复。
        /// </summary>
        public int GetNetWorth(Hero hero)
        {
            if (hero == null) { return 0; }
            TownComprehensiveServicesBehavior b = Behavior;
            if (b == null) { return 0; }

            int cash = hero.Gold;
            int deposit = b.GetBalance(hero.StringId);

            int outstandingLoan = 0;
            List<LoanRec> loans = GetLoansOf(hero);
            for (int i = 0; i < loans.Count; i++) { outstandingLoan += loans[i].Balance; }

            int net = cash + deposit - outstandingLoan;
            return net > 0 ? net : 0;
        }

        /// <summary>
        /// 可贷额度 = min(固定上限, 净资产×资产比例) - 当前未偿本金合计。
        ///
        /// 借款时「现金 +A、未偿本金 +A」，净资产不变；
        /// 若不再减去未偿本金，玩家可以反复申请同样的额度无限刷钱。
        /// </summary>
        public int GetMaxLoanAmount(Hero hero)
        {
            if (hero == null || !IsEnabled()) { return 0; }
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            int byRatio = (int)(GetNetWorth(hero) * s.LoanAssetRatio);
            int cap = s.LoanMaxAmount;
            int limit = byRatio < cap ? byRatio : cap;

            int outstanding = 0;
            List<LoanRec> loans = GetLoansOf(hero);
            for (int i = 0; i < loans.Count; i++) { outstanding += loans[i].Balance; }

            int result = limit - outstanding;
            return result > 0 ? result : 0;
        }

        /// <summary>
        /// 申请贷款。返回 (成功, 消息, 放款额)。
        /// </summary>
        public bool ApplyLoan(Hero hero, int periods, out string message, out int disbursed)
        {
            message = "";
            disbursed = 0;
            if (hero == null || !IsEnabled())
            {
                message = "银行尚未就绪。";
                return false;
            }
            TownComprehensiveServicesBehavior b = Behavior;
            if (b == null) { message = "银行存档未就绪。"; return false; }
            if (periods != 3 && periods != 6 && periods != 12)
            {
                message = "请选择 3 / 6 / 12 期。";
                return false;
            }

            int eligible = GetMaxLoanAmount(hero);
            if (eligible <= 0)
            {
                message = "无可贷额度：净资产不足或已达上限。";
                return false;
            }

            // 放款额取可贷额度（玩家不能自定金额，简化为「按资格全额放贷」）。
            int amount = eligible;
            float rate = GetPeriodRate(periods);

            LoanRec rec = new LoanRec();
            rec.Id = b.GetNextLoanId().ToString();
            rec.BorrowerId = hero.StringId;
            rec.Principal = amount;
            rec.Balance = amount;
            rec.RemainingPeriods = periods;
            rec.RatePerPeriod = rate;
            TownComprehensiveServicesSettings settings = TownComprehensiveServicesSettings.Instance;
            int periodDays = settings == null ? 7 : settings.LoanPeriodDays;
            rec.NextPayHour = (float)CampaignTime.Now.ToHours + periodDays * 24f;
            rec.OverduePrincipal = 0;
            rec.TotalPenalty = 0;

            b.SetLoan(rec.Id, rec.Serialize());
            // 借入资金镜像 = 剩余本金之和（额度评估已改为直接读贷款记录，这里只保持字段一致）。
            SyncBorrowedFunds(b, hero.StringId);
            hero.Gold += amount;
            disbursed = amount;

            message = "已放款 " + amount + " 第纳尔，" + periods + " 期，每期利率 " + rate.ToString("0.0000") + "。";
            ModLogger.Log("[TownComprehensiveServices] LoanService.ApplyLoan hero=" + hero.StringId + " amount=" + amount + " periods=" + periods);
            return true;
        }

        /// <summary>
        /// 本期应还 = 本金部分 + 利息部分（等额本金）。
        ///
        /// v0.7.7（P0-1）：旧实现用「原始本金 × 剩余期数」套等额本息公式，
        /// 本金从不摊销、期数却在减少 → 每期还款额反而越来越高（1000/3 期合计 2078，正确 1207）。
        /// 现在改为等额本金：
        ///   本金部分 = ceil(剩余本金 / 剩余期数)
        ///   利息部分 = ceil(剩余本金 × 期利率)
        /// 每期还完后剩余本金下降，还款额单调递减，最后一期恰好还清，不会反向增长。
        /// </summary>
        private static void GetInstallmentParts(LoanRec rec, out int principalPart, out int interestPart)
        {
            principalPart = 0;
            interestPart = 0;
            if (rec == null || rec.Balance <= 0) { return; }

            int n = rec.RemainingPeriods;
            if (n <= 0) { n = 1; }   // 期数耗尽仍有余额：本期一次还清（避免永远还不完）

            // ceil：保证在 n 期内恰好摊完，不会因取整剩下一两点尾款。
            principalPart = (rec.Balance + n - 1) / n;
            if (principalPart < 1) { principalPart = 1; }
            if (principalPart > rec.Balance) { principalPart = rec.Balance; }

            if (rec.RatePerPeriod > 0f)
            {
                interestPart = (int)Math.Ceiling(rec.Balance * rec.RatePerPeriod);
                if (interestPart < 0) { interestPart = 0; }
            }
        }

        /// <summary>本期应还总额（本金 + 利息），不含历史罚息。</summary>
        private int GetInstallment(LoanRec rec)
        {
            int p, i;
            GetInstallmentParts(rec, out p, out i);
            return p + i;
        }

        /// <summary>
        /// 把某英雄的「借入资金」镜像字段重算成「名下所有贷款的剩余本金之和」。
        /// 只是兼容字段，额度评估已不再读它。
        /// </summary>
        private static void SyncBorrowedFunds(TownComprehensiveServicesBehavior b, string heroId)
        {
            if (b == null || string.IsNullOrEmpty(heroId)) { return; }

            int total = 0;
            List<KeyValuePair<string, string>> raw = b.GetAllLoans();
            for (int i = 0; i < raw.Count; i++)
            {
                LoanRec r = LoanRec.Parse(raw[i].Key, raw[i].Value);
                if (r != null && r.BorrowerId == heroId) { total += r.Balance; }
            }
            b.SetBorrowedFunds(heroId, total);
        }

        /// <summary>
        /// 每日结算：处理所有到期的贷款（自动扣款 / 逾期）。
        /// </summary>
        public void DailyTick()
        {
            if (!IsEnabled()) { return; }
            TownComprehensiveServicesBehavior b = Behavior;
            if (b == null) { return; }

            List<LoanRec> all = GetAllLoans();
            float now = (float)CampaignTime.Now.ToHours;

            for (int i = 0; i < all.Count; i++)
            {
                LoanRec rec = all[i];
                // 借款人死亡 → 人死债消
                Hero borrower = Hero.FindFirst(h => h != null && h.StringId == rec.BorrowerId);
                if (borrower == null || !borrower.IsAlive)
                {
                    WriteOff(rec);
                    ModLogger.Log("[TownComprehensiveServices] 人死债消 loan=" + rec.Id + " borrower=" + rec.BorrowerId);
                    continue;
                }

                if (now < rec.NextPayHour) { continue; }

                TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                if (s == null) { return; }

                int principalPart, interestPart;
                GetInstallmentParts(rec, out principalPart, out interestPart);
                if (principalPart <= 0)
                {
                    // 余额已为 0（异常残档）：直接结清，别在字典里留一条永远处理不掉的记录。
                    b.SetLoan(rec.Id, null);
                    SyncBorrowedFunds(b, rec.BorrowerId);
                    ModLogger.Log("[TownComprehensiveServices] 贷款余额为 0，自动结清 loan=" + rec.Id);
                    continue;
                }

                int installment = principalPart + interestPart;
                // 历史罚息并入本期应还：不并入的话罚息永远挂在账上，玩家还完本金仍欠一笔钱。
                int due = installment + rec.TotalPenalty;

                if (borrower.Gold >= due)
                {
                    borrower.Gold -= due;

                    // 本金按「本期本金部分」摊销 —— 这是 P0-1/P0-2/P0-3 的共同根因，不能再漏。
                    rec.Balance -= principalPart;
                    if (rec.Balance < 0) { rec.Balance = 0; }
                    rec.TotalPenalty = 0;
                    rec.OverduePrincipal = rec.OverduePrincipal > principalPart
                        ? rec.OverduePrincipal - principalPart : 0;
                    rec.RemainingPeriods -= 1;
                    if (rec.RemainingPeriods < 0) { rec.RemainingPeriods = 0; }
                    // 恢复正常还款：逾期计时归零，下次再逾期要重新满 7 天才派讨债队。
                    rec.OverdueSinceHour = 0f;

                    if (rec.Balance <= 0)
                    {
                        b.SetLoan(rec.Id, null); // 结清
                        SyncBorrowedFunds(b, rec.BorrowerId);
                        ModLogger.Log("[TownComprehensiveServices] 贷款结清 loan=" + rec.Id + " 实付本期=" + due);
                    }
                    else
                    {
                        rec.NextPayHour = now + s.LoanPeriodDays * 24f;
                        b.SetLoan(rec.Id, rec.Serialize());
                        SyncBorrowedFunds(b, rec.BorrowerId);
                        ModLogger.Log("[TownComprehensiveServices] 贷款还款 loan=" + rec.Id + " 本期=" + due
                            + "（本金" + principalPart + " 利息" + interestPart + "）剩余本金=" + rec.Balance
                            + " 剩" + rec.RemainingPeriods + "期");
                    }
                }
                else
                {
                    // 逾期：未付的本金部分计入逾期本金（它是 Balance 的子集，不额外增加欠款），
                    // 按「本期本息 × 日罚率 × 周期天数」累计罚息，并扣家族声望。
                    rec.OverduePrincipal += principalPart;
                    if (rec.OverduePrincipal > rec.Balance) { rec.OverduePrincipal = rec.Balance; }

                    float penalty = installment * s.LoanLateFeeDailyRate * s.LoanPeriodDays;
                    rec.TotalPenalty += (int)Math.Ceiling(penalty);
                    // IL 证据（1.5.7 Clan.AddRenown）：方法体首行是
                    //     ldc.r4 0; ble.un.s -> ret
                    // 即 `if (value <= 0f) return;` —— 负值会被**静默丢弃**，
                    // 所以原来写 AddRenown(-penalty) 等于没扣。改为直接改 Renown（public setter）。
                    if (Clan.PlayerClan != null && s.LoanLateRenownPenalty > 0f)
                    {
                        float renown = Clan.PlayerClan.Renown - s.LoanLateRenownPenalty;
                        if (renown < 0f) { renown = 0f; }
                        Clan.PlayerClan.Renown = renown;
                    }
                    rec.NextPayHour = now + s.LoanPeriodDays * 24f;

                    // v0.7.1：逾期满 7 天才来讨债，而不是刚逾期就出现。
                    if (s.LoanDebtCollectorEnabled && rec.CollectorsSpawned == 0)
                    {
                        if (rec.OverdueSinceHour <= 0f) { rec.OverdueSinceHour = now; }
                        float daysOverdue = (now - rec.OverdueSinceHour) / 24f;
                        if (daysOverdue >= 7f && TrySpawnDebtCollector(rec))
                        {
                            rec.CollectorsSpawned = 1;
                        }
                    }

                    b.SetLoan(rec.Id, rec.Serialize());
                    ModLogger.Log("[TownComprehensiveServices] 贷款逾期 loan=" + rec.Id + " 逾期本金=" + rec.OverduePrincipal
                        + " 罚息=" + rec.TotalPenalty + " 剩余本金=" + rec.Balance
                        + " 逾期天数=" + ((now - rec.OverdueSinceHour) / 24f).ToString("0.0")
                        + " 已派讨债=" + (rec.CollectorsSpawned == 1));
                }
            }
        }

        // 讨债队专用前缀：读档后靠它识别已经生成的队伍，避免重复叠加。
        private const string DebtCollectorPrefix = "TownComprehensiveServices_debt_";

        /// <summary>
        /// 在玩家附近生成一支匪徒讨债队。
        /// 人数 = 玩家队伍总人数 × MCM 整数倍；同时最多 2 支；用原版 BanditPartyComponent 创建，
        /// 会自动随存档保存，AI 保持原版匪徒行为（会主动攻击，但不死追）。
        /// </summary>
        private static bool TrySpawnDebtCollector(LoanRec rec)
        {
            try
            {
                MobileParty main = MobileParty.MainParty;
                if (main == null || main.MemberRoster == null) { return false; }

                TownComprehensiveServicesSettings cfg = TownComprehensiveServicesSettings.Instance;
                if (cfg == null || !cfg.LoanDebtCollectorEnabled) { return false; }

                int active = 0;
                for (int i = 0; i < MobileParty.All.Count; i++)
                {
                    MobileParty p = MobileParty.All[i];
                    if (p != null && p.StringId != null && p.StringId.StartsWith(DebtCollectorPrefix, StringComparison.Ordinal))
                    {
                        active++;
                    }
                }
                if (active >= 2) { return false; }

                // 按玩家文化挑对应匪徒势力，和原版 CaravanAmbushIssue 的做法一致。
                Clan clan = null;
                foreach (Clan c in Clan.BanditFactions)
                {
                    if (Hero.MainHero != null && c.Culture == Hero.MainHero.Culture) { clan = c; break; }
                }
                if (clan == null)
                {
                    foreach (Clan c in Clan.BanditFactions) { clan = c; break; }
                }
                if (clan == null || clan.DefaultPartyTemplate == null) { return false; }

                int playerCount = main.MemberRoster.TotalManCount;
                int number = playerCount * cfg.LoanDebtCollectorSizeMultiplier;
                if (number < 1) { number = 1; }
                if (number > 200) { number = 200; }

                CampaignVec2 pos = NavigationHelper.FindReachablePointAroundPosition(
                    main.Position, MobileParty.NavigationType.Default, 6f, 3f);
                MobileParty party = BanditPartyComponent.CreateBanditParty(
                    DebtCollectorPrefix + rec.Id + "_" + active, clan, null, false,
                    clan.DefaultPartyTemplate, pos);
                if (party == null || party.MemberRoster == null) { return false; }

                // P1-8：CreateBanditParty 的第一个参数经 Cecil 核实就是 stringId
                // （CreateBanditParty(String stringId, Clan, Hideout, Boolean, PartyTemplateObject, CampaignVec2)），
                // 所以读回来必然等于我们构造的串。这里仍做一次核对：万一原版后续改写 StringId，
                // 去重会静默失效（每次逾期都新生成一队），有日志才能立刻发现。
                if (party.StringId == null
                    || !party.StringId.StartsWith(DebtCollectorPrefix, StringComparison.Ordinal))
                {
                    ModLogger.Warn("[TownComprehensiveServices] 讨债队 StringId 未按预期保留（实际="
                        + (party.StringId == null ? "null" : party.StringId) + "），去重可能失效");
                }

                CharacterObject troop = null;
                if (clan.DefaultPartyTemplate.Stacks != null && clan.DefaultPartyTemplate.Stacks.Count > 0)
                {
                    troop = clan.DefaultPartyTemplate.Stacks[0].Character;
                }
                party.MemberRoster.Clear();
                if (troop != null) { party.MemberRoster.AddToCounts(troop, number); }
                party.SetMoveGoToPoint(main.Position, MobileParty.NavigationType.Default);

                InformationManager.DisplayMessage(new InformationMessage("讨债者出现了"));
                ModLogger.Log("[TownComprehensiveServices] 讨债队生成：loan=" + rec.Id + " 人数=" + number
                    + " 势力=" + clan.Name + " 位置=" + pos);
                return true;
            }
            catch (Exception e)
            {
                ModLogger.Error("[TownComprehensiveServices] 讨债队生成失败", e);
                return false;
            }
        }

        /// <summary>
        /// 提前结清：付剩余本金 + 已产生罚息，免后续利息。
        /// </summary>
        public bool EarlyRepay(Hero hero, string loanId, out string message)
        {
            message = "";
            if (hero == null) { message = "英雄无效。"; return false; }
            TownComprehensiveServicesBehavior b = Behavior;
            if (b == null) { message = "银行存档未就绪。"; return false; }

            LoanRec rec = LoanRec.Parse(loanId, b.GetLoan(loanId));
            if (rec == null || rec.BorrowerId != hero.StringId) { message = "贷款记录不存在。"; return false; }

            // v0.7.7（P0-2）：只收「剩余本金 + 未付罚息」。
            // 旧实现用 rec.Principal（原始本金）——已还的期数等于再收一遍，玩家被重复计费。
            int owedPrincipal = rec.Balance > 0 ? rec.Balance : 0;
            int payoff = owedPrincipal + rec.TotalPenalty;
            if (payoff <= 0) { message = "该贷款已结清。"; return false; }
            if (hero.Gold < payoff) { message = "金币不足，需 " + payoff + " 第纳尔。"; return false; }

            hero.Gold -= payoff;
            b.SetLoan(loanId, null);
            // 结清后重算借入资金镜像（不再用 Principal 硬减，避免和其它贷款串账）
            SyncBorrowedFunds(b, hero.StringId);
            message = "已提前结清，支付 " + payoff + " 第纳尔（本金 " + owedPrincipal
                + (rec.TotalPenalty > 0 ? " + 罚息 " + rec.TotalPenalty : "") + "，免后续利息）。";
            ModLogger.Log("[TownComprehensiveServices] 提前结清 loan=" + loanId + " 支付=" + payoff + " 剩余本金=" + owedPrincipal);
            return true;
        }

        /// <summary>
        /// 人死债消：移除该英雄名下所有贷款。
        /// </summary>
        private void WriteOff(LoanRec rec)
        {
            TownComprehensiveServicesBehavior b = Behavior;
            if (b == null) { return; }
            b.SetLoan(rec.Id, null);
            // 人死债消：重算该英雄名下剩余本金（可能还有别的贷款记录待逐个清掉，
            // 每次重算都能拿到当前真实值，不会把别的贷款一起抹掉）。
            SyncBorrowedFunds(b, rec.BorrowerId);
        }

        private List<LoanRec> GetLoansOf(Hero hero)
        {
            List<LoanRec> result = new List<LoanRec>();
            if (hero == null) { return result; }
            List<LoanRec> all = GetAllLoans();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].BorrowerId == hero.StringId) { result.Add(all[i]); }
            }
            return result;
        }

        private List<LoanRec> GetAllLoans()
        {
            List<LoanRec> result = new List<LoanRec>();
            TownComprehensiveServicesBehavior b = Behavior;
            if (b == null) { return result; }
            List<KeyValuePair<string, string>> raw = b.GetAllLoans();
            for (int i = 0; i < raw.Count; i++)
            {
                LoanRec rec = LoanRec.Parse(raw[i].Key, raw[i].Value);
                if (rec != null) { result.Add(rec); }
            }
            return result;
        }

        /// <summary>
        /// 供菜单显示：某英雄的贷款摘要列表。
        /// </summary>
        public List<string> GetLoanSummaries(Hero hero)
        {
            List<string> result = new List<string>();
            List<LoanRec> loans = GetLoansOf(hero);
            for (int i = 0; i < loans.Count; i++)
            {
                LoanRec rec = loans[i];
                int installment = GetInstallment(rec);
                string overdue = rec.OverduePrincipal > 0 ? " [逾期" + rec.OverduePrincipal + "+罚" + rec.TotalPenalty + "]" : "";
                result.Add(rec.Id + ": 余本金" + rec.Balance + "/" + rec.Principal
                    + " 剩" + rec.RemainingPeriods + "期 每期" + installment + overdue);
            }
            return result;
        }

        public List<string> GetAllLoanIds(Hero hero)
        {
            List<string> ids = new List<string>();
            List<LoanRec> loans = GetLoansOf(hero);
            for (int i = 0; i < loans.Count; i++) { ids.Add(loans[i].Id); }
            return ids;
        }
    }
}
