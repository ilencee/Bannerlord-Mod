using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.Core;

namespace AutoTrader
{
    /// <summary>
    /// 实验性：程序自动结算当前交易界面（全自动档 2 / 定时交易的基础）。
    /// 证据：
    /// - InventoryLogic.DoneLogic() 是原版结算核心，Redux 源码里已直接调用它结算后台交易（SOURCE_CONFIRMED）
    /// - GameStateManager.PopState(int) 关闭当前 GameState（ASSEMBLY_CONFIRMED）
    /// - 失败时 InventoryLogic.Reset(true) 回滚（SOURCE_CONFIRMED）
    /// 注意：绕过玩家确认与 Cancel 窗口，行为尚未实机验证（NOT RUN），默认关闭。
    /// </summary>
    public static class AutoComplete
    {
        public static bool TryComplete()
        {
            try
            {
                var state = InventoryScreenHelper.GetActiveInventoryState();
                if (state == null)
                    return false;

                InventoryLogic logic = state.InventoryLogic;
                if (logic == null || !logic.CanPlayerCompleteTransaction())
                {
                    AutoTraderHelpers.PrintMessage("自动结算：交易无法完成（金币/容量不足），已跳过。");
                    return false;
                }

                bool committed = logic.DoneLogic();
                if (!committed)
                {
                    logic.Reset(true);
                    AutoTraderHelpers.PrintMessage("自动结算：结算失败，已回滚。");
                    return false;
                }

                // 结算成功后关闭当前交易界面
                Game.Current.GameStateManager.PopState(0);
                AutoTraderHelpers.PrintMessage("自动结算：交易已结算。");
                return true;
            }
            catch (System.Exception e)
            {
                AutoTraderHelpers.PrintException("AutoComplete.TryComplete", e);
                AutoTraderHelpers.PrintMessage("自动结算异常：" + e.Message);
                return false;
            }
        }
    }
}
