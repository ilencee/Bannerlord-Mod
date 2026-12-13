using Helpers;
using System;
using System.Collections.Generic;
using System.Reflection;
using AutoTrader.Warsails;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace AutoTrader
{
    public class TradeBehavior : CampaignBehaviorBase
    {
        private AutoTraderLogic _autoTraderLogic;

        public TradeBehavior(AutoTraderLogic autoTraderLogic)
        {
            _autoTraderLogic = autoTraderLogic;
        }

        // 待触发队列：菜单/定时事件里只做标记，实际的交易界面切换放到 TickEvent 中延迟执行，
        // 避免在 Campaign 事件回调内部 PushState 造成状态机冲突。
        private static bool _pendingMenuTrigger;
        private static bool _pendingMenuIsPort;
        private static bool _pendingDailyTrigger;
        private static bool _pendingCaravanSupply;
        private static int _triggerDelayFrames;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, new Action<CampaignGameStarter>(this.OnGameLoaded));
            CampaignEvents.BeforeGameMenuOpenedEvent.AddNonSerializedListener(this, new Action<MenuCallbackArgs>(this.OnBeforeGameMenuOpened));
            CampaignEvents.OnSettlementLeftEvent.AddNonSerializedListener(this, new Action<MobileParty, Settlement>(this.OnSettlementLeft));
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, new Action(this.OnDailyTick));
            CampaignEvents.TickEvent.AddNonSerializedListener(this, new Action<float>(this.OnTick));
            CampaignEvents.AfterSettlementEntered.AddNonSerializedListener(this,
                new Action<MobileParty, Settlement, Hero>(this.OnSettlementEntered));
        }

        /// <summary>进入据点时标记商队补给，交给 Tick 在无交易界面时执行。</summary>
        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            if (party == null || !party.IsMainParty || settlement == null || !settlement.IsTown)
                return;
            if (!AutoTradeSettings.SafeInstance.SupplyOwnCaravans)
                return;
            _pendingCaravanSupply = true;
        }

        /// <summary>补充优化：每日定时交易只做标记。实际执行放到 OnTick，
        /// 且只在玩家已处于城镇/村庄菜单中时才执行——大地图上没有交易对象，强行弹界面会崩溃。</summary>
        private void OnDailyTick()
        {
            if (!AutoTradeSettings.SafeInstance.AutoTradeDaily)
                return;
            _pendingDailyTrigger = true;
            _triggerDelayFrames = 10;
            AutoTraderHelpers.PrintMessage("每日自动交易：已排队，进入城镇后自动执行。");
        }

        /// <summary>每帧检查待触发队列。延迟若干帧等界面状态稳定后再开交易界面。</summary>
        private void OnTick(float dt)
        {
            if (Campaign.Current == null)
            {
                ClearPendingTriggers();
                return;
            }
            if (_autoTraderLogic == null || _autoTraderLogic.IsTradingActive)
                return;

            // 商队补给独立执行：只要进了城镇、当前没有交易界面就补一次。
            // 必须同时确认没有手动交易界面，否则会和玩家正在进行的交易并发修改商队/城镇库存。
            if (_pendingCaravanSupply)
            {
                _pendingCaravanSupply = false;
                if (Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.IsTown
                    && InventoryScreenHelper.GetActiveInventoryState() == null)
                    CaravanSupply.SupplyOwnCaravansAtCurrentSettlement();
            }

            if (_triggerDelayFrames > 0)
            {
                _triggerDelayFrames--;
                return;
            }
            if (!_pendingMenuTrigger && !_pendingDailyTrigger)
                return;

            bool isPort = _pendingMenuIsPort;
            // 港口标志必须消费即清：否则进过一次港口后，后续每日交易会一直按港口模式执行。
            _pendingMenuIsPort = false;
            _pendingMenuTrigger = false;
            _pendingDailyTrigger = false;

            Settlement current = Settlement.CurrentSettlement;
            if (current == null)
                return;
            if (current.IsTown && !TradeFilters.IsTownAllowed(current.Town))
                return;

            AutoTraderHelpers.PrintMessage("自动交易：在 " + current.Name + " 开始执行。");
            _autoTraderLogic.PerformAutoTrade(false, isPort);
        }

        public override void SyncData(IDataStore dataStore)
        {
        }

        public void AutoTradeGoodsConsequence(MenuCallbackArgs args)
        {
            _autoTraderLogic.PerformAutoTrade(false);
        }

        public void AutoTradePortConsequence(MenuCallbackArgs args)
        {
            _autoTraderLogic.PerformAutoTrade(false, true);
        }

        public void AutoTradePortCargoHoldConsequence(MenuCallbackArgs args)
        {
            _autoTraderLogic.PerformAutoTrade(false, true, true, true);
        }

        public void AutoTradePortPartyInventoryConsequence(MenuCallbackArgs args)
        {
            _autoTraderLogic.PerformAutoTrade(false, false, false, true);
        }

        public void TradePortPartyInventoryConsequence(MenuCallbackArgs args)
        {
            InventoryScreenHelper.OpenScreenAsTrade(Settlement.CurrentSettlement.ItemRoster, Settlement.CurrentSettlement.Town,
                InventoryScreenHelper.InventoryCategoryType.None, null);
        }


        private void OnGameLoaded(CampaignGameStarter campaignGameStarter)
        {
            if (_autoTraderLogic == null)
                return;

            // 这些队列是 static 的：读档/新战役时必须清掉旧战役遗留的触发标记，
            // 否则会出现「进游戏立刻自动交易」或「带着上一个存档的港口标志」。
            ClearPendingTriggers();

            if (campaignGameStarter != null)
                this.AddDialogAndGameMenus(campaignGameStarter);
        }

        // 全自动档 1：记住上次自动交易的地点，避免同一地点重复触发
        private static Settlement _lastAutoTradeSettlement;

        private void OnBeforeGameMenuOpened(MenuCallbackArgs args)
        {
            GameMenu menu = args?.MenuContext?.GameMenu;
            if (menu != null && menu.StringId == "port_menu")
                GroupPortTradeOptions(menu);

            TryAutoTrigger(menu);
        }

        /// <summary>
        /// 补充优化：进入城镇/村庄/港口菜单时自动执行一次交易（仍需玩家点 Done）。
        /// 触发条件：开关开启、当前不在交易中、不在战斗中、该地点尚未自动交易过。
        /// </summary>
        private void TryAutoTrigger(GameMenu menu)
        {
            if (!AutoTradeSettings.SafeInstance.AutoTriggerOnEnter)
                return;
            if (menu == null || _autoTraderLogic == null || _autoTraderLogic.IsTradingActive)
                return;

            string id = menu.StringId;
            bool isSettlementMenu = id == "town" || id == "village" || id == "port_menu";
            if (!isSettlementMenu)
                return;

            Settlement current = Settlement.CurrentSettlement;
            if (current == null || current == _lastAutoTradeSettlement)
                return;

            // 敌对/关系过滤后不允许交易的地点不自动触发
            if (current.IsTown && !TradeFilters.IsTownAllowed(current.Town))
                return;

            _lastAutoTradeSettlement = current;
            // 只做标记，实际开界面放到 Tick，避免菜单切换与交易界面 PushState 冲突
            _pendingMenuTrigger = true;
            _pendingMenuIsPort = id == "port_menu";
            _triggerDelayFrames = 10;
            AutoTraderHelpers.PrintMessage("自动交易：进入 " + current.Name + "，已排队执行。");
        }

        /// <summary>离开据点时清除记忆，使下次进入可再次自动交易。</summary>
        private void OnSettlementLeft(MobileParty party, Settlement settlement)
        {
            if (party != null && party.IsMainParty)
            {
                _lastAutoTradeSettlement = null;
                _pendingMenuTrigger = false;
                _pendingDailyTrigger = false;
                _pendingCaravanSupply = false;
                _triggerDelayFrames = 0;
            }
        }

        private static void ClearPendingTriggers()
        {
            _pendingMenuTrigger = false;
            _pendingMenuIsPort = false;
            _pendingDailyTrigger = false;
            _pendingCaravanSupply = false;
            _triggerDelayFrames = 0;
            _lastAutoTradeSettlement = null;
        }

        /// <summary>
        /// Moves the AutoTrader port options next to the port's own "Trade" option, so all trade buttons sit together.
        /// Runs each time the port menu opens, so options other mods add at any point are already there.
        /// </summary>
        private void GroupPortTradeOptions(GameMenu portMenu)
        {
            try
            {
                List<GameMenuOption> options = portMenu.MenuOptions as List<GameMenuOption>;
                if (options == null)
                    return;

                // Order: autotrade (cargo hold), autotrade (party inventory), Trade, Trade (party inventory)
                string[] beforeTradeIds = { "autotrade_port", "autotrade_port_cargo_hold", "autotrade_port_party" };
                string[] afterTradeIds = { "trade_port_party" };

                // The War Sails port "Trade" option (Cargo Holds reroutes it to the cargo hold)
                GameMenuOption tradeOption = options.Find(o => IsPortTradeOption(o, beforeTradeIds, afterTradeIds));
                if (tradeOption == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("GroupPortTradeOptions: port trade option not found");
                    return;
                }

                // With Cargo Holds the port "Trade" opens the cargo hold, so label it like our buttons
                if (CargoHoldsCompat.IsAvailable)
                    RenameMenuOption(tradeOption, new TextObject("{=ATManualTradeCargoHold}交易（货舱）", null));

                var before = new List<GameMenuOption>();
                foreach (string id in beforeTradeIds)
                {
                    GameMenuOption option = options.Find(o => o.IdString == id);
                    if (option != null)
                    {
                        options.Remove(option);
                        before.Add(option);
                    }
                }
                var after = new List<GameMenuOption>();
                foreach (string id in afterTradeIds)
                {
                    GameMenuOption option = options.Find(o => o.IdString == id);
                    if (option != null)
                    {
                        options.Remove(option);
                        after.Add(option);
                    }
                }

                int tradeIndex = options.IndexOf(tradeOption);
                options.InsertRange(tradeIndex + 1, after);
                options.InsertRange(tradeIndex, before);
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.PrintDebugMessage("GroupPortTradeOptions: " + ex.Message);
            }
        }

        private static bool _renameFailureReported = false;

        private static void RenameMenuOption(GameMenuOption option, TextObject text)
        {
            try
            {
                // GameMenuOption.Text has a non-public setter
                var setter = typeof(GameMenuOption).GetProperty("Text", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetSetMethod(true);
                if (setter != null)
                    setter.Invoke(option, new object[] { text });

                // Fall back to the compiler-generated backing field
                if (option.Text != text)
                {
                    var field = typeof(GameMenuOption).GetField("<Text>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (field != null)
                        field.SetValue(option, text);
                }

                if (option.Text != text)
                    throw new InvalidOperationException("Text could not be set");
            }
            catch (Exception ex)
            {
                if (!_renameFailureReported)
                {
                    _renameFailureReported = true;
                    AutoTraderHelpers.PrintMessage("自动交易：无法重命名港口交易选项：" + ex.Message);
                }
            }
        }

        private static bool IsPortTradeOption(GameMenuOption option, string[] beforeTradeIds, string[] afterTradeIds)
        {
            if (option == null || Array.IndexOf(beforeTradeIds, option.IdString) >= 0 || Array.IndexOf(afterTradeIds, option.IdString) >= 0)
                return false;
            if (option.OnConsequence != null && option.OnConsequence.Method.Name == "trade_on_consequence")
                return true;
            return option.IdString != null && option.IdString.IndexOf("trade", StringComparison.OrdinalIgnoreCase) >= 0
                && option.OptionLeaveType == GameMenuOption.LeaveType.Trade;
        }

        private bool AutoTradeGoodsCondition(MenuCallbackArgs args)
        {
            bool shouldBeDisabled;
            TextObject disabledText;
            bool canPlayerDo = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(Settlement.CurrentSettlement, SettlementAccessModel.SettlementAction.Trade, out shouldBeDisabled, out disabledText);
            args.optionLeaveType = GameMenuOption.LeaveType.Trade;
            return MenuHelper.SetOptionProperties(args, canPlayerDo, shouldBeDisabled, disabledText);
        }

        private bool AutoTradeGoodsVillageCondition(MenuCallbackArgs args)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.Trade;
            return MenuHelper.SetOptionProperties(args, true, false, new TextObject("", null));
        }

        private bool AutoTradeGoodsCaravanCondition()
        {
            return true;
        }

        private void AutoTradeGoodsCaravanConsequence()
        {
            _autoTraderLogic.PerformAutoTrade(true);
            PlayerEncounter.LeaveEncounter = true;
        }

        private void AddDialogAndGameMenus(CampaignGameStarter campaignGameStarter)
        {
            if (campaignGameStarter != null)
            {
                campaignGameStarter.AddGameMenuOption("town", "autotrader_town", new TextObject("{=ATTrade}自动交易货物", null).ToString(),
                    new GameMenuOption.OnConditionDelegate(this.AutoTradeGoodsCondition),
                    new GameMenuOption.OnConsequenceDelegate(this.AutoTradeGoodsConsequence), false, 4, false);
                campaignGameStarter.AddGameMenuOption("village", "autotrader_village", new TextObject("{=ATTrade}自动交易货物", null).ToString(),
                    new GameMenuOption.OnConditionDelegate(this.AutoTradeGoodsVillageCondition),
                    new GameMenuOption.OnConsequenceDelegate(this.AutoTradeGoodsConsequence), false, 4, false);

                // Caravan
                campaignGameStarter.AddPlayerLine("caravan_buy_products", "caravan_talk",
                    "close_window", "{=ATCaravan}我想看看您的货物。（自动交易）", 
                    new ConversationSentence.OnConditionDelegate(this.AutoTradeGoodsCaravanCondition),
                    new ConversationSentence.OnConsequenceDelegate(this.AutoTradeGoodsCaravanConsequence), 100, null, null);

                // Naval Campaign
                campaignGameStarter.AddGameMenuOption("naval_storyline_virtualport", "autotrade_naval_campaign", "{=ATTrade}自动交易货物", 
                    new GameMenuOption.OnConditionDelegate(this.AutoTradeNavalCampaignCondition), new GameMenuOption.OnConsequenceDelegate(this.AutoTradePortConsequence), false, 4, false, null);

                // Ports
                campaignGameStarter.AddGameMenuOption("port_menu", "autotrade_port", "{=ATTrade}自动交易货物",
                    new GameMenuOption.OnConditionDelegate(this.AutoTradePortCondition), new GameMenuOption.OnConsequenceDelegate(this.AutoTradePortConsequence), false, 4, false, null);

                // Ports with Cargo Holds: trade with the fleet's hold or with the party inventory
                campaignGameStarter.AddGameMenuOption("port_menu", "autotrade_port_cargo_hold", "{=ATTradeCargoHold}自动交易货物（货舱）",
                    new GameMenuOption.OnConditionDelegate(this.AutoTradePortCargoHoldCondition), new GameMenuOption.OnConsequenceDelegate(this.AutoTradePortCargoHoldConsequence), false, 4, false, null);
                campaignGameStarter.AddGameMenuOption("port_menu", "autotrade_port_party", "{=ATTradePartyInventory}自动交易货物（队伍背包）",
                    new GameMenuOption.OnConditionDelegate(this.PortPartyInventoryCondition), new GameMenuOption.OnConsequenceDelegate(this.AutoTradePortPartyInventoryConsequence), false, 4, false, null);
                campaignGameStarter.AddGameMenuOption("port_menu", "trade_port_party", "{=ATManualTradePartyInventory}交易（队伍背包）",
                    new GameMenuOption.OnConditionDelegate(this.PortPartyInventoryCondition), new GameMenuOption.OnConsequenceDelegate(this.TradePortPartyInventoryConsequence), false, 4, false, null);
            }
        }

        private bool AutoTradeNavalCampaignCondition(MenuCallbackArgs args)
        {
            Settlement currentSettlement = Settlement.CurrentSettlement;
            if (currentSettlement == null || currentSettlement.IsUnderSiege)
            {
                return false;
            }

            bool shouldBeDisabled;
            TextObject disabledText;
            bool canPlayerDo = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(Settlement.CurrentSettlement, SettlementAccessModel.SettlementAction.Trade, out shouldBeDisabled, out disabledText);
            args.optionLeaveType = GameMenuOption.LeaveType.Trade;
            return MenuHelper.SetOptionProperties(args, canPlayerDo, shouldBeDisabled, disabledText);
        }

        private bool AutoTradePortCondition(MenuCallbackArgs args)
        {
            // With Cargo Holds the port gets separate cargo hold / party inventory buttons instead
            if (CargoHoldsCompat.IsAvailable)
                return false;
            return AutoTradeNavalCampaignCondition(args);
        }

        private bool AutoTradePortCargoHoldCondition(MenuCallbackArgs args)
        {
            if (!CargoHoldsCompat.IsAvailable || !AutoTradeNavalCampaignCondition(args) || !Settlement.CurrentSettlement.IsTown)
                return false;

            // The cargo hold is only reachable while the fleet is docked here (same rule as Cargo Holds' own trade button)
            if (!CargoHoldsCompat.IsPlayerFleetDockedAt(Settlement.CurrentSettlement))
            {
                args.IsEnabled = false;
                args.Tooltip = new TextObject("{=ATFleetNotDocked}你的舰队未停靠在此港口。", null);
            }
            return true;
        }

        private bool PortPartyInventoryCondition(MenuCallbackArgs args)
        {
            if (!CargoHoldsCompat.IsAvailable || !AutoTradeNavalCampaignCondition(args))
                return false;
            return Settlement.CurrentSettlement.IsTown;
        }

    }
}
