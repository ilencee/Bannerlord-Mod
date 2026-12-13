using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using InformationManager = TaleWorlds.Library.InformationManager;
using InformationMessage = TaleWorlds.Library.InformationMessage;
using TownComprehensiveServices.Behaviors;
using TownComprehensiveServices.Core;
using TownComprehensiveServices.Menus;
using TownComprehensiveServices.Settings;
using TownComprehensiveServices.UI;

namespace TownComprehensiveServices.Services
{
    /// <summary>
    /// 卡拉迪亚银行：存款、取款、查看余额。
    /// 余额写入 TownComprehensiveServicesBehavior（随存档保存），利率从 MCM 读取并每日结算。
    /// 余额不是游戏原生金币，移除 Mod 后不可用；菜单内已明确提示。
    /// 面额通过自定义 GauntletUI 输入框（UI/AmountInputScreen）输入，不做贷款与投资。
    /// </summary>
    public class BankService : IBankService
    {
        public string Id { get { return "bank"; } }
        public string DisplayName { get { return "卡拉迪亚银行"; } }
        public string MenuId { get { return "town_commercial_bank"; } }

        // 菜单文本变量占位符，在 OnInit 中通过 MBTextManager 注入实际数值。
        private const string BalanceVariable = "YTMOD_BANK_BALANCE";
        private const string RateVariable = "YTMOD_BANK_RATE";
        private const string LoanQuotaVariable = "YTMOD_BANK_LOANQUOTA";

        private readonly LoanService _loanService = new LoanService();

        public bool IsAvailable(Town town)
        {
            // 银行只依赖主角金币与 MCM 开关，入口挂在城镇菜单，只需判断开关。
            TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
            return town != null && s != null && s.EnableBank;
        }

        private static TownComprehensiveServicesBehavior GetBehavior()
        {
            // GetCampaignBehavior<T> 是官方提供的查询方式，未注册时返回 null。
            return Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<TownComprehensiveServicesBehavior>();
        }

        public int GetBalance(Hero hero)
        {
            if (hero == null) { return 0; }

            TownComprehensiveServicesBehavior behavior = GetBehavior();
            return behavior == null ? 0 : behavior.GetBalance(hero.StringId);
        }

        public bool Deposit(Hero hero, int amount)
        {
            ModLogger.Log("[TownComprehensiveServices] BankService.Deposit amount=" + amount);

            if (hero == null || amount <= 0) { return false; }

            TownComprehensiveServicesBehavior behavior = GetBehavior();
            if (behavior == null || hero.Gold < amount) { return false; }

            hero.Gold -= amount;
            behavior.SetBalance(hero.StringId, GetBalance(hero) + amount);
            ModLogger.Log("[TownComprehensiveServices] 存款完成，余额=" + GetBalance(hero));
            return true;
        }

        public bool Withdraw(Hero hero, int amount)
        {
            ModLogger.Log("[TownComprehensiveServices] BankService.Withdraw amount=" + amount);

            if (hero == null || amount <= 0) { return false; }

            TownComprehensiveServicesBehavior behavior = GetBehavior();
            if (behavior == null || GetBalance(hero) < amount) { return false; }

            behavior.SetBalance(hero.StringId, GetBalance(hero) - amount);
            hero.Gold += amount;
            ModLogger.Log("[TownComprehensiveServices] 取款完成，余额=" + GetBalance(hero));
            return true;
        }

        public void RegisterMenu(CampaignGameStarter starter)
        {
            ModLogger.Log("[TownComprehensiveServices] BankService.RegisterMenu");

            // AddGameMenu 第三参数是 OnInitDelegate，v1.5.7 / v1.3.x / v1.2.x 签名一致。
            starter.AddGameMenu(
                MenuId,
                "卡拉迪亚银行（全大陆通用）\n当前余额：{" + BalanceVariable + "} 第纳尔\n当前日利率：{" + RateVariable + "}\n可贷额度：{" + LoanQuotaVariable + "} 第纳尔\n（每日结算利息与贷款；利率随全境经济浮动，可在 MCM 调整）\n注意：余额保存在 Mod 存档数据中，移除 Mod 后余额不可用。",
                args =>
                {
                    TownComprehensiveServicesSettings s = TownComprehensiveServicesSettings.Instance;
                    // 显示实际结算利率（含动态经济系数），否则菜单里的数字和每日到账利息对不上。
                    float rate = s == null ? 0f : s.BankInterestRate;
                    TownComprehensiveServicesBehavior behavior = GetBehavior();
                    if (behavior != null) { rate = behavior.GetEffectiveInterestRate(); }
                    MBTextManager.SetTextVariable(BalanceVariable, GetBalance(Hero.MainHero).ToString(), false);
                    MBTextManager.SetTextVariable(RateVariable, rate.ToString("0.0000"), false);
                    MBTextManager.SetTextVariable(LoanQuotaVariable, _loanService.GetMaxLoanAmount(Hero.MainHero).ToString(), false);
                });

            // 存入：输入任意正整数，上限为当前现金。
            starter.AddGameMenuOption(MenuId, "bank_deposit_input", "存入指定金额…",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    args.IsEnabled = Hero.MainHero != null && Hero.MainHero.Gold > 0;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("现金不足。", null); }
                    return true;
                },
                args =>
                {
                    Hero hero = Hero.MainHero;
                    if (hero == null) { return; }
                    AmountInputScreen.Show(
                        "卡拉迪亚银行 - 存款",
                        "当前现金 " + hero.Gold + " 第纳尔，请输入要存入的整数金额。",
                        100,
                        amount =>
                        {
                            if (amount > hero.Gold)
                            {
                                InformationManager.DisplayMessage(new InformationMessage("现金不足，存款未执行。"));
                                return;
                            }
                            if (!Deposit(hero, amount))
                            {
                                InformationManager.DisplayMessage(new InformationMessage("存款失败，请检查金额。"));
                            }
                            else
                            {
                                InformationManager.DisplayMessage(new InformationMessage(
                                    "已存入 " + amount + " 第纳尔，当前余额 " + GetBalance(hero) + "。"));
                            }
                        }, hero.Gold);
                });

            // 取款：输入任意正整数，上限为当前存款余额。
            starter.AddGameMenuOption(MenuId, "bank_withdraw_input", "取出指定金额…",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    int balance = GetBalance(Hero.MainHero);
                    args.IsEnabled = balance > 0;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("存款余额不足。", null); }
                    return true;
                },
                args =>
                {
                    Hero hero = Hero.MainHero;
                    if (hero == null) { return; }
                    int balance = GetBalance(hero);
                    AmountInputScreen.Show(
                        "卡拉迪亚银行 - 取款",
                        "当前存款 " + balance + " 第纳尔，请输入要取出的整数金额。",
                        Math.Min(100, balance),
                        amount =>
                        {
                            if (amount > balance)
                            {
                                InformationManager.DisplayMessage(new InformationMessage("存款不足，取款未执行。"));
                                return;
                            }
                            if (!Withdraw(hero, amount))
                            {
                                InformationManager.DisplayMessage(new InformationMessage("取款失败，请检查金额。"));
                            }
                            else
                            {
                                InformationManager.DisplayMessage(new InformationMessage(
                                    "已取出 " + amount + " 第纳尔，当前余额 " + GetBalance(hero) + "。"));
                            }
                        }, balance);
                });

            // 申请贷款：自选期数（3/6/12），按资格全额放贷
            starter.AddGameMenuOption(MenuId, "bank_loan_apply3", "申请贷款 · 3期",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    args.IsEnabled = _loanService.GetMaxLoanAmount(Hero.MainHero) > 0;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("无可贷额度。", null); }
                    return true;
                },
                args =>
                {
                    string msg; int disbursed;
                    _loanService.ApplyLoan(Hero.MainHero, 3, out msg, out disbursed);
                    InformationManager.DisplayMessage(new InformationMessage(msg));
                    // 刷新菜单：让「查看/结清」选项立即重新计算 IsEnabled，无需退出重进
                    GameMenu.SwitchToMenu(MenuId);
                });

            starter.AddGameMenuOption(MenuId, "bank_loan_apply6", "申请贷款 · 6期",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    args.IsEnabled = _loanService.GetMaxLoanAmount(Hero.MainHero) > 0;
                    return true;
                },
                args =>
                {
                    string msg; int disbursed;
                    _loanService.ApplyLoan(Hero.MainHero, 6, out msg, out disbursed);
                    InformationManager.DisplayMessage(new InformationMessage(msg));
                    GameMenu.SwitchToMenu(MenuId);
                });

            starter.AddGameMenuOption(MenuId, "bank_loan_apply12", "申请贷款 · 12期",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    args.IsEnabled = _loanService.GetMaxLoanAmount(Hero.MainHero) > 0;
                    return true;
                },
                args =>
                {
                    string msg; int disbursed;
                    _loanService.ApplyLoan(Hero.MainHero, 12, out msg, out disbursed);
                    InformationManager.DisplayMessage(new InformationMessage(msg));
                    GameMenu.SwitchToMenu(MenuId);
                });

            // 我的贷款：只读列出摘要
            starter.AddGameMenuOption(MenuId, "bank_loan_list", "查看我的贷款",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Manage; return true; },
                args =>
                {
                    List<string> summaries = _loanService.GetLoanSummaries(Hero.MainHero);
                    if (summaries.Count == 0)
                    {
                        InformationManager.DisplayMessage(new InformationMessage("你目前没有未结贷款。"));
                        return;
                    }
                    for (int i = 0; i < summaries.Count && i < 6; i++)
                    {
                        InformationManager.DisplayMessage(new InformationMessage(summaries[i]));
                    }
                });

            // 提前结清：结清最早一笔（免后续利息）
            starter.AddGameMenuOption(MenuId, "bank_loan_repay", "提前结清最早一笔贷款",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    List<string> ids = _loanService.GetAllLoanIds(Hero.MainHero);
                    args.IsEnabled = ids.Count > 0;
                    if (!args.IsEnabled) { args.Tooltip = new TextObject("没有可结清的贷款。", null); }
                    return true;
                },
                args =>
                {
                    List<string> ids = _loanService.GetAllLoanIds(Hero.MainHero);
                    if (ids.Count == 0) { return; }
                    string msg;
                    _loanService.EarlyRepay(Hero.MainHero, ids[0], out msg);
                    InformationManager.DisplayMessage(new InformationMessage(msg));
                    GameMenu.SwitchToMenu(MenuId); // 结清后刷新菜单状态
                });

            starter.AddGameMenuOption(MenuId, "bank_back", "返回商业街",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                    return true;
                },
                args => GameMenu.SwitchToMenu(CommercialStreetMenus.MainMenuId));

            starter.AddGameMenuOption(MenuId, "bank_leave", "离开",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                    return true;
                },
                args => CommercialStreetMenus.ReturnToOrigin());
        }
    }
}
