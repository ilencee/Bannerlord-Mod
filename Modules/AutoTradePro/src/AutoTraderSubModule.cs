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
                AutoTraderHelpers.PrintRawLog("[AutoTradePro] OnSubModuleLoad EXCEPTION: " + e);
                throw;
            }
        }

        public override void OnGameInitializationFinished(Game game)
        {
            AutoTraderHelpers.PrintMessage(new TextObject("{=ATStartup}感谢使用自动交易 Pro！设置请在 Mod 菜单中打开。", null).ToString());

            string fullVersion = ApplicationVersion.FromParametersFile(null).ToString();
            string[] versionParts = fullVersion.Split('.');
            string version = versionParts.Length >= 3
                ? $"{versionParts[0]}.{versionParts[1]}.{versionParts[2]}"
                : fullVersion;

            if (!version.Equals(AutoTraderConfig.AutoTraderGameVersion))
            {
                AutoTraderHelpers.PrintMessage(new TextObject("{=ATVersionMismatch}自动交易 Pro 面向 {MOD_GAME_VERSION}，当前游戏为 {GAME_VERSION}，如遇到问题请检查版本。", null)
                    .SetTextVariable("MOD_GAME_VERSION", AutoTraderConfig.AutoTraderGameVersion)
                    .SetTextVariable("GAME_VERSION", version).ToString());
            }

            if (AutoTraderConfig.DebugMode)
            {
                AutoTraderHelpers.PrintMessage("警告：自动交易调试模式已开启，交易会显著变慢。");
            }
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
            if (game.GameType is Campaign)
            {
                CampaignGameStarter gameInitializer = (CampaignGameStarter)gameStarterObject;
                gameInitializer.AddBehavior(new TradeBehavior(_autoTraderLogic));
            }
        }
    }
}
