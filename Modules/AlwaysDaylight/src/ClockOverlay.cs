using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.ScreenSystem;

namespace AlwaysDaylight
{
    /// <summary>
    /// Tiny view model bound to AlwaysDaylightClock.xml (battle clock only).
    /// One string keeps the binding surface minimal.
    /// </summary>
    internal sealed class ClockViewModel : TaleWorlds.Library.ViewModel
    {
        private string _timeText = "--|--";

        [TaleWorlds.Library.DataSourceProperty]
        public string TimeText
        {
            get { return _timeText; }
            set
            {
                if (_timeText != value)
                {
                    _timeText = value;
                    OnPropertyChanged();
                }
            }
        }
    }

    /// <summary>
    /// Battle-only compact clock. The campaign map no longer uses a floating layer:
    /// its time is embedded directly in the native bottom-right info bar by
    /// MapInfoClockPatch. Battle screens have no native info bar, so they keep a
    /// tiny standalone one-line clock.
    ///
    /// Every operation is wrapped in try/catch. A failure temporarily disables the
    /// overlay and schedules a limited retry, so transient UI errors cannot disable
    /// the clock for the whole session and cannot crash the game.
    /// </summary>
    internal static class ClockOverlay
    {
        private const string LayerName = "AlwaysDaylightClock";
        private const string MovieName = "AlwaysDaylightClock";

        private static GauntletLayer _layer;
        private static ClockViewModel _viewModel;
        private static ScreenBase _attachedTo;
        // v1.0.1：保存 LoadMovie 的句柄，Detach 时显式释放。
        // 原实现只 RemoveLayer —— 层移出 Screen 后 ScreenBase.Finalize 不会再遍历它，
        // movie 与 ViewModel 就一直挂着，等于每进出一次战斗泄漏一个 movie。
        private static GauntletMovieIdentifier _movieId;
        private static bool _failed;
        private static long _lastRetryTicks;
        private static readonly long RetryIntervalTicks = TimeSpan.TicksPerSecond * 5L;

        private static string _lastTimeText;
        // The clock shows whole hours; rebuilding its text every frame (60x/s)
        // is pointless. Throttle to 4 updates/second - imperceptible to the eye.
        private static long _lastTextUpdateTicks;
        private const long TextUpdateIntervalTicks = TimeSpan.TicksPerMillisecond * 250;

        // IsTargetScreen runs every frame. Cache the last screen + verdict so the
        // per-frame path is a cheap ReferenceEquals instead of allocating a name
        // string and doing IndexOf 60 times a second.
        private static ScreenBase _lastCheckedScreen;
        private static bool _lastCheckedIsTarget;

        internal static void Tick()
        {
            // v0.5：时钟不再依赖 EnableOverride（覆盖范围），只由总开关与 ShowClock 控制。
            if (!DaylightRuntime.ModEnabled || !DaylightRuntime.ShowClock)
            {
                if (_layer != null || _viewModel != null)
                {
                    Detach();
                }
                return;
            }

            if (_failed)
            {
                long now = DateTime.UtcNow.Ticks;
                if (now - _lastRetryTicks < RetryIntervalTicks) { return; }
                _failed = false;
                _lastRetryTicks = now;
                Diagnostics.ClockEvent("retry after previous failure");
            }

            try
            {
                ScreenBase top = ScreenManager.TopScreen;
                if (top == null || !IsTargetScreen(top))
                {
                    Detach();
                    return;
                }

                if (_layer == null || _viewModel == null || !ReferenceEquals(_attachedTo, top))
                {
                    Attach(top);
                }

                if (_viewModel == null)
                {
                    return;
                }

                UpdateText();
            }
            catch (Exception e)
            {
                Diagnostics.Error("ClockOverlay.Tick", e);
                _failed = true;
                _lastRetryTicks = DateTime.UtcNow.Ticks;
                Detach();
            }
        }

        private static bool IsTargetScreen(ScreenBase screen)
        {
            if (screen == null)
            {
                return false;
            }

            // Same screen instance as last frame: reuse the cached verdict.
            if (ReferenceEquals(screen, _lastCheckedScreen))
            {
                return _lastCheckedIsTarget;
            }

            string name = screen.GetType().Name;
            bool isTarget = !string.IsNullOrEmpty(name) &&
                            name.IndexOf("MissionScreen", StringComparison.OrdinalIgnoreCase) >= 0;

            _lastCheckedScreen = screen;
            _lastCheckedIsTarget = isTarget;
            return isTarget;
        }

        private static void Attach(ScreenBase screen)
        {
            Detach();

            try
            {
                _viewModel = new ClockViewModel();
                _layer = new GauntletLayer(LayerName, 999, false);
                _movieId = _layer.LoadMovie(MovieName, _viewModel);
                screen.AddLayer(_layer);
                _attachedTo = screen;
                Diagnostics.ClockEvent("attached to " + screen.GetType().Name);
            }
            catch (Exception e)
            {
                Diagnostics.Error("ClockOverlay.Attach", e);
                _failed = true;
                _lastRetryTicks = DateTime.UtcNow.Ticks;
                Detach();
            }
        }

        private static void Detach()
        {
            try
            {
                if (_layer != null && _attachedTo != null)
                {
                    _attachedTo.RemoveLayer(_layer);
                    Diagnostics.ClockEvent("detached from " + _attachedTo.GetType().Name);
                }

                // v1.0.1：显式释放 movie（GauntletLayer.OnFinalize 是 protected，用公开的 ReleaseMovie）。
                if (_layer != null && _movieId != null)
                {
                    try { _layer.ReleaseMovie(_movieId); }
                    catch (Exception e) { Diagnostics.Error("ClockOverlay.ReleaseMovie", e); }
                }
            }
            catch (Exception e)
            {
                Diagnostics.Error("ClockOverlay.Detach", e);
            }
            finally
            {
                _layer = null;
                _viewModel = null;
                _attachedTo = null;
                _movieId = null;
                _lastTimeText = null;
                _lastTextUpdateTicks = 0;
            }
        }

        private static void UpdateText()
        {
            long now = DateTime.UtcNow.Ticks;
            if (now - _lastTextUpdateTicks < TextUpdateIntervalTicks)
            {
                return;
            }
            _lastTextUpdateTicks = now;

            // Compact single line, consistent with the native map info bar entry.
            string timeText = Patches.MapInfoClockPatch.BuildClockText();

            if (timeText != _lastTimeText)
            {
                _viewModel.TimeText = timeText;
                _lastTimeText = timeText;
            }
        }
    }
}
