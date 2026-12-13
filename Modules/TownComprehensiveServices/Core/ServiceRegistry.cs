using TownComprehensiveServices.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using TownComprehensiveServices.Services;

namespace TownComprehensiveServices.Core
{
    /// <summary>
    /// 服务注册表。
    /// 商业街主菜单遍历本注册表生成入口；后续新增服务只需在此处 Add 一次，
    /// 不需要修改主菜单代码。
    /// </summary>
    public static class ServiceRegistry
    {
        private static readonly List<ITownService> _services = new List<ITownService>();

        // 只读视图，防止外部修改注册表。
        public static IReadOnlyList<ITownService> Services
        {
            get { return _services; }
        }

        public static void Initialize()
        {
            ModLogger.Log("[TownComprehensiveServices] ServiceRegistry.Initialize 开始注册服务");

            _services.Clear();

            // v0.4：原「城镇粮仓」已升级为「通用交易增强」——改为原版物品栏交易界面注入
            // （品类倍率 + 捐赠开关，见 TradeEnhancePatches / TradeEnhanceMixin），
            // 不再是独立的城镇菜单服务，故不再注册 GranaryService。
            _services.Add(new BankService());

            // 诊所、boss直聘、任务面板。
            // v0.7.1：工坊保护不再提供城镇菜单，只保留 MCM 设置 + Harmony 补丁；
            // 注册在服务表里就会自动生成商业街入口，所以直接不注册。
            // 入口由 MCM 开关控制，关闭时在菜单中显示“该服务未启用”提示。
            _services.Add(new ClinicService());
            _services.Add(new PigeonService());
            _services.Add(new TaskBoardService());

            ModLogger.Log("[TownComprehensiveServices] ServiceRegistry.Initialize 已注册 " + _services.Count + " 个服务");
        }

        // 按接口类型取服务实例；未找到时返回 null。
        public static T Get<T>() where T : class, ITownService
        {
            for (int i = 0; i < _services.Count; i++)
            {
                T typed = _services[i] as T;
                if (typed != null)
                {
                    return typed;
                }
            }

            return null;
        }
    }
}
