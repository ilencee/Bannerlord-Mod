namespace AlwaysDaylight
{
    /// <summary>
    /// Live, in-memory state of every setting.
    ///
    /// The MCM settings class (DaylightSettings) reads/writes these fields directly,
    /// and all Harmony patches read them on every call. That is what makes an
    /// in-game change take effect on the very next frame - no restart, no reload.
    ///
    /// These defaults let the mod work even if MCM is not installed (the settings
    /// class is simply never discovered).
    /// State is deliberately NOT persisted by this mod: MCM owns persistence.
    /// </summary>
    internal static class DaylightRuntime
    {
        // 总开关：关闭后所有补丁放行、时钟卸载、诊断停止，等同于未安装本 Mod。
        internal static volatile bool ModEnabled = true;

        // 大地图与任务场景两个范围开关完全独立；旧版 EnableOverride 已移除，
        // 旧 JSON 中残留的键会被 MCM 忽略。
        internal static volatile bool LockCampaignMap = true;
        internal static volatile bool LockMissionScenes = true;
        internal static volatile bool UseRealTimeForGameplayChecks = true;

        // 仅用于兼容旧配置：v1.1.0 起已不再实时重建已加载场景的大气。
        // 战场环境只在进场时由游戏按锁定时间原生烘焙，战斗中改时刻走重开野战。
        internal static volatile bool RelightActiveMission = false;

        internal static volatile bool ShowClock = true;
        internal static volatile bool ClockShowReal = true;
        internal static volatile bool ClockShowVisual = false;
        internal static volatile bool EnableDiagnostics = true;

        // v1.2.0：大地图与任务场景各有独立时刻，默认战役跟随大地图。
        // 用 volatile 保证在 UI 线程与游戏Patch回调之间可见；MCM 持久化仍由 MCM 负责。
        internal static volatile float VisualHour = 12f;
        internal static volatile bool CampaignHourFollowsMap = true;
        private static volatile float _campaignHour = float.NaN; // NaN=从未显式设置过

        /// <summary>关闭“跟随”时冻结当前大地图时刻，避免切换瞬间跳变。</summary>
        internal static void SnapshotCampaignHourFromMap()
        {
            _campaignHour = Hour;
        }

        /// <summary>战役场景实际使用的锁定时刻（已按跟随开关解析）。</summary>
        internal static float CampaignHour
        {
            get
            {
                float v = CampaignHourFollowsMap || float.IsNaN(_campaignHour) || float.IsInfinity(_campaignHour)
                    ? VisualHour
                    : _campaignHour;
                if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) { return 0f; }
                if (v > 24f) { return 24f; }
                return v;
            }
            set
            {
                float v = value;
                if (float.IsNaN(v) || float.IsInfinity(v)) { v = Hour; }
                if (v < 0f) { v = 0f; }
                if (v > 24f) { v = 24f; }
                _campaignHour = v;
            }
        }

        /// <summary>大地图画面/色阶是否锁定：由「大地图覆盖开关」单独控制。</summary>
        internal static bool MapVisualLocked
        {
            get { return ModEnabled && LockCampaignMap; }
        }

        /// <summary>
        /// 任务场景（战场/城镇/村庄等）是否锁定：由「战役覆盖开关」单独控制。
        /// 开启时进场大气按 CampaignHour 原生烘焙；关闭时保持真实昼夜。
        /// </summary>
        internal static bool MissionVisualLocked
        {
            get { return ModEnabled && LockMissionScenes; }
        }

        /// <summary>Clamped visual hour, safe against bad values from a config file.</summary>
        internal static float Hour
        {
            get
            {
                float h = VisualHour;
                if (float.IsNaN(h) || h < 0f) return 0f;
                if (h > 24f) return 24f;
                return h;
            }
        }
    }
}
