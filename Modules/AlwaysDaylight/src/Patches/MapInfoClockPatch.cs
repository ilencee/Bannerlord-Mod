using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.Map.MapBar;
using TaleWorlds.Core.ViewModelCollection.Information;

namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// Puts the clock INSIDE the game's own bottom-right party info bar instead of
    /// floating a separate translucent panel over it.
    ///
    /// The native bar is MapInfoVM.PrimaryInfoItems - a binding list of
    /// MapInfoItemVM (gold / speed / health / troops / food / morale). Each item is
    /// rendered by the exact same prefab: native background, native font, native
    /// spacing. We simply append one more item and keep its Value refreshed, so it
    /// looks 100% native and moves/resizes with the bar.
    ///
    /// Only the campaign map has this bar. Battle screens keep the small standalone
    /// clock (see ClockOverlay) because there is no native info bar to attach to.
    /// </summary>
    internal static class MapInfoClockPatch
    {
        private const string ClockItemId = "always_daylight_clock";

        // One clock item per MapInfoVM instance (a new VM is built per campaign).
        // MCM setter 可能在非 UI 线程触发清理，必须用并发集合避免枚举时写入损坏集合。
        private static readonly ConcurrentDictionary<MapInfoVM, MapInfoItemVM> Clocks =
            new ConcurrentDictionary<MapInfoVM, MapInfoItemVM>();

        /// <summary>
        /// Postfix on MapInfoVM.CreateItems(): the native method clears PrimaryInfoItems
        /// and rebuilds it, so we add our clock after that.
        /// </summary>
        internal static void OnCreateItems(MapInfoVM __instance)
        {
            try
            {
                if (__instance == null || __instance.PrimaryInfoItems == null)
                {
                    return;
                }

                // A fresh CreateItems means a MapInfoVM was just (re)built - normally
                // when entering a new campaign or loading a save. VM instances from
                // earlier campaigns were abandoned but still held as dictionary keys,
                // leaking one VM + item per switch. Only ONE MapInfoVM backs the live
                // map info bar at a time, so every other entry is stale.
                RemoveStaleClocks(__instance);

                // The native method just cleared the list, so any item we had is gone.
                MapInfoItemVM ignored;
                Clocks.TryRemove(__instance, out ignored);

                if (!ShouldShow())
                {
                    return;
                }

                AddClockItem(__instance);
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapInfoClock.CreateItems", e);
            }
        }

        /// <summary>
        /// Drop dictionary entries for MapInfoVM instances that are no longer the
        /// live one. Called when a new bar is built; keeps the map from leaking a
        /// VM + clock item on every campaign switch / save load.
        /// </summary>
        private static void RemoveStaleClocks(MapInfoVM current)
        {
            if (Clocks.Count == 0)
            {
                return;
            }

            var stale = new List<MapInfoVM>();
            foreach (KeyValuePair<MapInfoVM, MapInfoItemVM> kv in Clocks)
            {
                if (!ReferenceEquals(kv.Key, current))
                {
                    stale.Add(kv.Key);
                }
            }

            MapInfoItemVM ignored;
            foreach (MapInfoVM vm in stale)
            {
                Clocks.TryRemove(vm, out ignored);
            }
        }

        /// <summary>Create and register one clock item on the given VM, once.</summary>
        private static void AddClockItem(MapInfoVM vm)
        {
            // A real tooltip, built lazily when the mouse hovers (same mechanism
            // the native food/morale/speed items use via ExecuteBeginHint).
            // Value rows use Func<string> so the numbers are live at hover time.
            MapInfoItemVM item = new MapInfoItemVM(ClockItemId, BuildTooltip);
            // Reuse the native "view_distance" icon so the clock blends in
            // without touching any game resource file.
            item.VisualId = "view_distance";
            vm.PrimaryInfoItems.Add(item);
            Clocks[vm] = item;

            Diagnostics.ClockEvent("embedded clock item added to native MapInfoBar");
        }

        /// <summary>
        /// Tooltip shown on hover. Rows mirror the native info-bar tooltips:
        /// a title row, then label/value pairs, then a short explanation.
        /// </summary>
        private static List<TooltipProperty> BuildTooltip()
        {
            var list = new List<TooltipProperty>();
            try
            {
                list.Add(new TooltipProperty(
                    "光照时间锁定 时钟", string.Empty, 0, false,
                    TooltipProperty.TooltipPropertyFlags.Title));

                list.Add(new TooltipProperty(
                    "战役真实时间", () => DescribeHour(true), 0));

                list.Add(new TooltipProperty(
                    "画面光照时间", () => DescribeHour(false), 0));

                // v1.0.3：大地图与战役各自独立开关，说明按实际状态生成（四种组合）。
                list.Add(new TooltipProperty("说明", () => DescribeScope(), 0));
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapInfoClock.BuildTooltip", e);
            }
            return list;
        }

        /// <summary>按两个独立范围开关的实际状态生成说明文字。</summary>
        private static string DescribeScope()
        {
            bool map = DaylightRuntime.ModEnabled && DaylightRuntime.LockCampaignMap;
            bool mission = DaylightRuntime.ModEnabled && DaylightRuntime.LockMissionScenes;
            string mapHour = Math.Floor(DaylightRuntime.Hour).ToString("00");
            string missionHour = Math.Floor(DaylightRuntime.CampaignHour).ToString("00");

            if (map && mission) { return "大地图锁定 " + mapHour + ":00，战役锁定 " + missionHour + ":00；战役真实时间照常流逝。"; }
            if (map) { return "大地图锁定 " + mapHour + ":00；战役保持真实昼夜，战役时间照常流逝。"; }
            if (mission) { return "战役场景锁定 " + missionHour + ":00；大地图保持真实昼夜，战役时间照常流逝。"; }
            return "大地图与战役均为真实昼夜，战役时间照常流逝。";
        }

        /// <summary>Human-readable hour, e.g. "23:00 夜晚" or "12:00 白天".</summary>
        private static string DescribeHour(bool real)
        {
            try
            {
                float hour;
                bool day;
                if (real)
                {
                    if (Campaign.Current == null) return "未开始战役";
                    CampaignTime now = CampaignTime.Now;
                    hour = (float)Math.Floor(now.CurrentHourInDay);
                    day = now.IsDayTime;
                }
                else
                {
                    // 大地图信息栏显示的是「画面光照时间」，必须用大地图自己的 Hour；
                    // 关闭「战役跟随」后 CampaignHour 是战场时刻，不能混用。
                    hour = (float)Math.Floor(DaylightRuntime.Hour);
                    day = DaylightRuntime.Hour >= 2f && DaylightRuntime.Hour < 22f;
                }
                return ((int)hour).ToString("00") + ":00 " + (day ? "白天" : "夜晚");
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapInfoClock.DescribeHour", e);
                return "--:--";
            }
        }

        /// <summary>
        /// Postfix on MapInfoVM.Refresh(): called every ~0.2s (0.1s while fast
        /// forwarding) by MapBarVM.OnRefresh(). Update the compact text in place,
        /// and re-add our item if the clock was switched back on while the map was
        /// already open (CreateItems only runs once, when the bar is first built).
        /// </summary>
        internal static void OnRefresh(MapInfoVM __instance)
        {
            try
            {
                if (__instance == null || __instance.PrimaryInfoItems == null)
                {
                    return;
                }

                MapInfoItemVM item;
                bool tracked = Clocks.TryGetValue(__instance, out item) && item != null;

                if (!ShouldShow())
                {
                    // Belt-and-braces: if an item survived a hide, remove it here.
                    if (tracked)
                    {
                        __instance.PrimaryInfoItems.Remove(item);
                        MapInfoItemVM ignored;
                        Clocks.TryRemove(__instance, out ignored);
                    }
                    return;
                }

                // Setting was turned back on: CreateItems won't run again, so add
                // the item now. One refresh cycle (<=0.2s) later it looks native.
                if (!tracked)
                {
                    AddClockItem(__instance);
                    return;
                }

                string text = BuildClockText();
                if (item.Value != text)
                {
                    item.Value = text;
                }
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapInfoClock.Refresh", e);
            }
        }

        /// <summary>Remove our item when the clock setting is turned off.</summary>
        internal static void OnShowClockChanged(bool show)
        {
            try
            {
                if (show)
                {
                    return;
                }

                foreach (KeyValuePair<MapInfoVM, MapInfoItemVM> kv in new List<KeyValuePair<MapInfoVM, MapInfoItemVM>>(Clocks))
                {
                    try
                    {
                        if (kv.Key != null && kv.Key.PrimaryInfoItems != null && kv.Value != null)
                        {
                            kv.Key.PrimaryInfoItems.Remove(kv.Value);
                            MapInfoItemVM ignored;
                            Clocks.TryRemove(kv.Key, out ignored);
                        }
                    }
                    catch (Exception)
                    {
                        // one stale VM must not stop cleanup
                    }
                }
                Clocks.Clear();
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapInfoClock.ShowClockChanged", e);
            }
        }

        private static bool ShouldShow()
        {
            // v0.5：时钟只由总开关和 ShowClock 控制，不再跟随覆盖范围。
            // 关掉「战役覆盖开关」（只锁大地图）时时钟也应继续显示真实/锁定时刻。
            if (!DaylightRuntime.ModEnabled || !DaylightRuntime.ShowClock) { return false; }
            return DaylightRuntime.ClockShowReal || DaylightRuntime.ClockShowVisual;
        }

        /// <summary>
        /// Compact text that fits the 52px native value widget, e.g. "23|12".
        /// Left = real campaign hour, right = visual hour. "--" means hidden.
        /// </summary>
        internal static string BuildClockText()
        {
            string real = "--";
            string visual = "--";

            try
            {
                if (Campaign.Current != null)
                {
                    if (DaylightRuntime.ClockShowReal)
                    {
                        real = Math.Floor(CampaignTime.Now.CurrentHourInDay).ToString("00");
                    }
                    if (DaylightRuntime.ClockShowVisual)
                    {
                        // 大地图信息栏：右侧显示大地图画面时刻，不用战场 CampaignHour。
                        visual = Math.Floor(DaylightRuntime.Hour).ToString("00");
                    }
                }
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapInfoClock.BuildClockText", e);
            }

            return real + "|" + visual;
        }
    }
}
