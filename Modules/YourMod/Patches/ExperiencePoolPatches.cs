using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.ViewModelCollection.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using YourMod.Behaviors;
using YourMod.Core;

namespace YourMod.Patches
{
    /// <summary>
    /// 经验池运行时（v0.6.0 池化重构）。
    ///
    /// 与 v0.5.x「镜像法」的区别 —— 这次不再伪造 roster 数据：
    ///
    /// - **入池即清零**：士兵获得的经验全部搬进池，随后 element.Xp 写回 0。
    ///   语义是「经验已上缴」，而不是「假装士兵经验有那么多」。存档里不会残留假经验。
    /// - **界面授权**：原版按钮可用性完全基于 Troop.Xp，清零后必然全灰。
    ///   所以 AuthorizeUpgrades 在 InitializeUpgrades 之后按「池余额 / 单人成本」重算
    ///   每个分支的 IsAvailable / AvailableUpgrades（这两个属性有 public setter），
    ///   等级、金币、物品、Perk 四项仍沿用原版口径，一个都不放宽。
    /// - **升级才扣池**：只有真正点下去（UpgradeTroop）才扣池，并在原版校验前把
    ///   element.Xp 临时补到「刚好够」，让 ValidateCommand/扣费/换兵走完整流程。
    ///   原版自己会把这份临时经验扣回 0，士兵身上不留痕迹。
    ///
    /// 为什么不再用镜像：镜像值和池是两个真相源，任何一处没同步都会表现为
    /// 「池里明明有经验，界面说不够」（v0.5.2 实测故障）；批量升级时回填还会按
    /// 扣池后的余额重算，导致 ValidateCommand 失败但池已经扣掉。
    /// </summary>
    internal static class ExperiencePoolRuntime
    {
        // >0 表示正处在「原版自己会读写 element.Xp」的流程里（升级/劝降/重置），
        // 期间完全放手，不入池也不清零。
        private static int _suppress;
        // 重置快照恢复期间完全跳过。
        private static bool _syncing;

        internal static int Suppress { get { return _suppress; } }

        internal static void ResetAll()
        {
            _suppress = 0;
            _syncing = false;
        }

        internal static void BeginSync() { _syncing = true; }
        internal static void EndSync() { _syncing = false; }

        internal static void PushSuppress() { _suppress++; }

        internal static void PopSuppress()
        {
            if (_suppress > 0) { _suppress--; }
        }

        // ------------------------------------------------------------------
        // 「本次界面待确认消耗」记录（v0.6.6）
        //
        // 用途有两个，缺一不可：
        // 1) 界面上「你将支付 135」只显示金币，经验消耗对玩家完全不可见；
        //    这里按 logic 实例累计本次在界面里花掉的池经验，补进同一行提示。
        // 2) PartyScreenLogic.Reset 会把名册恢复到打开界面时的快照（升级被撤销），
        //    但池经验是在 UpgradeTroop 里当场扣掉的，不跟着回滚 → 玩家白亏经验。
        //    所以在 Reset 时按累计值退款。
        //
        // 用「绑定 logic 实例」而不是简单静态计数：新开界面拿到的是新 logic，自动归零，
        // 不会把上一个界面的消耗带到下一个界面。
        // ------------------------------------------------------------------
        private static PartyScreenLogic _spendLogic;
        private static int _pendingSpend;

        /// <summary>记一笔本次界面里已经扣掉的池经验。</summary>
        internal static void AddPendingSpend(PartyScreenLogic logic, int amount)
        {
            if (logic == null || amount <= 0) { return; }
            if (!ReferenceEquals(logic, _spendLogic))
            {
                _spendLogic = logic;
                _pendingSpend = 0;
            }
            _pendingSpend += amount;
        }

        /// <summary>读本次界面累计消耗（界面提示用）。</summary>
        internal static int GetPendingSpend(PartyScreenLogic logic)
        {
            if (logic == null || !ReferenceEquals(logic, _spendLogic)) { return 0; }
            return _pendingSpend;
        }

        /// <summary>
        /// 撤销本次界面的全部消耗：把已扣的池经验退回去，计数归零。
        /// 触发点只有 Reset（重置按钮 / 取消按钮都走这里），Done 成功时只清零不退。
        /// </summary>
        internal static void RefundPendingSpend(PartyScreenLogic logic, string reason)
        {
            if (logic == null || !ReferenceEquals(logic, _spendLogic)) { return; }

            int refund = _pendingSpend;
            _pendingSpend = 0;
            if (refund <= 0) { return; }

            int back = ExperiencePoolBehavior.Add(refund);
            ModLogger.Log("[经验池] " + reason + "：退还经验 " + refund
                + "（实际退回 " + back + "，池=" + ExperiencePoolBehavior.CurrentXp + "）");
        }

        /// <summary>确认消耗（Done 成功）：只清计数，不退款。</summary>
        internal static void ConfirmPendingSpend(PartyScreenLogic logic)
        {
            if (logic == null || !ReferenceEquals(logic, _spendLogic)) { return; }
            int spent = _pendingSpend;
            _pendingSpend = 0;
            if (spent > 0)
            {
                ModLogger.Verbose("[经验池] 界面确认，本次共消耗经验 " + spent);
            }
        }

        /// <summary>该兵种所有升级分支里最高的 XP 成本（阵亡扣回/展示用）。</summary>
        internal static int GetMaxUpgradeXpCost(CharacterObject ch)
        {
            if (ch == null) { return 0; }
            CharacterObject[] targets = ch.UpgradeTargets;
            if (targets == null || targets.Length == 0) { return 0; }

            int max = 0;
            for (int i = 0; i < targets.Length; i++)
            {
                int cost = ch.GetUpgradeXpCost(PartyBase.MainParty, i);
                if (cost > max) { max = cost; }
            }
            return max;
        }

        /// <summary>
        /// OnXpChanged 的业务主体：经验全部上缴，士兵身上清零。
        ///
        /// ASSEMBLY_CONFIRMED：PartyBase.OnXpChanged(TroopRoster roster, ref TroopRosterElement element)，
        /// internal；ref 参数直接指向 roster 内部数组，原生 clamp 也是就地改它。
        /// </summary>
        internal static void OnXpChanged(PartyBase party, TroopRoster roster, ref TroopRosterElement element)
        {
            if (!ExperiencePoolBehavior.IsEnabled) { return; }
            if (_syncing || _suppress > 0) { return; }
            if (party == null || party != PartyBase.MainParty) { return; }
            if (roster == null || roster == party.PrisonRoster) { return; }

            CharacterObject ch = element.Character;
            if (ch == null || ch.IsHero) { return; }
            if (ch.UpgradeTargets == null || ch.UpgradeTargets.Length == 0) { return; }

            int raw = element.Xp;
            if (raw > 0)
            {
                int added = ExperiencePoolBehavior.Add(raw);
                ModLogger.Verbose("[经验池] 入池 +" + added + "（兵种=" + ch.Name
                    + " 获得=" + raw + " 池=" + ExperiencePoolBehavior.CurrentXp + "）");
            }
            else if (raw < 0)
            {
                ModLogger.Verbose("[经验池] 忽略负经验 " + raw + "（兵种=" + ch.Name + "）");
            }

            // 经验已离开士兵：清零。直接改 ref，不走 SetElementXp，不会再触发回调。
            element.Xp = 0;
        }

        /// <summary>
        /// 读档/新战役后把名册里残留的 XP 迁入池并清零。
        ///
        /// 两种来源都要处理：
        /// 1) 从没装过本 Mod 的存档（首次接管）：池为 0 而士兵身上有真实经验 → 全部迁入池，不能凭空消失；
        /// 2) v0.5.x 镜像法留下的镜像值：池里已经记过这笔账 → 直接清零，不重复入池。
        /// </summary>
        internal static void MigrateExistingXp()
        {
            try
            {
                MobileParty party = MobileParty.MainParty;
                if (party == null || party.MemberRoster == null) { return; }

                TroopRoster roster = party.MemberRoster;

                long total = 0;
                for (int i = 0; i < roster.Count; i++)
                {
                    TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                    if (el.Character == null || el.Character.IsHero) { continue; }
                    if (el.Xp > 0) { total += el.Xp; }
                }

                int pool = ExperiencePoolBehavior.CurrentXp;
                if (pool <= 0 && total > 0)
                {
                    int migrated = ExperiencePoolBehavior.Add((int)Math.Min(total, int.MaxValue));
                    ModLogger.Log("[经验池] 首次接管：名册现有经验 " + total + " 点迁入池（实际 " + migrated + "）");
                }
                else if (total > 0)
                {
                    ModLogger.Log("[经验池] 名册残留 " + total + " 点经验直接清零（池已记录，不重复入池）");
                }

                ClearRosterXp(roster);
                ModLogger.Verbose("[经验池] 读档迁移完成，池=" + ExperiencePoolBehavior.CurrentXp);
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] 读档迁移失败", e);
            }
        }

        /// <summary>把名册里所有非英雄的 XP 清零（不触发入池）。</summary>
        internal static void ClearRosterXp(TroopRoster roster)
        {
            PushSuppress();
            try
            {
                for (int i = 0; i < roster.Count; i++)
                {
                    TroopRosterElement el = roster.GetElementCopyAtIndex(i);
                    if (el.Character == null || el.Character.IsHero) { continue; }
                    if (el.Xp != 0) { roster.SetElementXp(i, 0); }
                }
            }
            finally
            {
                PopSuppress();
            }
        }

        /// <summary>全队 XP 清零（卸载前清理 / 池清零后同步）。</summary>
        internal static void ClearAllXp()
        {
            try
            {
                MobileParty party = MobileParty.MainParty;
                if (party == null || party.MemberRoster == null) { return; }
                ClearRosterXp(party.MemberRoster);
                ModLogger.Log("[经验池] 全队经验已清零（池外无残留）");
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] 清零全队经验失败", e);
            }
        }

        private static readonly FieldInfo PartyScreenLogicField =
            typeof(PartyCharacterVM).GetField("_partyScreenLogic", BindingFlags.NonPublic | BindingFlags.Instance);

        private static bool _warnedNoLogic;

        /// <summary>
        /// 部队界面升级授权（v0.6.0 的核心）。
        ///
        /// 原版 InitializeUpgrades 里：
        ///     flag = 目标等级 >= 当前等级 &amp;&amp; Troop.Xp >= 单级成本
        ///     AvailableUpgrades = Min(金币可付人数, 物品可付人数, Xp可付人数, Perk可付人数)
        /// 士兵经验被清零后 Xp 维度必然为 0。这里把「Xp 维度」换成「池余额维度」，
        /// 其余四项（等级/金币/物品/Perk）严格沿用原版算法，不放宽任何条件。
        ///
        /// IsAvailable / AvailableUpgrades 都是 public setter，赋值会触发
        /// OnPropertyChangedWithValue，Gauntlet 按钮状态会立刻刷新。
        /// </summary>
        internal static void AuthorizeUpgrades(PartyCharacterVM vm)
        {
            if (!ExperiencePoolBehavior.IsEnabled) { return; }
            if (vm == null) { return; }
            // 注意：这里**不能**判断 _syncing。Reset 的流程是
            //   ResetLogic → AfterReset → InitializeTroopLists（重建 VM → InitializeUpgrades）
            // 全部发生在 Reset 方法体内，也就是 _syncing 仍为 true 的期间。
            // 授权只读池余额、不写任何数据，被 _syncing 挡掉就会表现为
            // 「点一次重置之后所有升级按钮永久变灰」（v0.6.0 实测）。
            if (vm.Side != PartyScreenLogic.PartyRosterSide.Right) { return; }

            CharacterObject ch = vm.Character;
            if (ch == null || ch.IsHero || vm.IsPrisoner) { return; }
            if (ch.UpgradeTargets == null || ch.UpgradeTargets.Length == 0) { return; }

            PartyScreenLogic logic = PartyScreenLogicField == null ? null
                : PartyScreenLogicField.GetValue(vm) as PartyScreenLogic;
            if (logic == null)
            {
                if (!_warnedNoLogic)
                {
                    _warnedNoLogic = true;
                    ModLogger.Warn("[经验池] 读不到 PartyCharacterVM._partyScreenLogic（字段改名？），"
                        + "升级按钮将退回原版判定（需更新反射字段名）");
                }
                return;
            }

            // 原版在这些场景直接禁用升级（驻军/任务部队等），我们也不越权。
            if (logic.IsTroopUpgradesDisabled) { return; }

            int number = vm.Troop.Number;
            if (number <= 0) { return; }

            int pool = ExperiencePoolBehavior.CurrentXp;
            // P1-3：池空时**不能提前 return** —— 那样按钮会保持上一次的点亮状态。
            // 让 poolCap 自然变成 0，由下面的「熄灭分支」把按钮关掉。
            if (pool < 0) { pool = 0; }

            int goldAvailable = (Hero.MainHero == null ? 0 : Hero.MainHero.Gold)
                + logic.CurrentData.PartyGoldChangeAmount;

            MBBindingList<UpgradeTargetVM> ups = vm.Upgrades;
            if (ups == null || ups.Count == 0) { return; }

            int best = 0;
            int count = Math.Min(ups.Count, ch.UpgradeTargets.Length);

            for (int i = 0; i < count; i++)
            {
                UpgradeTargetVM u = ups[i];
                CharacterObject target = ch.UpgradeTargets[i];
                if (u == null || target == null) { continue; }

                int unitXpCost = ch.GetUpgradeXpCost(PartyBase.MainParty, i);
                if (unitXpCost <= 0) { continue; }

                // 1) 等级：升级目标等级必须不低于当前兵种等级（原版 flag 的前半段）
                if (target.Level < ch.Level) { continue; }

                // 2) 池能付几个
                int poolCap = pool / unitXpCost;
                if (poolCap > number) { poolCap = number; }

                // 3) 金币能付几个
                int goldCap = number;
                int unitGoldCost = ch.GetUpgradeGoldCost(PartyBase.MainParty, i);
                if (unitGoldCost > 0)
                {
                    goldCap = goldAvailable / unitGoldCost;
                    if (goldCap < 0) { goldCap = 0; }
                    if (goldCap > number) { goldCap = number; }
                }

                // 4) 物品能付几个（升骑兵要马之类）
                int itemCap = number;
                if (target.UpgradeRequiresItemFromCategory != null)
                {
                    itemCap = CountCategoryItems(logic, target.UpgradeRequiresItemFromCategory);
                    if (itemCap > number) { itemCap = number; }
                }

                // 5) Perk（只对强盗转正规军有要求）
                int perkCap = number;
                UpgradeRequirementsVM req = u.Requirements;
                if (req != null && req.HasPerkRequirement && !req.IsPerkRequirementMet) { perkCap = 0; }

                int avail = Math.Min(Math.Min(goldCap, itemCap), Math.Min(poolCap, perkCap));
                if (avail < 0) { avail = 0; }
                if (avail > best) { best = avail; }

                // 只有真的能升（等级/金币/物品/Perk 都满足，且池付得起）才点亮按钮。
                // IsInsufficient 保持原版含义：只表示金币或物品不足。
                if (avail > 0)
                {
                    if (!u.IsAvailable) { u.IsAvailable = true; }
                    if (u.AvailableUpgrades != avail) { u.AvailableUpgrades = avail; }
                }
                else
                {
                    // P1-3：原来只点亮不熄灭。同一次界面里池被花光后按钮仍亮，
                    // 玩家点下去才弹「经验池不足」。这里对称熄灭。
                    if (u.IsAvailable) { u.IsAvailable = false; }
                    if (u.AvailableUpgrades != 0) { u.AvailableUpgrades = 0; }
                }
            }

            // best 为 0 时也要回写：否则 VM 上的累计计数停在上一次的旧值，
            // 界面显示"可升 N 个"但一个都点不动。
            if (vm.NumOfUpgradeableTroops != best) { vm.NumOfUpgradeableTroops = best; }
            if (vm.NumOfReadyToUpgradeTroops != best) { vm.NumOfReadyToUpgradeTroops = best; }
            bool upgradable = best > 0;
            if (vm.IsTroopUpgradable != upgradable) { vm.IsTroopUpgradable = upgradable; }
        }

        /// <summary>
        /// P1-3：对当前部队界面的所有兵种重新跑一遍授权。
        ///
        /// 触发时机：`PartyVM.OnPartyGoldChanged`（每次升级/劝降命令后都会调用，
        /// 包括 0 金币的升级），此时池余额已变，必须让按钮立刻反映新余额。
        /// 只改 VM 的展示属性（IsAvailable / AvailableUpgrades），不碰名册数据。
        /// </summary>
        internal static void ReauthorizeAll(PartyVM partyVm)
        {
            if (!ExperiencePoolBehavior.IsEnabled || partyVm == null) { return; }

            ReauthorizeList(partyVm.MainPartyTroops);
            ReauthorizeList(partyVm.OtherPartyTroops);
        }

        private static void ReauthorizeList(MBBindingList<PartyCharacterVM> list)
        {
            if (list == null) { return; }
            for (int i = 0; i < list.Count; i++)
            {
                PartyCharacterVM vm = list[i];
                if (vm == null) { continue; }
                try
                {
                    AuthorizeUpgrades(vm);
                }
                catch (Exception e)
                {
                    ModLogger.Verbose("[经验池] 重新授权单个兵种失败（跳过）", e);
                }
            }
        }

        /// <summary>右侧部队物品栏里某类别物品的总数量。</summary>
        private static int CountCategoryItems(PartyScreenLogic logic, ItemCategory category)
        {
            try
            {
                PartyBase owner = logic.RightOwnerParty;
                if (owner == null || owner.ItemRoster == null) { return 0; }

                int total = 0;
                for (int i = 0; i < owner.ItemRoster.Count; i++)
                {
                    ItemRosterElement el = owner.ItemRoster[i];
                    if (el.EquipmentElement.Item != null
                        && el.EquipmentElement.Item.ItemCategory == category)
                    {
                        total += el.Amount;
                    }
                }
                return total;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>每个 VM 实例只打一次：InitializeUpgrades 会被频繁调用，全量分支日志刷屏。</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartyCharacterVM, object> LoggedVms
            = new System.Runtime.CompilerServices.ConditionalWeakTable<PartyCharacterVM, object>();

        /// <summary>打开部队界面时把每个兵种的判定明细打进日志（一次就能定位卡在哪一环）。</summary>
        internal static void LogUpgradeDiagnostics(PartyCharacterVM vm)
        {
            if (vm == null) { return; }
            object logged;
            if (LoggedVms.TryGetValue(vm, out logged)) { return; }
            LoggedVms.Add(vm, new object());

            if (!ExperiencePoolBehavior.IsEnabled) { return; }
            if (vm == null || vm.Side != PartyScreenLogic.PartyRosterSide.Right) { return; }
            if (vm.Character == null || vm.Character.IsHero || vm.IsPrisoner) { return; }
            if (vm.Character.UpgradeTargets == null || vm.Character.UpgradeTargets.Length == 0) { return; }

            bool upgradesDisabled = false;
            int goldChange = 0;
            try
            {
                PartyScreenLogic logic = PartyScreenLogicField == null ? null
                    : PartyScreenLogicField.GetValue(vm) as PartyScreenLogic;
                if (logic != null)
                {
                    upgradesDisabled = logic.IsTroopUpgradesDisabled;
                    goldChange = logic.CurrentData.PartyGoldChangeAmount;
                }
            }
            catch (Exception) { }

            int gold = Hero.MainHero == null ? 0 : Hero.MainHero.Gold;
            string head = "[经验池][诊断] " + vm.Character.Name + " ×" + vm.Troop.Number
                + " 池=" + ExperiencePoolBehavior.CurrentXp
                + " 金币=" + gold + (goldChange == 0 ? "" : ("(变动" + goldChange + ")"))
                + " 界面禁用=" + (upgradesDisabled ? "是" : "否");

            MBBindingList<UpgradeTargetVM> ups = vm.Upgrades;
            if (ups == null || ups.Count == 0)
            {
                ModLogger.Verbose(head + " | 无升级分支");
                return;
            }

            for (int i = 0; i < ups.Count && i < vm.Character.UpgradeTargets.Length; i++)
            {
                UpgradeTargetVM u = ups[i];
                if (u == null) { continue; }
                UpgradeRequirementsVM req = u.Requirements;
                string itemPart = "-";
                string perkPart = "-";
                if (req != null)
                {
                    itemPart = req.HasItemRequirement ? ("需要物品=" + (req.IsItemRequirementMet ? "满足" : "缺")) : "无物品要求";
                    perkPart = req.HasPerkRequirement ? ("需要Perk=" + (req.IsPerkRequirementMet ? "满足" : "缺")) : "无Perk要求";
                }

                head += Environment.NewLine + "    [分支" + i + "] " + vm.Character.UpgradeTargets[i].Name
                    + " 可用=" + (u.IsAvailable ? "是" : "否")
                    + " 不足=" + (u.IsInsufficient ? "是" : "否")
                    + " 可升=" + u.AvailableUpgrades
                    + " 单人XP=" + vm.Character.GetUpgradeXpCost(PartyBase.MainParty, i)
                    + " 单人金币=" + vm.Character.GetUpgradeGoldCost(PartyBase.MainParty, i)
                    + " " + itemPart + " " + perkPart;
            }
            ModLogger.Verbose(head);
        }
    }

    // =====================================================================

    /// <summary>经验写入拦截：全部上缴进池，士兵身上清零。</summary>
    [HarmonyPatch(typeof(PartyBase), "OnXpChanged")]
    internal static class ExperiencePoolXpHook
    {
        static void Prefix(PartyBase __instance, TroopRoster roster, ref TroopRosterElement element)
        {
            try
            {
                ExperiencePoolRuntime.OnXpChanged(__instance, roster, ref element);
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] OnXpChanged 处理异常（已跳过，原版继续）", e);
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 升级扣池：把池里的经验换成原版认识的「临时 element.Xp」，让校验/扣费/换兵完整跑完。
    ///
    /// 流程：
    /// 1) ValidateCommand 之前把 element.Xp 补到 need（刚好够），否则原版会直接拒绝；
    /// 2) 原版随后自己扣掉 need（回到 0）并完成换兵；
    /// 3) 期间 _suppress > 0，OnXpChanged 完全放手，不会把这份临时经验当新经验入池。
    ///
    /// [HarmonyPriority(700)] —— RBM 的 GateUpgradeOnSupplyTown 是 800，先执行；
    /// __runOriginal 为 false 说明前面的 Prefix 已拒绝，我们既不扣池也不补经验。
    /// </summary>
    [HarmonyPatch(typeof(PartyScreenLogic), "UpgradeTroop")]
    [HarmonyPriority(700)]
    internal static class ExperiencePoolUpgradePatch
    {
        static bool Prefix(PartyScreenLogic __instance, PartyScreenLogic.PartyCommand command,
            bool __runOriginal, ref bool __state)
        {
            try
            {
                if (!__runOriginal)
                {
                    ModLogger.Verbose("[经验池] UpgradeTroop 被其他 Mod 拦截（__runOriginal=false），本次不扣池");
                    return true;
                }
                if (!ExperiencePoolBehavior.IsEnabled) { return true; }
                if (command == null || command.Code != PartyScreenLogic.PartyCommandCode.UpgradeTroop) { return true; }

                CharacterObject ch = command.Character;
                if (ch == null || ch.UpgradeTargets == null) { return true; }
                if (command.UpgradeTarget < 0 || command.UpgradeTarget >= ch.UpgradeTargets.Length) { return true; }
                if (command.TotalNumber <= 0) { return true; }

                TroopRoster roster = __instance.GetRoster(command.RosterSide, command.Type);
                if (roster == null) { return true; }
                int index = roster.FindIndexOfTroop(ch);
                if (index < 0) { return true; }

                int unitCost = ch.GetUpgradeXpCost(PartyBase.MainParty, command.UpgradeTarget);
                if (unitCost <= 0) { return true; }

                // 原版 ValidateCommand 还会检查金币与物品。先自己过一遍：
                // 如果原版注定会拒绝，就**不扣池**，直接放行让原版弹它自己的提示，
                // 避免出现「池扣了、兵没升、还没有任何提示」。
                if (!CanAffordUpgrade(__instance, command, ch)) { return true; }

                int need = unitCost * command.TotalNumber;
                int have = roster.GetElementXp(index);
                int shortfall = need - have;
                if (shortfall <= 0)
                {
                    ModLogger.Verbose("[经验池] 升级走名册经验（无需扣池）：" + ch.Name + " ×" + command.TotalNumber
                        + " 自身=" + have + " 需要=" + need);
                    return true;
                }

                int pool = ExperiencePoolBehavior.CurrentXp;
                if (pool < shortfall)
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        "经验池不足：还需 " + shortfall + " 点（池剩余 " + pool + "）"));
                    ModLogger.Log("[经验池] 升级被拒：" + ch.Name + " ×" + command.TotalNumber
                        + " 需 " + shortfall + "，池仅 " + pool);
                    return false;
                }

                if (!ExperiencePoolBehavior.TrySpend(shortfall)) { return false; }

                // 记入「本次界面消耗」：界面提示要用，Reset 退款也要用。
                ExperiencePoolRuntime.AddPendingSpend(__instance, shortfall);

                ExperiencePoolRuntime.PushSuppress();
                __state = true;

                // 补到刚好够：原版 ValidateCommand 要求 GetElementXp >= cost × 人数。
                roster.SetElementXp(index, need);

                ModLogger.Log("[经验池] 升级扣池 " + shortfall + "（" + ch.Name + " ×" + command.TotalNumber
                    + " 需要=" + need + " 池剩余=" + ExperiencePoolBehavior.CurrentXp + "）");
                return true;
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] UpgradeTroop Prefix 异常（退回原版）", e);
                return true;
            }
        }

        static void Finalizer(bool __state)
        {
            // Finalizer 无论正常返回还是原方法抛异常都会执行，_suppress 不会卡住。
            if (!__state) { return; }
            ExperiencePoolRuntime.PopSuppress();

            // 兜底：万一原版在补完经验后中途失败（人数/势力变化等），
            // 那份"临时经验"会留在名册里。这里统一清零，池外永远不留经验。
            try
            {
                MobileParty party = MobileParty.MainParty;
                if (party != null && party.MemberRoster != null)
                {
                    ExperiencePoolRuntime.ClearRosterXp(party.MemberRoster);
                }
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] 升级后兜底清零失败", e);
            }
        }

        /// <summary>
        /// 复刻原版 ValidateCommand 的金币/物品判定（顺序无关，只回答"原版会不会放行"）。
        /// 不满足时返回 false，让原版自己拒绝并提示，我们不扣池。
        /// </summary>
        private static bool CanAffordUpgrade(PartyScreenLogic logic,
            PartyScreenLogic.PartyCommand command, CharacterObject ch)
        {
            try
            {
                CharacterObject target = ch.UpgradeTargets[command.UpgradeTarget];
                int count = command.TotalNumber;

                // 金币：原版用「该侧领主的钱 + 本次交易变动」。
                int unitGold = ch.GetUpgradeGoldCost(PartyBase.MainParty, command.UpgradeTarget);
                if (unitGold > 0)
                {
                    CharacterObject leader = command.RosterSide == PartyScreenLogic.PartyRosterSide.Left
                        ? logic.LeftPartyLeader : logic.RightPartyLeader;
                    int gold = leader != null && leader.HeroObject != null ? leader.HeroObject.Gold : 0;
                    gold += logic.CurrentData.PartyGoldChangeAmount;
                    if (gold < unitGold * count) { return false; }
                }

                // 物品：升级目标要求的装备类别，右侧部队物品栏里必须有。
                if (target.UpgradeRequiresItemFromCategory != null)
                {
                    PartyBase owner = logic.RightOwnerParty;
                    if (owner == null || owner.ItemRoster == null) { return false; }

                    for (int i = 0; i < owner.ItemRoster.Count; i++)
                    {
                        ItemRosterElement el = owner.ItemRoster[i];
                        if (el.EquipmentElement.Item != null
                            && el.EquipmentElement.Item.ItemCategory == target.UpgradeRequiresItemFromCategory
                            && el.Amount > 0)
                        {
                            return true;
                        }
                    }
                    return false;
                }

                return true;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 劝降囚犯：原版用「扣 element.Xp」当惩罚，而经验已经上缴到池，
    /// 所以改成扣池，原版扣 XP 只是把临时值抹到 0。
    /// </summary>
    [HarmonyPatch(typeof(PartyScreenLogic), "RecruitPrisoner")]
    internal static class ExperiencePoolRecruitPatch
    {
        static bool Prefix(PartyScreenLogic __instance, PartyScreenLogic.PartyCommand command,
            bool __runOriginal, ref bool __state)
        {
            try
            {
                // P1-4：和 UpgradeTroop 对齐。前面的 Prefix（其它 Mod 的手动劝降/接管逻辑）
                // 若已返回 false，原版不会执行，我们再去扣池就是白扣。
                if (!__runOriginal)
                {
                    ModLogger.Verbose("[经验池] RecruitPrisoner 被其他 Mod 拦截（__runOriginal=false），本次不扣池");
                    return true;
                }
                if (!ExperiencePoolBehavior.IsEnabled) { return true; }
                if (command == null) { return true; }

                CharacterObject ch = command.Character;
                if (ch == null || command.TotalNumber <= 0) { return true; }

                int conformity = ch.ConformityNeededToRecruitPrisoner;
                if (conformity <= 0) { return true; }

                // 原版 ValidateCommand 先过可招募判定。不可招募就放行、不扣池，
                // 让原版自己处理（例如等级太高无法劝降），避免池白扣。
                if (!__instance.IsPrisonerRecruitable(command.Type, ch, command.RosterSide))
                {
                    ModLogger.Verbose("[经验池] 劝降前判定不可招募（" + ch.Name + "），不扣池");
                    return true;
                }

                int need = conformity * command.TotalNumber;
                int pool = ExperiencePoolBehavior.CurrentXp;
                if (pool < need)
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        "经验池不足：劝降需要 " + need + " 点（池剩余 " + pool + "）"));
                    return false;
                }

                if (!ExperiencePoolBehavior.TrySpend(need)) { return false; }

                ExperiencePoolRuntime.AddPendingSpend(__instance, need);

                ExperiencePoolRuntime.PushSuppress();
                __state = true;
                ModLogger.Log("[经验池] 劝降扣池 " + need + "（" + ch.Name + " ×" + command.TotalNumber
                    + " 池剩余=" + ExperiencePoolBehavior.CurrentXp + "）");
                return true;
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] RecruitPrisoner Prefix 异常（退回原版）", e);
                return true;
            }
        }

        static void Finalizer(bool __state)
        {
            if (!__state) { return; }
            ExperiencePoolRuntime.PopSuppress();

            // 劝降后囚犯会带着 XP 迁进成员名册，兜底清零，池外不留经验。
            try
            {
                MobileParty party = MobileParty.MainParty;
                if (party != null && party.MemberRoster != null)
                {
                    ExperiencePoolRuntime.ClearRosterXp(party.MemberRoster);
                }
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] 劝降后兜底清零失败", e);
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 取消交易 / Reset 会把 element.Xp 恢复成快照旧值。期间屏蔽经验池，
    /// 结束后统一清零，避免快照值被当成新经验入池。
    /// </summary>
    [HarmonyPatch(typeof(PartyScreenLogic), "Reset")]
    internal static class ExperiencePoolResetPatch
    {
        static void Prefix(PartyScreenLogic __instance)
        {
            // 退款必须在 Prefix 做：Reset 内部会调 AfterReset → OnPartyGoldChanged，
            // 那一瞬间界面就会重新读「你将支付 N 经验」。如果等到 Postfix 才退，
            // 界面读到的还是旧数字，那一行会留在屏幕上不退场。
            ExperiencePoolRuntime.RefundPendingSpend(__instance, "重置/取消");
            ExperiencePoolRuntime.BeginSync();
        }

        static void Postfix(PartyScreenLogic __instance)
        {
            try
            {
                ExperiencePoolRuntime.EndSync();

                MobileParty party = MobileParty.MainParty;
                if (party == null || party.MemberRoster == null) { return; }

                // 快照恢复可能带回旧 XP，统一清零（池才是唯一真相源）。
                ExperiencePoolRuntime.ClearRosterXp(party.MemberRoster);
                ModLogger.Verbose("[经验池] 交易 Reset，名册经验已清零（池="
                    + ExperiencePoolBehavior.CurrentXp + "）");
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] Reset 后清零失败", e);
            }
        }

        static void Finalizer()
        {
            ExperiencePoolRuntime.EndSync();
        }
    }

    // =====================================================================

    /// <summary>
    /// 部队界面升级授权（v0.6.0）。Prefix 不再改名册数据（镜像同步已删除）；
    /// Postfix 在原版算完 IsAvailable 之后按池余额重新点亮按钮，并写出判定明细。
    /// </summary>
    [HarmonyPatch(typeof(PartyCharacterVM), "InitializeUpgrades")]
    internal static class PartyCharacterUpgradeAuthorizePatch
    {
        static void Postfix(PartyCharacterVM __instance)
        {
            try
            {
                ExperiencePoolRuntime.AuthorizeUpgrades(__instance);
            }
            catch (Exception e)
            {
                ModLogger.Error("[经验池] 界面升级授权失败（原版判定保留）", e);
            }

            try
            {
                ExperiencePoolRuntime.LogUpgradeDiagnostics(__instance);
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] 升级诊断日志失败", e);
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 点击升级的落点日志。用来区分三种情况：
    /// 1) 点了，但界面判定（IsAvailable/IsInsufficient）为假 —— 请求根本没发出去；
    /// 2) 点了，请求已提交 —— 后续看 UpgradeTroop 的日志；
    /// 3) __runOriginal=false —— 被别的 Prefix（金币强制升级 / 其他 Mod）接管。
    /// </summary>
    [HarmonyPatch(typeof(UpgradeTargetVM), "ExecuteUpgrade")]
    [HarmonyPriority(300)]
    internal static class UpgradeClickDiagnosticsPatch
    {
        static void Postfix(UpgradeTargetVM __instance, bool __runOriginal)
        {
            try
            {
                if (__instance == null) { return; }

                string verdict;
                if (!__runOriginal)
                {
                    verdict = "→ 被 Prefix 接管（金币强制升级或其它 Mod），原版未执行";
                }
                else if (__instance.IsAvailable && !__instance.IsInsufficient)
                {
                    verdict = "→ 已提交升级请求";
                }
                else
                {
                    verdict = "→ 被界面判定拦下（不会调用 UpgradeTroop）";
                }

                ModLogger.Log("[经验池] 点击升级：可用=" + (__instance.IsAvailable ? "是" : "否")
                    + " 不足=" + (__instance.IsInsufficient ? "是" : "否")
                    + " 可升=" + __instance.AvailableUpgrades + " " + verdict);
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] 点击诊断日志失败", e);
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 界面确认（「完成」按钮）：本次升级真正生效，只清计数、不退款。
    /// ASSEMBLY_CONFIRMED：DoneLogic(bool isForced) 返回 true 表示改动已落账。
    /// </summary>
    [HarmonyPatch(typeof(PartyScreenLogic), "DoneLogic")]
    internal static class ExperiencePoolDonePatch
    {
        static void Postfix(PartyScreenLogic __instance, bool __result)
        {
            try
            {
                if (!__result) { return; }   // 没落账（金币不足等），保持计数不动
                ExperiencePoolRuntime.ConfirmPendingSpend(__instance);
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] DoneLogic 处理异常", e);
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 底部「你将支付 N 经验」行的刷新触发（v0.6.7）。
    ///
    /// 原版 `PartyVM.OnPartyGoldChanged()` 在每次「金币变动量」重算时被调用，
    /// 而 `SetPartyGoldChangeAmount` 无论金额是否变化都会 `PartyGoldChange?.Invoke()`，
    /// 所以每次升级/劝降命令都会走到这里（包括 0 金币升级）。
    /// 我们借这个时机通知自己那行重新取值：
    ///
    ///   BaseViewModelMixin.OnPropertyChanged(name) 的实现就是
    ///   ((ViewModel)ViewModel).OnPropertyChanged(name)，
    /// 所以这里直接对 PartyVM 调用效果完全等价。
    ///
    /// 不用 get_GoldChangeText 的旧方案：那样会把经验塞进金币同一行，
    /// 分隔符是自创的，和原版「一资源一行」的排版习惯不符。
    /// </summary>
    [HarmonyPatch(typeof(PartyVM), "OnPartyGoldChanged")]
    internal static class PartyXpCostLineRefreshPatch
    {
        static void Postfix(PartyVM __instance)
        {
            try
            {
                if (__instance == null) { return; }
                __instance.OnPropertyChanged("ExperienceCostText");

                // P1-3：池余额刚变过（升级扣池 / 重置退款），按钮可用性必须跟着重算，
                // 否则会出现「池已花光但按钮还亮」或「退款到账但按钮仍灰」。
                ExperiencePoolRuntime.ReauthorizeAll(__instance);
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] 经验消耗行刷新失败", e);
            }
        }
    }

    // =====================================================================

    /// <summary>
    /// 劝降囚犯后同样要刷新「你将支付 N 经验」行。
    ///
    /// 升级会顺带触发 OnPartyGoldChanged（金币变动），但**劝降不花金币**，
    /// PartyScreenLogic.RecruitPrisoner 里根本没有 SetPartyGoldChangeAmount，
    /// 所以那个通知不会来。这里补在 PartyVM.ExecuteRecruit 之后手动通知一次。
    /// </summary>
    [HarmonyPatch(typeof(PartyVM), "ExecuteRecruit")]
    internal static class PartyXpCostLineRecruitRefreshPatch
    {
        static void Postfix(PartyVM __instance)
        {
            try
            {
                if (__instance == null) { return; }
                __instance.OnPropertyChanged("ExperienceCostText");

                // 劝降也会扣池：同样重算升级按钮的可用性（P1-3）。
                ExperiencePoolRuntime.ReauthorizeAll(__instance);
            }
            catch (Exception e)
            {
                ModLogger.Verbose("[经验池] 劝降后经验行刷新失败", e);
            }
        }
    }
}
