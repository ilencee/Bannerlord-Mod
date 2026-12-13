using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace TownComprehensiveServices.Core
{
    /// <summary>
    /// 所有城镇综合服务的统一契约。
    /// 当前已实现：银行、粮仓、诊所、boss直聘、工坊战时保护、任务面板。
    /// </summary>
    public interface ITownService
    {
        // 服务的唯一标识，用于注册表查找和菜单 optionId 前缀。
        string Id { get; }

        // 在服务列表中显示的中文名称。
        string DisplayName { get; }

        // 该服务子菜单的 GameMenu Id，供商业街主菜单统一跳转。
        string MenuId { get; }

        // 该服务在指定城镇是否可用（菜单入口的条件之一）。
        // 商业街入口挂在原版 town 菜单，进入时 town 必不为 null。
        bool IsAvailable(Town town);

        // 注册该服务自己的子菜单。
        // 注意：v1.5.7（以及 v1.2.x / v1.3.x）的 CampaignGameStarter.AddGameMenu 第三参数均为 OnInitDelegate。
        void RegisterMenu(CampaignGameStarter starter);
    }

    /// <summary>
    /// 卡拉迪亚银行：存款、取款、查看余额。
    /// 面额由自定义 GauntletUI 输入框提供；利率从 MCM 读取并每日结算。
    /// 不做贷款、投资、透支。
    /// </summary>
    public interface IBankService : ITownService
    {
        int GetBalance(Hero hero);

        bool Deposit(Hero hero, int amount);

        bool Withdraw(Hero hero, int amount);
    }

    /// <summary>
    /// 城镇粮仓：向当前城镇粮仓出售或捐赠背包中的谷物。
    /// 两者都按当前城镇粮价与 MCM 倍率折算；售卖得金币，捐赠得家族声望。
    /// </summary>
    public interface IGranaryService : ITownService
    {
        // 查询城镇当前存储的谷物数量（仅返回，不改变）。
        int GetStoredGrain(Town town);

        bool SellGrainToGranary(Hero hero, Town town, int amount);

        bool DonateGrainToGranary(Hero hero, Town town, int amount);
    }

    /// <summary>
    /// 战地诊所：只有两个选项——治疗主角与同伴、治疗队伍全体人员。
    /// 收费 = 缺失生命/伤兵数 × 每点收费 × 医术折扣；治疗瞬间完成，无冷却。
    /// </summary>
    public interface IClinicService : ITownService
    {
        bool TreatHeroesAndCompanions(out string message);

        bool TreatEveryone(out string message);
    }

    /// <summary>
    /// boss直聘：当地情报 + 全大陆人才招募。
    /// v0.7.1：招一律走原版流浪者对话；价格/同伴上限/入队时机全部原版决定。
    /// </summary>
    public interface IPigeonService : ITownService
    {
        List<Hero> GetAvailableWanderers();
    }

    /// <summary>
    /// 任务面板：汇总附近定居点的可接委托并直接接取。
    /// 走原版 IssueManager / QuestBase 流程，奖励与追踪由原版系统处理。
    /// </summary>
    public interface ITaskBoardService : ITownService
    {
        List<Hero> GetNearbyTaskGivers();

        bool AcceptTask(Hero giver, out string message);
    }
}
