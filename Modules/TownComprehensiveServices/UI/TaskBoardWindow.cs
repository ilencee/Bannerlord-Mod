using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;
using TownComprehensiveServices.Core;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 任务面板 Gauntlet 窗口（v0.5）。复用已验证的 GauntletLayer + LoadMovie + TopScreen.AddLayer 模式。
    /// prefab 放在 Mod 根目录 GUI/Prefabs/TaskBoardWindow.xml。
    /// </summary>
    public static class TaskBoardWindow
    {
        private const string MovieName = "TaskBoardWindow";
        private const int LayerOrder = 2101;

        private static GauntletLayer _layer;
        private static TaskBoardWindowViewModel _viewModel;
        // v0.4.1：保存 movie 句柄用于显式释放（原实现只 RemoveLayer，movie 与 widget 树一直挂着）。
        private static GauntletMovieIdentifier _movieId;

        public static bool IsOpen { get { return _layer != null; } }

        public static void Show()
        {
            if (_layer != null)
            {
                if (_viewModel != null) { _viewModel.RefreshValues(); }
                return;
            }
            if (ScreenManager.TopScreen == null)
            {
                ModLogger.Warn("任务面板未打开：TopScreen 为空");
                return;
            }
            try
            {
                _viewModel = new TaskBoardWindowViewModel();
                _layer = new GauntletLayer("TownComprehensiveServicesTaskBoard", LayerOrder, false);
                _movieId = _layer.LoadMovie(MovieName, _viewModel);
                _layer.InputRestrictions.SetInputRestrictions(true, (InputUsageMask)7);
                _layer.IsFocusLayer = true;
                ScreenManager.TopScreen.AddLayer(_layer);
                ScreenManager.TrySetFocus(_layer);
                ModLogger.Log("任务面板已打开");
            }
            catch (Exception e)
            {
                ModLogger.Error("任务面板打开失败", e);
                _layer = null;
                _viewModel = null;
            }
        }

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

                // v0.4.1：显式释放 movie（公开 API），否则反复开关任务面板会持续占用内存。
                if (_movieId != null)
                {
                    try { _layer.ReleaseMovie(_movieId); } catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                ModLogger.Warn("关闭任务面板异常", e);
            }
            finally
            {
                _layer = null;
                _viewModel = null;
                _movieId = null;
            }
            ModLogger.Log("任务面板已关闭");
        }
    }
}
