using TownComprehensiveServices.Core;
using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 金额输入面板的层管理。
    /// 写法参考已验证的 AutoTrader（GauntletLayer + LoadMovie + TopScreen.AddLayer），
    /// 不修改任何原版 prefab，因此不依赖 UIExtenderEx 的补丁机制。
    /// </summary>
    public static class AmountInputScreen
    {
        private const string MovieName = "AmountInputScreen";
        private const int LayerOrder = 2000;

        private static GauntletLayer _layer;
        private static AmountInputViewModel _viewModel;
        // v0.4.1：保存 LoadMovie 返回的 movie 句柄，关闭时用它显式释放。
        // 原实现只 RemoveLayer，层被移出 Screen 后 ScreenBase.Finalize 不再遍历它，
        // movie 与整棵 widget 树就一直挂着（每次开关都泄漏一份）。
        private static GauntletMovieIdentifier _movieId;

        public static bool IsOpen { get { return _layer != null; } }

        /// <summary>
        /// 打开输入面板。onConfirm 只在用户点击确认且金额合法时调用。
        /// </summary>
        public static void Show(string title, string hint, int defaultValue, Action<int> onConfirm)
        {
            Show(title, hint, defaultValue, onConfirm, 0);
        }

        /// <summary>
        /// v0.4：带上限的重载，上限用于“最大”按钮和 +100 截断（maxValue=0 表示无上限）。
        /// </summary>
        public static void Show(string title, string hint, int defaultValue, Action<int> onConfirm, int maxValue)
        {
            if (_layer != null || ScreenManager.TopScreen == null)
            {
                ModLogger.Log("[TownComprehensiveServices] 输入面板未打开：已有面板或 TopScreen 为空");
                return;
            }

            _viewModel = new AmountInputViewModel(title, hint, defaultValue, onConfirm, maxValue);
            _layer = new GauntletLayer("TownComprehensiveServicesAmountInput", LayerOrder, false);
            _movieId = _layer.LoadMovie(MovieName, _viewModel);
            _layer.InputRestrictions.SetInputRestrictions(true, (InputUsageMask)7);
            _layer.IsFocusLayer = true;
            ScreenManager.TopScreen.AddLayer(_layer);
            ScreenManager.TrySetFocus(_layer);

            ModLogger.Log("[TownComprehensiveServices] 金额输入面板已打开");
        }

        /// <summary>
        /// 每帧检查 Esc 关闭。由 MySubModule.OnApplicationTick 调用。
        /// </summary>
        public static void Tick()
        {
            if (_layer == null) { return; }
            if (Input.IsKeyReleased(InputKey.Escape)) { Hide(); }
        }

        public static void Hide()
        {
            if (_layer == null) { return; }

            try
            {
                _layer.InputRestrictions.ResetInputRestrictions();
                _layer.IsFocusLayer = false;

                ScreenBase topScreen = ScreenManager.TopScreen;
                if (topScreen != null) { topScreen.RemoveLayer(_layer); }

                // v0.4.1：显式释放 movie（公开 API）。只在层内 ReleaseMovie，不动 protected 的 OnFinalize。
                if (_movieId != null)
                {
                    try { _layer.ReleaseMovie(_movieId); } catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                ModLogger.Log("[TownComprehensiveServices] 关闭输入面板异常", e);
            }
            finally
            {
                _layer = null;
                _viewModel = null;
                _movieId = null;
            }

            ModLogger.Log("[TownComprehensiveServices] 金额输入面板已关闭");
        }
    }
}
