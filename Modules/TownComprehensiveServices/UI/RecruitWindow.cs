using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;
using TownComprehensiveServices.Core;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 招募人才 Gauntlet 窗口的层管理（v0.4）。
    /// 复用已验证的 GauntletLayer + LoadMovie + TopScreen.AddLayer 模式（参考 AmountInputScreen / AutoTrader）。
    /// prefab 必须放在 Mod 根目录 GUI/Prefabs/RecruitWindow.xml（游戏从那里扫描 LoadMovie）。
    /// </summary>
    public static class RecruitWindow
    {
        private const string MovieName = "RecruitWindow";
        private const int LayerOrder = 2100;

        private static GauntletLayer _layer;
        private static RecruitWindowViewModel _viewModel;
        // v0.4.1：保存 movie 句柄用于显式释放（原实现只 RemoveLayer，movie 与 widget 树一直挂着）。
        private static GauntletMovieIdentifier _movieId;

        public static bool IsOpen { get { return _layer != null; } }

        public static void Show()
        {
            if (_layer != null)
            {
                // 已打开则刷新并聚焦，不重复创建
                if (_viewModel != null) { _viewModel.RefreshValues(); }
                ModLogger.Log("招募窗口已打开，执行刷新");
                return;
            }
            if (ScreenManager.TopScreen == null)
            {
                ModLogger.Warn("招募窗口未打开：TopScreen 为空");
                return;
            }

            try
            {
                _viewModel = new RecruitWindowViewModel();
                _layer = new GauntletLayer("TownComprehensiveServicesRecruitWindow", LayerOrder, false);
                _movieId = _layer.LoadMovie(MovieName, _viewModel);
                _layer.InputRestrictions.SetInputRestrictions(true, (InputUsageMask)7);
                _layer.IsFocusLayer = true;
                ScreenManager.TopScreen.AddLayer(_layer);
                ScreenManager.TrySetFocus(_layer);
                ModLogger.Log("招募人才窗口已打开");
            }
            catch (Exception e)
            {
                ModLogger.Error("招募窗口打开失败", e);
                _layer = null;
                _viewModel = null;
            }
        }

        /// <summary>每帧检查 Esc 关闭。由 MySubModule.OnApplicationTick 调用。</summary>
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

                // v0.4.1：显式释放 movie（公开 API），否则每次开窗的 widget 树与 30 个 ItemVM 都滞留。
                if (_movieId != null)
                {
                    try { _layer.ReleaseMovie(_movieId); } catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                ModLogger.Warn("关闭招募窗口异常", e);
            }
            finally
            {
                _layer = null;
                _viewModel = null;
                _movieId = null;
            }
            ModLogger.Log("招募人才窗口已关闭");
        }
    }
}
