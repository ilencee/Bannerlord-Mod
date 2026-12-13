using System;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Localization;
using TaleWorlds.Library;

namespace AutoTrader
{
    public class AutoTraderSubModule : MBSubModuleBase
    {
        private AutoTraderLogic _autoTraderLogic;

        protected override void OnSubModuleLoad()
        {
            try
            {
                base.OnSubModuleLoad();
                // MCM 负责配置的加载与持久化；不再读独立的 AutoTraderConfig.xml。
                AutoTraderHelpers.Initialize();
                AutoTraderHelpers.PrintRawLog("[AutoTradePro] OnSubModuleLoad: after init, before logic construct");
                _autoTraderLogic = new AutoTraderLogic(new AutoTraderLogicConnector());
                AutoTraderHelpers.PrintRawLog("[AutoTradePro] OnSubModuleLoad: done");
            }
            catch (System.Exception e)
            {
                // 记录后降级禁用，而不是 rethrow 打断整个模块加载流程（会让游戏直接退出）。
                AutoTraderHelpers.PrintRawLog("[AutoTradePro] OnSubModuleLoad EXCEPTION（自动交易已禁用）: " + e);
                _autoTraderLogic = null;
            }
        }

        public override void OnGameInitializationFinished(Game game)
        {
            AutoTraderHelpers.PrintMessage(new TextObject("{=ATStartup}感谢使用自动交易 Pro！设置请在 MCM 菜单中打开。", null).ToString());

            try
            {
                string fullVersion = ApplicationVersion.FromParametersFile(null).ToString();
                string version = NormalizeVersion(fullVersion);
                string expected = NormalizeVersion(AutoTraderConfig.AutoTraderGameVersion);

                if (!string.IsNullOrEmpty(expected) && !version.Equals(expected, StringComparison.Ordinal))
                {
                    AutoTraderHelpers.PrintMessage(new TextObject("{=ATVersionMismatch}自动交易 Pro 面向 {MOD_GAME_VERSION}，当前游戏为 {GAME_VERSION}，如遇到问题请检查版本。", null)
                        .SetTextVariable("MOD_GAME_VERSION", expected)
                        .SetTextVariable("GAME_VERSION", version).ToString());
                }
            }
            catch (System.Exception e)
            {
                // 读不到 parameters.xml 时不影响进游戏，只是不显示版本提示。
                AutoTraderHelpers.PrintException("AutoTradePro.VersionCheck", e);
            }

            if (AutoTraderConfig.DebugMode)
            {
                AutoTraderHelpers.PrintMessage("警告：自动交易调试模式已开启，交易会显著变慢。");
            }
        }

        private static string NormalizeVersion(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) { return string.Empty; }
            string[] parts = value.Trim().TrimStart('v', 'V').Split('.');
            int count = Math.Min(3, parts.Length);
            var normalized = new string[count];
            for (int i = 0; i < count; i++)
            {
                normalized[i] = parts[i];
            }
            return string.Join(".", normalized);
        }

        protected override void OnApplicationTick(float dt)
        {
            if (Game.Current != null && _autoTraderLogic != null)
            {
                _autoTraderLogic.OnApplicationTick();
            }
        }

        protected override void InitializeGameStarter(Game game, IGameStarter gameStarterObject)
        {
            if (game.GameType is Campaign && _autoTraderLogic != null)
            {
                CampaignGameStarter gameInitializer = (CampaignGameStarter)gameStarterObject;
                gameInitializer.AddBehavior(new TradeBehavior(_autoTraderLogic));
            }
        }
    }
}
