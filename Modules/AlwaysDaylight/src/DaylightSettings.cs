using System;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using TaleWorlds.MountAndBlade;

namespace AlwaysDaylight
{
    /// <summary>
    /// In-game Mod Options page, provided by MCM (MBOptionScreen v5).
    ///
    /// Each property is a live bridge to DaylightRuntime. MCM calls the setter
    /// the moment the player changes a value, and every Harmony patch reads the
    /// runtime field on each call - so changes take effect on the next frame.
    /// MCM owns persistence (JSON under Configs\ModSettings), this mod writes
    /// nothing to the save game.
    ///
    /// Compiled against MCMv5.dll 5.13.1.0 (supports game 1.5.x), which is
    /// already installed and enabled. If MCM is absent, MCM simply never
    /// discovers this class and the compile-time defaults remain in effect.
    /// </summary>
    public sealed class DaylightSettings : AttributeGlobalSettings<DaylightSettings>
    {
        public override string Id => "AlwaysDaylight_v1";
        public override string DisplayName => "光照时间锁定";
        public override string FolderName => "AlwaysDaylight";
        public override string FormatType => "json";

        // ---- General -------------------------------------------------------

        [SettingPropertyBool("启用 Mod 总开关", Order = 0, RequireRestart = false,
            HintText = "关闭后本 Mod 的所有功能全部停用：场景恢复真实昼夜、时钟消失、诊断停止，等同于未安装本 Mod。重新打开立即全部恢复。")]
        [SettingPropertyGroup("常规")]
        public bool ModEnabled
        {
            get { return DaylightRuntime.ModEnabled; }
            set
            {
                bool changed = DaylightRuntime.ModEnabled != value;
                DaylightRuntime.ModEnabled = value;
                if (changed)
                {
                    // Turning the whole mod off: pull the clock out of the native
                    // bar immediately and stop diagnostics. ClockOverlay.Tick
                    // reads ModEnabled every frame, so battle clock detaches too.
                    Patches.MapInfoClockPatch.OnShowClockChanged(value);
                    Diagnostics.Refresh();
                    OnPropertyChanged();
                }
            }
        }

        // 大地图与任务场景各有一个独立范围开关，见下方「范围」分组。

        [SettingPropertyFloatingInteger("大地图光照时间（小时）", 0f, 24f, "0.0", Order = 2, RequireRestart = false,
            HintText = "独立控制大地图画面/地表色阶的锁定时刻。0=午夜，6=清晨，12=正午，18=黄昏，22=晚上，支持小数。默认战役跟随本项；若关闭跟随，则本项不影响战役。")]
        [SettingPropertyGroup("常规")]
        public float VisualHour
        {
            get { return DaylightRuntime.VisualHour; }
            set
            {
                float v = value;
                if (float.IsNaN(v)) { v = 12f; }
                if (v < 0f) { v = 0f; }
                if (v > 24f) { v = 24f; }

                // 战斗中且战役跟随本项时，改地图时刻会改变战役时刻 -> 必须确认。
                bool affectsMission = Mission.Current != null && DaylightRuntime.MissionVisualLocked
                    && DaylightRuntime.CampaignHourFollowsMap
                    && Math.Abs(v - DaylightRuntime.VisualHour) > 0.0001f;
                if (affectsMission)
                {
                    MissionRestart.ProposeHour(v, () => OnPropertyChanged(),
                        (h) => { DaylightRuntime.VisualHour = h; });
                    return;
                }

                DaylightRuntime.VisualHour = v;
                OnPropertyChanged();
            }
        }

        [SettingPropertyBool("战役光照跟随大地图", Order = 3, RequireRestart = false,
            HintText = "默认开启：战役光照时间始终等于大地图光照时间。关闭后战役改用「战役光照时间」独立值；关闭瞬间会冻结当前大地图时刻，不会跳变。战斗中切换若导致战役时刻变化，会弹窗确认并重开野战。")]
        [SettingPropertyGroup("常规")]
        public bool CampaignHourFollowsMap
        {
            get { return DaylightRuntime.CampaignHourFollowsMap; }
            set
            {
                float oldEffective = DaylightRuntime.CampaignHour;
                bool affectsMission = Mission.Current != null && DaylightRuntime.MissionVisualLocked
                    && value && Math.Abs(DaylightRuntime.Hour - oldEffective) > 0.0001f;

                if (affectsMission)
                {
                    MissionRestart.ProposeHour(DaylightRuntime.Hour, () => OnPropertyChanged(),
                        (h) => { DaylightRuntime.CampaignHourFollowsMap = true; });
                    return;
                }

                if (!value && DaylightRuntime.CampaignHourFollowsMap)
                {
                    DaylightRuntime.SnapshotCampaignHourFromMap();
                }
                DaylightRuntime.CampaignHourFollowsMap = value;
                OnPropertyChanged();
            }
        }

        [SettingPropertyFloatingInteger("战役光照时间（小时）", 0f, 24f, "0.0", Order = 4, RequireRestart = false,
            HintText = "战役/战场/城镇/村庄独立使用的锁定时刻，0–24 支持小数。仅在「战役光照跟随大地图」关闭时生效；手动修改本项会自动关闭跟随。战斗中修改会弹窗确认，确定后结束并重开当前野战，取消则完全不修改。")]
        [SettingPropertyGroup("常规")]
        public float CampaignVisualHour
        {
            get { return DaylightRuntime.CampaignHour; }
            set
            {
                float v = value;
                if (float.IsNaN(v)) { v = DaylightRuntime.Hour; }
                if (v < 0f) { v = 0f; }
                if (v > 24f) { v = 24f; }

                // MCM 加载配置时会用当前值调用 setter；值没变就不能当作“手动修改”，
                // 否则会把默认的“跟随=开”误关掉（v1.2.1 的实际 bug）。
                if (Math.Abs(v - DaylightRuntime.CampaignHour) <= 0.0001f)
                {
                    OnPropertyChanged();
                    return;
                }

                // 手动改战役时刻 = 用户想独立控制，自动关闭跟随。
                bool wasFollowing = DaylightRuntime.CampaignHourFollowsMap;

                if (Mission.Current != null && DaylightRuntime.MissionVisualLocked
                    && Math.Abs(v - DaylightRuntime.CampaignHour) > 0.0001f)
                {
                    MissionRestart.ProposeHour(v, () => OnPropertyChanged(), (h) =>
                    {
                        DaylightRuntime.CampaignHourFollowsMap = false;
                        DaylightRuntime.CampaignHour = h;
                    });
                    return;
                }

                if (wasFollowing) { DaylightRuntime.SnapshotCampaignHourFromMap(); }
                DaylightRuntime.CampaignHourFollowsMap = false;
                DaylightRuntime.CampaignHour = v;
                OnPropertyChanged();
                if (wasFollowing) { OnPropertyChanged("CampaignHourFollowsMap"); }
            }
        }

        // ---- Scene scope ---------------------------------------------------

        [SettingPropertyBool("大地图覆盖开关", Order = 3, RequireRestart = false,
            HintText = "独立控制大地图：开启=大地图画面/地表色阶固定为设定的光照时间；关闭=大地图保留游戏真实昼夜。不影响战役场景。")]
        [SettingPropertyGroup("范围")]
        public bool LockCampaignMap
        {
            get { return DaylightRuntime.LockCampaignMap; }
            set
            {
                // Campaign-map colour grade is driven by MapColorGradePatch, which
                // reads this flag live each tick - no mission scene rebuild needed.
                DaylightRuntime.LockCampaignMap = value;
                OnPropertyChanged();
            }
        }

        [SettingPropertyBool("战役覆盖开关", Order = 4, RequireRestart = false,
            HintText = "独立控制战役：开启=进入战场、城镇、村庄等任务场景时，光照按设定的光照时间生成（夜间进战役不再黑）；关闭=这些场景保持游戏真实昼夜。不影响大地图。")]
        [SettingPropertyGroup("范围")]
        public bool LockMissionScenes
        {
            get { return DaylightRuntime.LockMissionScenes; }
            set
            {
                DaylightRuntime.LockMissionScenes = value;
                OnPropertyChanged();
            }
        }

        [SettingPropertyBool("战斗中实时改光照（已失效）", Order = 11, RequireRestart = false,
            HintText = "【仅兼容旧配置，无任何效果】战场环境只在进场时按锁定时刻由游戏原生烘焙。战斗中改时刻会弹窗确认，确认后结束并重开当前野战；取消则完全不修改。")]
        [SettingPropertyGroup("实验性")]
        public bool RelightActiveMission
        {
            get { return DaylightRuntime.RelightActiveMission; }
            set
            {
                // 只保留读写以兼容旧 JSON；v1.1.0 起已无实时重建逻辑。
                DaylightRuntime.RelightActiveMission = value;
                OnPropertyChanged();
            }
        }

        [SettingPropertyBool("玩法判定按真实时间", Order = 6, RequireRestart = false,
            HintText = "开启时坐骑夜间减速、AI 夜间射偏等判定按真实战役时间计算（画面仍是白天）。关闭则这些判定也按白天算。")]
        [SettingPropertyGroup("范围")]
        public bool UseRealTimeForGameplayChecks
        {
            get { return DaylightRuntime.UseRealTimeForGameplayChecks; }
            set
            {
                DaylightRuntime.UseRealTimeForGameplayChecks = value;
                OnPropertyChanged();
            }
        }

        // ---- Clock ---------------------------------------------------------

        [SettingPropertyBool("显示右下角时钟", Order = 7, RequireRestart = false,
            HintText = "时钟独立开关，只由本项控制，与「战役覆盖开关」无关。开启=显示；关闭=隐藏。大地图：精简时间嵌入原生右下角信息栏；战斗：右下角一行紧凑时间。")]
        [SettingPropertyGroup("时钟")]
        public bool ShowClock
        {
            get { return DaylightRuntime.ShowClock; }
            set
            {
                DaylightRuntime.ShowClock = value;
                Patches.MapInfoClockPatch.OnShowClockChanged(value);
                OnPropertyChanged();
            }
        }

        [SettingPropertyBool("时钟显示真实时间", Order = 8, RequireRestart = false,
            HintText = "时间文字左半部分显示战役真实小时（如 23）。真实时间始终在走，游戏里原本看不到具体小时。")]
        [SettingPropertyGroup("时钟")]
        public bool ClockShowReal
        {
            get { return DaylightRuntime.ClockShowReal; }
            set
            {
                DaylightRuntime.ClockShowReal = value;
                OnPropertyChanged();
            }
        }

        [SettingPropertyBool("时钟显示光照时间", Order = 9, RequireRestart = false,
            HintText = "时间文字右半部分显示画面锁定的小时（如 12）。与上一项独立：只开一个=只显示该半边，两个都开=形如 23|12。")]
        [SettingPropertyGroup("时钟")]
        public bool ClockShowVisual
        {
            get { return DaylightRuntime.ClockShowVisual; }
            set
            {
                DaylightRuntime.ClockShowVisual = value;
                OnPropertyChanged();
            }
        }

        // ---- Diagnostics ---------------------------------------------------

        [SettingPropertyBool("诊断日志", Order = 10, RequireRestart = false,
            HintText = "写自检报告到 文档\\Mount and Blade II Bannerlord\\Configs\\ModLogs\\AlwaysDaylight.log。排错时开着，平时可关。")]
        [SettingPropertyGroup("诊断")]
        public bool EnableDiagnostics
        {
            get { return DaylightRuntime.EnableDiagnostics; }
            set
            {
                DaylightRuntime.EnableDiagnostics = value;
                Diagnostics.Refresh();
                OnPropertyChanged();
            }
        }
    }
}
