using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Menus;
using TownComprehensiveServices.Settings;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// 任务面板：汇总玩家附近定居点的可接委托，直接接取，免去到处找人的麻烦。
    ///
    /// 机制（已按 1.3.14 官方 API 核验）：
    /// - Campaign.Current.IssueManager.CheckForIssues(Hero) → List&lt;PotentialIssueData&gt;：可接委托；
    /// - CreateNewIssue(in PotentialIssueData, Hero)：创建 issue；
    /// - StartIssueQuest(Hero)：把该 issue 的任务正式接取到玩家任务日志。
    /// 这走的是原版任务系统，奖励与后果完全由原版处理，本 Mod 不自行发奖。
    /// </summary>
    public class TaskBoardService : ITaskBoardService
    {
        public string Id { get { return "task_board"; } }
        public string DisplayName { get { return "任务面板"; } }
        public string MenuId { get { return "town_commercial_task_board"; } }

        // 上限调整：从 6 提到 30——UI 名录区已有 ScrollablePanel + 滚动条，6 条只是数据硬上限，
        // 导致大部分任务类型 tab 空着、近处城镇任务看不到。30 条配合滚动可正常浏览。
        private const int MaxTaskSlots = 30;
        private static List<Hero> _givers = new List<Hero>();
        private static List<Settlement> _giverSettlements = new List<Settlement>();
        // v0.4：缓存每个候选委托的展示信息（标题/类型/距离/预计时间/奖励预览）
        private static List<string> _taskSummaries = new List<string>();

        // v0.4.1 性能修复：每个委托人只算一次 TaskDisplayInfo。
        // 原先 GetNearbyTaskGivers 算一遍（只为拿标题）、ViewModel.RefreshList 再算一遍，
        // 每次都要跑 CheckForIssues（42 条）+ 构造 IssueBase，30 个委托人 = 60 次重活。
        private static Dictionary<Hero, TaskDisplayInfo> _taskInfoByGiver = new Dictionary<Hero, TaskDisplayInfo>();

        // v0.7.7（P1-1）：缓存只按 Hero 存、从不失效 —— 接掉一个委托后，
        // 同一委托人仍显示旧标题/旧奖励，直到重进游戏。现在两重失效：
        //   ① 跨天自动清空（任务本身按天刷新）；
        //   ② 接取/交谈创建 issue 后显式清掉该委托人的缓存。
        private static float _taskInfoCacheDay = -1f;

        // 性能：按天缓存候选人列表。
        // GetNearbyTaskGivers 会遍历 Settlement.All 并对每个名人调用 CheckForIssues，
        // 任务窗口每次切页签/刷新都会重跑；不缓存时首次打开和切页签都有明显卡顿。
        private static bool _giversCacheValid;
        private static int _giversCacheDay = -1;
        private static string _giversCacheScope;
        private static int _giversCachePerCategory;
        private static List<Hero> _giversCacheResult = new List<Hero>();
        private static List<Settlement> _giversCacheSettlements = new List<Settlement>();
        private static List<string> _giversCacheSummaries = new List<string>();

        // v0.4.1：反射成员只查一次（原先每次调用都 GetMethod/GetField）。
        // 注意：1.5.7 里 IssueBase.RewardGold 是【属性且 getter 非 public】，不是字段——
        // 之前用 GetField 永远返回 null，导致奖励金额一直显示"对话中查看"。
        private static readonly PropertyInfo IssueRewardGoldProperty = typeof(IssueBase).GetProperty(
            "RewardGold", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly MethodInfo CanTakeQuestConditionsMethod = typeof(IssueBase).GetMethod(
            "CanPlayerTakeQuestConditions",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>
        /// v0.4.1：清空跨战役缓存。静态 List 会持有旧存档的 Hero/Settlement，
        /// 退出到主菜单后这些引用会钉住整片旧 Campaign 对象图无法回收。
        /// 由 MySubModule.OnGameStart / TownComprehensiveServicesBehavior.OnSessionLaunched 调用。
        /// </summary>
        public static void ClearCache()
        {
            _givers = new List<Hero>();
            _giverSettlements = new List<Settlement>();
            _taskSummaries = new List<string>();
            _taskInfoByGiver = new Dictionary<Hero, TaskDisplayInfo>();
            _taskInfoCacheDay = -1f;
            _giversCacheValid = false;
            _giversCacheDay = -1;
            _giversCacheScope = null;
            _giversCacheResult = new List<Hero>();
            _giversCacheSettlements = new List<Settlement>();
            _giversCacheSummaries = new List<string>();
        }

        /// <summary>
        /// P1-1：让某个委托人的展示缓存立即失效。接取任务 / 交谈创建 issue 之后调用，
        /// 这样面板立刻反映"该委托已被接走"，不会继续显示旧标题和旧奖励。
        /// </summary>
        public static void InvalidateGiver(Hero giver)
        {
            if (giver == null) { return; }
            if (_taskInfoByGiver != null) { _taskInfoByGiver.Remove(giver); }
            // 接取/创建 issue 后该委托人已不应再出现在候选列表里，列表缓存同步作废。
            _giversCacheValid = false;
        }

        /// <summary>跨天自动失效：任务候选每天会变，缓存放过夜就是错的。</summary>
        private static void EnsureCacheFresh()
        {
            if (Campaign.Current == null) { return; }
            float today = (float)CampaignTime.Now.ToDays;
            if (_taskInfoCacheDay < 0f) { _taskInfoCacheDay = today; return; }
            if (today - _taskInfoCacheDay >= 1f)
            {
                _taskInfoByGiver.Clear();
                _taskInfoCacheDay = today;
                _giversCacheValid = false;
            }
        }

        /// <summary>
        /// v0.4.1：取展示信息（带缓存）。GetNearbyTaskGivers 会先算一次并写入缓存，
        /// ViewModel.RefreshList 再取时直接命中，避免对同一委托人重复 CheckForIssues + 构造 Issue。
        /// </summary>
        public TaskDisplayInfo GetCachedTaskInfo(Hero giver)
        {
            return GetCachedTaskInfo(giver, null);
        }

        public TaskDisplayInfo GetCachedTaskInfo(Hero giver, PotentialIssueData? knownIssue)
        {
            if (giver == null)
            {
                return new TaskDisplayInfo
                {
                    Title = "委托",
                    RewardText = "对话中查看",
                    DaysText = "对话中查看",
                    DescText = "",
                    ConditionText = ""
                };
            }

            // 失败结果也缓存，避免每次刷新都重付 CheckForIssues 的代价。
            EnsureCacheFresh();
            TaskDisplayInfo cached;
            if (_taskInfoByGiver.TryGetValue(giver, out cached)) { return cached; }

            TaskDisplayInfo computed = ComputeTaskDisplayInfo(giver, knownIssue);
            _taskInfoByGiver[giver] = computed;
            return computed;
        }

        /// <summary>兼容旧调用点；内部走缓存。</summary>
        public TaskDisplayInfo GetTaskDisplayInfo(Hero giver)
        {
            return GetCachedTaskInfo(giver);
        }

        private const string RadiusVariable = "YTMOD_TASK_RADIUS";
        private const string CountVariable = "YTMOD_TASK_COUNT";

        public bool IsAvailable(Town town)
        {
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return town != null && s != null && s.EnableTaskBoard;
        }

        // v0.7.1：范围由 MCM 下拉决定，距离只用于排序，不再做硬门槛。
        // 每个类型页签各自有独立配额（默认 12），未匹配任何关键词的委托也单独占一份配额，
        // 只出现在「全部」页签里 —— 所以「每类 12」是按类计数，不是总数上限。
        public List<Hero> GetNearbyTaskGivers()
        {
            List<Hero> result = new List<Hero>();
            _giverSettlements = new List<Settlement>();
            _taskSummaries = new List<string>();

            if (Campaign.Current == null || Campaign.Current.IssueManager == null || MobileParty.MainParty == null)
            {
                return result;
            }

            IssueManager manager = Campaign.Current.IssueManager;
            TownComprehensiveServicesSettings cfg = TownComprehensiveServicesSettings.Instance;
            string scope = cfg != null && cfg.TaskBoardScope != null ? cfg.TaskBoardScope.SelectedValue : "全部";
            int perCategory = cfg == null ? 12 : cfg.TaskBoardPerCategoryLimit;
            if (perCategory < 1) { perCategory = 1; }

            // 同一天、同范围、同配额下直接复用上一次的扫描结果：
            // 任务窗口每次切页签都会调用本方法，重新扫描全图名人的代价太大。
            int today = (int)CampaignTime.Now.ToDays;
            if (_giversCacheValid && _giversCacheDay == today
                && _giversCacheScope == scope && _giversCachePerCategory == perCategory)
            {
                _giverSettlements = new List<Settlement>(_giversCacheSettlements);
                _taskSummaries = new List<string>(_giversCacheSummaries);
                return new List<Hero>(_giversCacheResult);
            }

            IFaction playerFaction = Hero.MainHero == null ? null : Hero.MainHero.MapFaction;
            CampaignVec2 playerPos = MobileParty.MainParty.Position;

            var nearby = new List<KeyValuePair<float, Settlement>>();
            for (int i = 0; i < Settlement.All.Count; i++)
            {
                Settlement s = Settlement.All[i];
                if (s == null || s.Notables == null || s.Notables.Count == 0) { continue; }
                if (!InScope(s, scope, playerFaction)) { continue; }
                float d = playerPos.Distance(s.Position);
                nearby.Add(new KeyValuePair<float, Settlement>(d, s));
            }
            nearby.Sort((a, b) => a.Key.CompareTo(b.Key));

            // 0 = 未匹配任何类型关键词；1..4 = 四个类型页签
            int[] categoryCount = new int[5];
            bool allFull = false;

            foreach (KeyValuePair<float, Settlement> pair in nearby)
            {
                Settlement settlement = pair.Value;
                float distance = pair.Key;
                for (int j = 0; j < settlement.Notables.Count; j++)
                {
                    Hero notable = settlement.Notables[j];
                    if (notable == null || !notable.IsAlive) { continue; }
                    if (notable.CurrentSettlement == null) { continue; }

                    List<PotentialIssueData> issues = null;
                    try
                    {
                        issues = manager.CheckForIssues(notable);
                    }
                    catch (Exception e)
                    {
                        ModLogger.Log("[TownComprehensiveServices] 查询委托异常 hero=" + notable.StringId, e);
                    }

                    PotentialIssueData? validIssue = null;
                    if (issues != null)
                    {
                        for (int k = 0; k < issues.Count; k++)
                        {
                            if (issues[k].IsValid && issues[k].OnStartIssue != null) { validIssue = issues[k]; break; }
                        }
                        if (validIssue == null)
                        {
                            for (int k = 0; k < issues.Count; k++)
                            {
                                if (issues[k].OnStartIssue != null) { validIssue = issues[k]; break; }
                            }
                        }
                    }

                    if (validIssue == null) { continue; }

                    TaskDisplayInfo di = GetCachedTaskInfo(notable, validIssue);
                    string title = string.IsNullOrEmpty(di.Title) ? "委托" : di.Title;
                    int cat = TownComprehensiveServices.UI.TaskBoardWindowViewModel.CategoryOf(title);
                    if (cat < 0 || cat > 4) { cat = 0; }
                    if (categoryCount[cat] >= perCategory) { continue; }
                    categoryCount[cat]++;

                    result.Add(notable);
                    _giverSettlements.Add(settlement);
                    PotentialIssueData pid = validIssue.Value;
                    string typeName = pid.IssueType == null ? "委托" : pid.IssueType.Name;
                    string summary = title + " [" + typeName + "] 距" + distance.ToString("0")
                        + " · " + settlement.Name.ToString();
                    _taskSummaries.Add(summary);

                    // 五个分类配额都满了就没必要继续 CheckForIssues 了（大城镇常出现）。
                    allFull = categoryCount[0] >= perCategory && categoryCount[1] >= perCategory
                        && categoryCount[2] >= perCategory && categoryCount[3] >= perCategory
                        && categoryCount[4] >= perCategory;
                    if (allFull) { break; }
                }
                if (allFull) { break; }
            }

            _giversCacheResult = new List<Hero>(result);
            _giversCacheSettlements = new List<Settlement>(_giverSettlements);
            _giversCacheSummaries = new List<string>(_taskSummaries);
            _giversCacheDay = today;
            _giversCacheScope = scope;
            _giversCachePerCategory = perCategory;
            _giversCacheValid = true;

            return result;
        }

        /// <summary>MCM「委托范围」下拉的筛选实现。</summary>
        private static bool InScope(Settlement settlement, string scope, IFaction playerFaction)
        {
            if (settlement == null) { return false; }
            if (string.IsNullOrEmpty(scope) || scope == "全部") { return true; }
            if (scope == "同王国")
            {
                return playerFaction != null && settlement.MapFaction == playerFaction;
            }
            if (scope == "非敌对")
            {
                return playerFaction == null || settlement.MapFaction == null
                    || !FactionManager.IsAtWarAgainstFaction(settlement.MapFaction, playerFaction);
            }
            if (scope == "仅城镇") { return settlement.IsTown; }
            if (scope == "仅村庄") { return settlement.IsVillage; }
            return true;
        }

        /// <summary>
        /// 任务展示信息（v0.5）：用 PotentialIssueData.OnStartIssue 直接构造 IssueBase 读真实 Title/RewardGold/Days。
        /// 关键：这是 issue 自己的工厂委托，不走 IssueManager.CreateNewIssue，不注册任务、无副作用。
        /// ASSEMBLY_CONFIRMED：OnStartIssue 是 public 委托，Invoke(in PotentialIssueData, Hero) -> IssueBase；
        /// GetTotalAlternativeSolutionDurationInDays() public；RewardGold 是 protected（反射读）。
        /// </summary>
        public struct TaskDisplayInfo
        {
            public string Title;
            public string RewardText;
            public string DaysText;
            public string DescText;
            public string ConditionText; // 接取条件（不满足也显示，如"需要更多士兵"）
        }

        private TaskDisplayInfo ComputeTaskDisplayInfo(Hero giver, PotentialIssueData? knownIssue = null)
        {
            TaskDisplayInfo info = new TaskDisplayInfo();
            info.Title = "委托"; info.RewardText = "对话中查看"; info.DaysText = "对话中查看"; info.DescText = "";
            if (giver == null || Campaign.Current == null || Campaign.Current.IssueManager == null) { return info; }

            try
            {
                PotentialIssueData? pidOpt = knownIssue;
                if (!pidOpt.HasValue)
                {
                    List<PotentialIssueData> issues = Campaign.Current.IssueManager.CheckForIssues(giver);
                    ModLogger.Verbose("[TownComprehensiveServices] GetTaskDisplayInfo hero=" + giver.StringId
                        + " issues=" + (issues == null ? "null" : issues.Count.ToString()));
                    if (issues == null || issues.Count == 0) { return info; }

                    if (ModLogger.VerboseEnabled)
                    {
                        string allValid = "";
                        for (int k = 0; k < issues.Count; k++)
                        {
                            if (issues[k].IsValid && issues[k].OnStartIssue != null)
                            {
                                allValid += (allValid.Length > 0 ? "," : "") + issues[k].IssueId;
                            }
                        }
                        ModLogger.Verbose("[TownComprehensiveServices]   全部有效issue hero=" + giver.StringId + ": " + allValid);
                    }

                    for (int k = 0; k < issues.Count; k++)
                    {
                        if (issues[k].IsValid && issues[k].OnStartIssue != null) { pidOpt = issues[k]; break; }
                    }
                    if (!pidOpt.HasValue)
                    {
                        for (int k = 0; k < issues.Count; k++)
                        {
                            if (issues[k].OnStartIssue != null) { pidOpt = issues[k]; break; }
                        }
                    }
                    if (!pidOpt.HasValue)
                    {
                        ModLogger.Warn("[TownComprehensiveServices] GetTaskDisplayInfo 无有效 issue hero="
                            + giver.StringId + " count=" + issues.Count);
                        return info;
                    }
                }

                PotentialIssueData pid = pidOpt.Value;
                ModLogger.Verbose("[TownComprehensiveServices]   选中有效issue IssueId=" + (pid.IssueId ?? "(null)")
                    + " IssueType=" + (pid.IssueType == null ? "(null)" : pid.IssueType.Name)
                    + " OnStartIssue=" + (pid.OnStartIssue == null ? "null" : "ok")
                    + " RelatedObject=" + (pid.RelatedObject == null ? "null" : pid.RelatedObject.GetType().Name));

                // 第一步：OnStartIssue 工厂委托构造 IssueBase（无副作用），Title/Reward/Days 都从它读——这是真实中文信息。
                // v0.4.1：改为直接调用强类型委托（StartIssueDelegate），不再每次反射 GetMethod("Invoke")。
                IssueBase issue = null;
                if (pid.OnStartIssue != null)
                {
                    try
                    {
                        issue = pid.OnStartIssue(pid, giver);
                    }
                    catch (Exception e)
                    {
                        ModLogger.Warn("[TownComprehensiveServices] OnStartIssue 构造失败（" + giver.StringId + "）", e);
                    }
                }

                if (issue != null)
                {
                    // v1.3：读接取条件（CanPlayerTakeQuestConditions），条件不满足也展示。
                    // ASSEMBLY_CONFIRMED：bool CanPlayerTakeQuestConditions(Hero, ref PreconditionFlags, ref Hero, ref SkillObject, ref int)
                    try
                    {
                        MethodInfo canTake = CanTakeQuestConditionsMethod;
                        if (canTake != null)
                        {
                            object[] cargs = new object[] { Hero.MainHero, null, null, null, 0 };
                            bool ok = (bool)canTake.Invoke(issue, cargs);
                            int flags = cargs[1] == null ? 0 : Convert.ToInt32(cargs[1]);
                            string cond = FormatPreconditions(flags);
                            if (ok) { info.ConditionText = "接取条件：已满足"; }
                            else { info.ConditionText = "接取条件：" + (string.IsNullOrEmpty(cond) ? "未满足（对话中查看）" : cond); }
                            ModLogger.Verbose("[TownComprehensiveServices]   接取条件 ok=" + ok + " flags=" + flags + " -> " + info.ConditionText);
                        }
                    }
                    catch (Exception ce)
                    {
                        ModLogger.Verbose("[TownComprehensiveServices]   读接取条件失败：" + ce.Message);
                    }

                    // IssueBase.Title 是本地化后的真实任务名（最可靠）
                    try
                    {
                        string realTitle = issue.Title == null ? null : issue.Title.ToString();
                        if (!string.IsNullOrEmpty(realTitle) && !realTitle.StartsWith("ERROR:")) { info.Title = realTitle; }
                    }
                    catch { }
                    try { info.DaysText = issue.GetTotalAlternativeSolutionDurationInDays() + " 天"; } catch { }
                    try
                    {
                        // v0.4.1 修正：1.5.7 的 IssueBase.RewardGold 是【属性且 getter 非 public】，
                        // 原先 GetField 永远返回 null（奖励一栏永远"对话中查看"）。改用属性反射。
                        PropertyInfo rewardProp = IssueRewardGoldProperty;
                        if (rewardProp != null)
                        {
                            object v = rewardProp.GetValue(issue, null);
                            if (v is int) { info.RewardText = ((int)v) + " 第纳尔"; }
                        }
                    }
                    catch { }
                    try { if (issue.Description != null) { info.DescText = issue.Description.ToString(); } } catch { }
                }
                else
                {
                    // 兜底：issue 构造失败时，把 IssueId 当可读名（但类名/ERROR 文本要过滤）
                    string id = pid.IssueId;
                    if (!string.IsNullOrEmpty(id) && !id.StartsWith("ERROR:"))
                    {
                        if (id.StartsWith("{="))
                        {
                            int close = id.IndexOf('}');
                            if (close > 2 && close + 1 < id.Length) { id = id.Substring(close + 1); }
                        }
                        if (!string.IsNullOrEmpty(id)) { info.Title = id; }
                    }
                    if ((info.Title == "委托" || string.IsNullOrEmpty(info.Title)) && pid.IssueType != null)
                    { info.Title = pid.IssueType.Name; }
                }
                ModLogger.Verbose("[TownComprehensiveServices]   final Title='" + info.Title + "' reward='" + info.RewardText + "' days='" + info.DaysText + "'");
            }
            catch (Exception e)
            {
                ModLogger.Warn("[TownComprehensiveServices] 读任务展示信息失败", e);
            }
            return info;
        }

        /// <summary>
        /// 交谈接取：先 CreateNewIssue 把候选变成真任务（只创建、不启动 quest），再打开原版对话。
        ///
        /// 根因（2026-12-05 截图证据 + 反汇编）：
        /// - 面板只做 CheckForIssues 拿到候选，从未 CreateNewIssue，
        ///   而原版 issue_offer 对话选项检查的是 IssueManager 里"已创建的 Issue"——所以对话里没任务选项。
        /// - 之前 NRE 是 CreateNewIssue + StartIssueQuest 一起调导致的；
        ///   单独 CreateNewIssue 反汇编确认只做 AfterCreation/入字典/OnNewIssueCreated，无副作用、不启动任务。
        /// - StartIssueQuest 交给玩家在对话里点，保持原版流程。
        /// </summary>
        public void TalkToGiver(Hero giver)
        {
            if (giver == null) { return; }
            try
            {
                // 委托人不再写入 Mod 存档；奖励倍率由 TaskBoardGiverResolver 从原版 IssueManager 动态判断。

                // 找有效 issue 并创建（幂等：已有则不重复）
                if (Campaign.Current != null && Campaign.Current.IssueManager != null)
                {
                    List<PotentialIssueData> issues = Campaign.Current.IssueManager.CheckForIssues(giver);
                    if (issues != null)
                    {
                        PotentialIssueData? chosen = FindValidIssue(issues);
                        if (chosen != null)
                        {
                            PotentialIssueData pid = chosen.Value;
                            // 反汇编确认 CreateNewIssue(in pid, hero) 只创建 IssueBase 并入字典，
                            // 不 StartIssueQuest——正是让对话出现 issue_offer 所需的一步。
                            bool created = Campaign.Current.IssueManager.CreateNewIssue(in pid, giver);
                            ModLogger.Log("[TownComprehensiveServices] 交谈接取：CreateNewIssue " + (created ? "成功" : "失败(已有/条件不符)")
                                + " hero=" + giver.StringId + " issue=" + pid.IssueId);
                            // P1-1：无论成功与否，这个人的候选状态都可能已变，清掉展示缓存。
                            InvalidateGiver(giver);
                        }
                        else
                        {
                            ModLogger.Warn("[TownComprehensiveServices] 交谈接取：未找到有效 issue hero=" + giver.StringId);
                        }
                    }
                }

                UI.TaskBoardWindow.Hide();
                var playerData = new ConversationCharacterData(CharacterObject.PlayerCharacter, null);
                var giverData = new ConversationCharacterData(giver.CharacterObject, null);
                CampaignMapConversation.OpenConversation(playerData, giverData);
                ModLogger.Log("[TownComprehensiveServices] 已打开与委托人 " + giver.StringId + " 的原版对话");
            }
            catch (Exception e)
            {
                ModLogger.Error("打开委托人对话失败", e);
                InformationManager.DisplayMessage(new InformationMessage("打开对话失败：" + e.Message));
            }
        }

        /// <summary>
        /// 定位任务：定位到「接取该任务的定居点」（城镇/城堡/村子），而非任务目标。
        /// ASSEMBLY_CONFIRMED：Settlement 实现 ITrackableCampaignObject，可直接
        /// Campaign.Current.VisualTrackerManager.RegisterObject(settlement) 在地图上显示追踪标记；
        /// 再次点击同一个则用 RemoveTrackedObject(settlement, false) 取消。
        /// 定居点来源优先 IssueBase.IssueSettlement，兜底 giver.CurrentSettlement。
        /// </summary>
        public bool ToggleLocate(Hero giver)
        {
            if (giver == null || Campaign.Current == null || Campaign.Current.VisualTrackerManager == null) { return false; }
            try
            {
                // 找该委托人已创建的 IssueBase，取其 IssueSettlement（接取地）
                Settlement settlement = null;
                IssueManager manager = Campaign.Current.IssueManager;
                if (manager != null)
                {
                    foreach (KeyValuePair<Hero, IssueBase> kv in manager.Issues)
                    {
                        if (kv.Key != null && kv.Key.StringId == giver.StringId && kv.Value != null)
                        { settlement = kv.Value.IssueSettlement; break; }
                    }
                }
                if (settlement == null) { settlement = giver.CurrentSettlement; }
                if (settlement == null)
                {
                    InformationManager.DisplayMessage(new InformationMessage("找不到该委托的接取地点。"));
                    ModLogger.Warn("[TownComprehensiveServices] 定位失败：无接取定居点 hero=" + giver.StringId);
                    return false;
                }

                var vtm = Campaign.Current.VisualTrackerManager;
                bool alreadyTracked = vtm.CheckTracked(settlement);
                if (alreadyTracked)
                {
                    vtm.RemoveTrackedObject(settlement, false);
                    InformationManager.DisplayMessage(new InformationMessage(
                        "已取消定位：" + settlement.Name.ToString()));
                    ModLogger.Log("[TownComprehensiveServices] 定位取消 hero=" + giver.StringId + " settlement=" + settlement.Name);
                }
                else
                {
                    vtm.RegisterObject(settlement);
                    InformationManager.DisplayMessage(new InformationMessage(
                        "已定位接取地点：" + settlement.Name.ToString() + "（退回大地图可见追踪标记）"));
                    ModLogger.Log("[TownComprehensiveServices] 定位成功 hero=" + giver.StringId
                        + " settlement=" + settlement.Name + " (城镇/城堡/村子)");
                }
                UI.TaskBoardWindow.Hide();
                return true;
            }
            catch (Exception e)
            {
                ModLogger.Error("[TownComprehensiveServices] 定位失败", e);
                InformationManager.DisplayMessage(new InformationMessage("定位失败：" + e.Message));
                return false;
            }
        }

        // 接取：先创建 issue，再启动其任务。（v0.5 起由 TalkToGiver 取代，保留兼容）
        public bool AcceptTask(Hero giver, out string message)
        {
            message = "";
            ModLogger.Log("[TownComprehensiveServices] TaskBoardService.AcceptTask hero="
                + (giver == null ? "null" : giver.StringId));

            if (giver == null || Campaign.Current == null || Campaign.Current.IssueManager == null)
            {
                message = "任务面板尚未就绪。";
                return false;
            }

            IssueManager manager = Campaign.Current.IssueManager;
            try
            {
                List<PotentialIssueData> issues = manager.CheckForIssues(giver);
                if (issues == null || issues.Count == 0)
                {
                    message = "该人物目前没有可接的委托。";
                    return false;
                }

                // v0.4.1 修正：不能再取 issues[0]——实测 CheckForIssues 的第一条是无效占位，
                // 直接创建必定失败（菜单接取"委托创建失败"的根因）。改为复用与 TalkToGiver 相同的挑选逻辑。
                PotentialIssueData? chosen = FindValidIssue(issues);
                if (chosen == null)
                {
                    message = "该人物当前没有可接的委托（条件不满足或已被接取）。";
                    return false;
                }
                PotentialIssueData chosenPid = chosen.Value;

                if (!manager.CreateNewIssue(in chosenPid, giver))
                {
                    message = "委托创建失败，可能已被其他系统接管。";
                    return false;
                }

                if (!manager.StartIssueQuest(giver))
                {
                    message = "任务启动失败，请再试一次或到当地对话中接取。";
                    return false;
                }

                message = "已接取 " + giver.Name.ToString() + " 的委托，任务已加入日志。";
                // P1-1：该委托人的候选已经变了，缓存必须立刻作废。
                InvalidateGiver(giver);

                // v0.4：接取后从 IssueManager.Issues 读 IssueBase 详情，显示预计完成时间与金币奖励。
                // ASSEMBLY_CONFIRMED：IssueBase.Title / RewardGold / GetTotalAlternativeSolutionDurationInDays() 均存在。
                try
                {
                    foreach (KeyValuePair<Hero, IssueBase> kv in manager.Issues)
                    {
                        if (kv.Key == null || kv.Key.StringId != giver.StringId) { continue; }
                        IssueBase issue = kv.Value;
                        if (issue == null) { continue; }
                        int days = issue.GetTotalAlternativeSolutionDurationInDays();
                        string title = issue.Title == null ? "委托" : issue.Title.ToString();
                        // v0.4.1 修正：RewardGold 是【属性且 getter 非 public】，属性反射读取。
                        int rewardGold = 0;
                        PropertyInfo rewardProp = IssueRewardGoldProperty;
                        if (rewardProp != null)
                        {
                            object val = rewardProp.GetValue(issue, null);
                            if (val is int) { rewardGold = (int)val; }
                        }
                        string rewardText = rewardGold > 0 ? (rewardGold + " 第纳尔") : "对话中查看";
                        InformationManager.DisplayMessage(new InformationMessage(
                            "委托详情：" + title + " · 预计 " + days + " 天 · 原版金币奖励 " + rewardText
                            + "（完成时按 MCM 奖励倍率补发差额）"));
                        break;
                    }
                }
                catch (Exception ex)
                {
                    ModLogger.Log("[TownComprehensiveServices] 读取委托详情失败：" + ex.Message);
                }
                return true;
            }
            catch (Exception e)
            {
                ModLogger.Log("[TownComprehensiveServices] 接取任务异常", e);
                message = "接取任务时出错：" + e.Message;
                return false;
            }
        }

        private static void RefreshGivers()
        {
            TaskBoardService service = ServiceRegistry.Get<TaskBoardService>();
            _givers = service == null ? new List<Hero>() : service.GetNearbyTaskGivers();
        }

        private static void FillGiverTexts()
        {
            for (int i = 0; i < MaxTaskSlots; i++)
            {
                string varName = "YTMOD_TASK_SLOT_" + i;
                if (i < _givers.Count && _givers[i] != null)
                {
                    // v0.4：优先用展示摘要（含类型/距离）；无摘要时回退旧格式
                    string text = i < _taskSummaries.Count && !string.IsNullOrEmpty(_taskSummaries[i])
                        ? _taskSummaries[i] + " - " + _givers[i].Name.ToString()
                        : (_givers[i].Name.ToString());
                    MBTextManager.SetTextVariable(varName, text, false);
                }
                else
                {
                    MBTextManager.SetTextVariable(varName, "— 空 —", false);
                }
            }
        }

        public void RegisterMenu(CampaignGameStarter starter)
        {
            ModLogger.Log("[TownComprehensiveServices] TaskBoardService.RegisterMenu");

            starter.AddGameMenu(MenuId,
                "任务面板\n" +
                "委托范围：{" + RadiusVariable + "}\n" +
                "可接委托：{" + CountVariable + "} 条\n" +
                "（按 MCM 设置筛选定居点，距离只决定排序；点击即可接取，任务奖励由原版处理）",
                args =>
                {
                    RefreshGivers();
                    TownComprehensiveServicesSettings cfg = TownComprehensiveServicesSettings.Instance;
                    MBTextManager.SetTextVariable(RadiusVariable,
                        cfg == null || cfg.TaskBoardScope == null ? "全部" : cfg.TaskBoardScope.SelectedValue, false);
                    MBTextManager.SetTextVariable(CountVariable, _givers.Count.ToString(), false);
                });

            for (int i = 0; i < MaxTaskSlots; i++)
            {
                int slot = i;
                starter.AddGameMenuOption(MenuId, "task_accept_" + i,
                    "接取：{" + "YTMOD_TASK_SLOT_" + i + "}",
                    args =>
                    {
                        args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                        FillGiverTexts();
                        bool ok = slot < _givers.Count && _givers[slot] != null;
                        args.IsEnabled = ok;
                        if (!ok) { args.Tooltip = new TextObject("该位置暂无可接委托。", null); }
                        return true;
                    },
                    args =>
                    {
                        if (slot < _givers.Count && _givers[slot] != null)
                        {
                            string message;
                            AcceptTask(_givers[slot], out message);
                            if (!string.IsNullOrEmpty(message))
                            {
                                InformationManager.DisplayMessage(new InformationMessage(message));
                            }
                            RefreshGivers();
                        }
                    });
            }

            starter.AddGameMenuOption(MenuId, "task_refresh", "刷新附近委托",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => { RefreshGivers(); FillGiverTexts(); });

            starter.AddGameMenuOption(MenuId, "task_back", "返回商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => GameMenu.SwitchToMenu(CommercialStreetMenus.MainMenuId));

            starter.AddGameMenuOption(MenuId, "task_leave", "离开",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                    return true;
                },
                args => CommercialStreetMenus.ReturnToOrigin());
        }

        /// <summary>
        /// 从 CheckForIssues 结果里挑出真正可接的委托：优先 IsValid 且有 OnStartIssue 的，
        /// 其次退让到"有 OnStartIssue 但条件不满足"的（仍要展示条件）。
        /// v0.4.1：原先 TalkToGiver / AcceptTask 各写一份挑选逻辑，AcceptTask 更误取了 issues[0]（无效占位）。
        /// </summary>
        private static PotentialIssueData? FindValidIssue(List<PotentialIssueData> issues)
        {
            if (issues == null || issues.Count == 0) { return null; }

            for (int k = 0; k < issues.Count; k++)
            {
                if (issues[k].IsValid && issues[k].OnStartIssue != null) { return issues[k]; }
            }
            for (int k = 0; k < issues.Count; k++)
            {
                if (issues[k].OnStartIssue != null) { return issues[k]; }
            }
            return null;
        }

        /// <summary>
        /// 把 IssueBase.PreconditionFlags 位掩码转成中文条件说明（ASSEMBLY_CONFIRMED 枚举值）。
        /// </summary>
        private static string FormatPreconditions(int flags)
        {
            if (flags == 0) { return ""; }
            var parts = new List<string>();
            if ((flags & 1) != 0) { parts.Add("关系不足"); }
            if ((flags & 2) != 0) { parts.Add("技能不足"); }
            if ((flags & 4) != 0) { parts.Add("金币不足"); }
            if ((flags & 8) != 0) { parts.Add("声望不足"); }
            if ((flags & 16) != 0) { parts.Add("影响力不足"); }
            if ((flags & 32) != 0) { parts.Add("有伤兵"); }
            if ((flags & 64) != 0) { parts.Add("处于战争"); }
            if ((flags & 128) != 0) { parts.Add("家族等级不足"); }
            if ((flags & 256) != 0) { parts.Add("士兵人数不足"); }
            if ((flags & 512) != 0) { parts.Add("阵营不符"); }
            if ((flags & 1024) != 0) { parts.Add("部队上限不足"); }
            if ((flags & 2048) != 0) { parts.Add("雇佣兵家族"); }
            if ((flags & 16384) != 0) { parts.Add("已是王国领袖"); }
            if ((flags & 32768) != 0) { parts.Add("已拥有该定居点"); }
            if ((flags & 65536) != 0) { parts.Add("同伴名额已满"); }
            return string.Join("、", parts);
        }
    }
}
