using System;
using System.Globalization;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace AlwaysDaylight
{
    /// <summary>
    /// v1.2.1：只加日志，不改光照逻辑。
    ///
    /// 1) GetAtmosphereModel 的 Postfix 把完整 AtmosphereInfo 逐字段写进日志，
    ///    并算一个稳定 hash，用于和“原版同一时刻”做数值对照。
    /// 2) 战斗中每 5 秒采样 Scene.TimeOfDay / 太阳方向 / 雾 / 曝光，
    ///    用来确认阴影变化是进场烘焙造成的，还是进场后引擎/脚本继续改的。
    /// </summary>
    internal static class DetailedDiagnostics
    {
        private static long _lastLiveSampleTicks;
        private const long LiveSampleIntervalTicks = TimeSpan.TicksPerSecond * 5;

        // 由 SubModule.ApplyPatches 手工注册；不加 [HarmonyPatch] 以免 PatchAll 重复挂载。
        internal static class AtmosphereDetailPatch
        {
            private static void Postfix(AtmosphereInfo __result)
            {
                LogAtmosphere(__result);
            }
        }

        internal static void LogAtmosphere(AtmosphereInfo a)
        {
            try
            {
                StringBuilder fields = new StringBuilder();
                fields.Append("seed=").Append(a.Seed);
                fields.Append(" name=").Append(a.InterpolatedAtmosphereName ?? "(null)");

                fields.Append(" sun[alt=").Append(F(a.SunInfo.Altitude));
                fields.Append(" ang=").Append(F(a.SunInfo.Angle));
                fields.Append(" br=").Append(F(a.SunInfo.Brightness));
                fields.Append(" size=").Append(F(a.SunInfo.Size));
                fields.Append(" ray=").Append(F(a.SunInfo.RayStrength));
                fields.Append(" maxBr=").Append(F(a.SunInfo.MaxBrightness));
                fields.Append(" col=").Append(V(a.SunInfo.Color)).Append(']');

                fields.Append(" sky[br=").Append(F(a.SkyInfo.Brightness)).Append(']');

                fields.Append(" amb[env=").Append(F(a.AmbientInfo.EnvironmentMultiplier));
                fields.Append(" mie=").Append(F(a.AmbientInfo.MieScatterStrength));
                fields.Append(" rayleigh=").Append(F(a.AmbientInfo.RayleighConstant));
                fields.Append(" col=").Append(V(a.AmbientInfo.AmbientColor)).Append(']');

                fields.Append(" fog[den=").Append(F(a.FogInfo.Density));
                fields.Append(" fall=").Append(F(a.FogInfo.Falloff));
                fields.Append(" col=").Append(V(a.FogInfo.Color)).Append(']');

                fields.Append(" post[min=").Append(F(a.PostProInfo.MinExposure));
                fields.Append(" max=").Append(F(a.PostProInfo.MaxExposure));
                fields.Append(" midGray=").Append(F(a.PostProInfo.MiddleGray));
                fields.Append(" brightPass=").Append(F(a.PostProInfo.BrightpassThreshold)).Append(']');

                fields.Append(" time[tod=").Append(F(a.TimeInfo.TimeOfDay));
                fields.Append(" night=").Append(F(a.TimeInfo.NightTimeFactor));
                fields.Append(" winter=").Append(F(a.TimeInfo.WinterTimeFactor));
                fields.Append(" dry=").Append(F(a.TimeInfo.DrynessFactor));
                fields.Append(" season=").Append(a.TimeInfo.Season).Append(']');

                fields.Append(" weather[rain=").Append(F(a.RainInfo.Density));
                fields.Append(" snow=").Append(F(a.SnowInfo.Density));
                fields.Append(" temp=").Append(F(a.AreaInfo.Temperature));
                fields.Append(" humid=").Append(F(a.AreaInfo.Humidity)).Append(']');

                fields.Append(" sea[wave=").Append(F(a.NauticalInfo.WaveStrength));
                fields.Append(" wind=").Append(V2(a.NauticalInfo.WindVector));
                fields.Append(" river=").Append(a.NauticalInfo.IsRiverBattle).Append(']');

                // Seed 与具体秒数有关，对照时可忽略；hash 覆盖全部可读字段。
                int hash = StableHash(fields.ToString());
                string timeContext = Patches.BattleTimeContext.Active
                    ? " realHour=" + F(Patches.BattleTimeContext.OriginalHour)
                      + " appliedHour=" + F(Patches.BattleTimeContext.AppliedHour)
                    : " timeOverride=off";
                Diagnostics.Detailed("ATMOSPHERE hash=" + hash.ToString("X8", CultureInfo.InvariantCulture)
                    + timeContext
                    + " mapHour=" + F(DaylightRuntime.Hour)
                    + " campaignHour=" + F(DaylightRuntime.CampaignHour)
                    + " follow=" + DaylightRuntime.CampaignHourFollowsMap
                    + " " + fields);
            }
            catch (Exception e)
            {
                Diagnostics.Error("DetailedDiagnostics.LogAtmosphere", e);
            }
        }

        /// <summary>战斗中每 5 秒记录一次实时场景光照状态。</summary>
        internal static void Tick()
        {
            try
            {
                Mission mission = Mission.Current;
                if (mission == null)
                {
                    _lastLiveSampleTicks = 0;
                    return;
                }

                long now = DateTime.UtcNow.Ticks;
                if (_lastLiveSampleTicks != 0 && now - _lastLiveSampleTicks < LiveSampleIntervalTicks) { return; }
                _lastLiveSampleTicks = now;

                Scene scene = mission.Scene;
                if (scene == null) { return; }

                float focus = 0f, focusStart = 0f, focusEnd = 0f, exposure = 0f;
                bool vignette = false;
                try { scene.GetPhotoModeFocus(ref focus, ref focusStart, ref focusEnd, ref exposure, ref vignette); }
                catch (Exception) { /* 某些场景不支持照片模式参数 */ }

                float realHour = Campaign.Current == null ? -1f : CampaignTime.Now.CurrentHourInDay;
                Diagnostics.Detailed("LIVE scene='" + mission.SceneName + "'"
                    + " tod=" + F(scene.TimeOfDay)
                    + " isDay=" + scene.IsDayTime
                    + " indoor=" + scene.IsAtmosphereIndoor
                    + " fog=" + F(scene.GetFog())
                    + " sunDir=" + V(scene.GetSunDirection())
                    + " photoExposure=" + F(exposure)
                    + " focus=" + F(focus) + "/" + F(focusStart) + "/" + F(focusEnd)
                    + " realHour=" + F(realHour)
                    + " mapHour=" + F(DaylightRuntime.Hour)
                    + " campaignHour=" + F(DaylightRuntime.CampaignHour));
            }
            catch (Exception e)
            {
                Diagnostics.Error("DetailedDiagnostics.Tick", e);
            }
        }

        private static string F(float v)
        {
            return float.IsNaN(v) ? "NaN" : v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static string V2(Vec2 v)
        {
            return "(" + F(v.X) + "," + F(v.Y) + ")";
        }

        private static string V(Vec3 v)
        {
            return "(" + F(v.X) + "," + F(v.Y) + "," + F(v.Z) + ")";
        }

        private static int StableHash(string s)
        {
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < s.Length; i++)
                {
                    hash ^= s[i];
                    hash *= 16777619u;
                }
                return (int)hash;
            }
        }
    }
}
