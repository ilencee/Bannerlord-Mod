using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;

namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// 一次进场大气烘焙的时间上下文。
    /// 只在 DefaultMapWeatherModel.GetAtmosphereModel 调用期间存在：
    /// 记录游戏原本要用的时间，并给出所有环境读取共用的目标时间。
    /// 用 [ThreadStatic] + 深度计数，避免重入时内层 Finalizer 提前复位外层。
    /// </summary>
    internal static class BattleTimeContext
    {
        [ThreadStatic] private static int _depth;
        [ThreadStatic] private static CampaignTime _originalNow;
        [ThreadStatic] private static float _originalHour;
        [ThreadStatic] private static CampaignTime _appliedNow;
        [ThreadStatic] private static float _appliedHour;
        [ThreadStatic] private static bool _hasContext;

        internal static bool Active { get { return _depth > 0 && _hasContext; } }
        internal static float AppliedHour { get { return _appliedHour; } }
        internal static CampaignTime AppliedNow { get { return _appliedNow; } }
        internal static float OriginalHour { get { return Active ? _originalHour : float.NaN; } }

        internal static void Begin(CampaignTime realNow, float targetHour)
        {
            // 只有最外层才捕获原始时间并计算目标时间；重入时沿用外层上下文，
            // 否则内层的 Finalizer 会提前复位外层，导致大气生成中途回到真实时间。
            if (_depth == 0)
            {
                _originalNow = realNow;
                _originalHour = realNow.CurrentHourInDay;
                _appliedHour = targetHour;
                _appliedNow = _originalNow - CampaignTime.Hours(_originalHour)
                              + CampaignTime.Hours(targetHour);
                _hasContext = true;
            }
            _depth++;
        }

        internal static void End()
        {
            if (_depth == 0) { return; }
            _depth--;
            if (_depth == 0)
            {
                _originalNow = default(CampaignTime);
                _originalHour = float.NaN;
                _appliedNow = default(CampaignTime);
                _appliedHour = 0f;
                _hasContext = false;
            }
        }
    }

    /// <summary>
    /// v1.3.0：进场大气 100% 走原版生成逻辑，且只在生成那一刻覆盖时间。
    ///
    /// 原版 DefaultMapWeatherModel.GetAtmosphereModel() 同时使用两类时间：
    /// - GetHourOfDay()：决定太阳/天空/曝光；
    /// - CampaignTime.Now：决定季节、天气网格、雨雪、温湿度。
    /// 旧实现把两类时间分散在两处补丁里，且 GetHourOfDay 全局覆盖。
    ///
    /// 现在只创建一个 BattleTimeContext：Prefix 捕获真实时间并算出目标时间，
    /// GetHourOfDay 与 CampaignTime.Now 都从同一个上下文取值，Finalizer 复位。
    /// 游戏按目标时刻自己烘焙出完整 AtmosphereInfo（光照、太阳、天空、天气、
    /// 季节、温湿度、风浪等全部字段），战役时钟本身完全不动。
    /// </summary>
    internal static class VanillaEntryAtmospherePatch
    {
        // 这些 Prefix/Finalizer 由 SubModule.ApplyPatches 手工注册。
        // 故意不加 [HarmonyPatch]：避免以后误用 PatchAll 造成重复补丁。
        internal static class NowPatch
        {
            private static bool Prefix(ref CampaignTime __result)
            {
                try
                {
                    if (!BattleTimeContext.Active) { return true; }
                    __result = BattleTimeContext.AppliedNow;
                    return false;
                }
                catch (Exception e)
                {
                    Diagnostics.Error("VanillaEntryAtmosphere.Now", e);
                    return true;
                }
            }
        }

        internal static class AtmospherePatch
        {
            private static void Prefix()
            {
                try
                {
                    if (!DaylightRuntime.ModEnabled || !DaylightRuntime.MissionVisualLocked) { return; }

                    // 每次调用都 Begin，和 Finalizer 严格配对；重入时 Begin 沿用外层时间。
                    BattleTimeContext.Begin(CampaignTime.Now, DaylightRuntime.CampaignHour);
                }
                catch (Exception e)
                {
                    Diagnostics.Error("VanillaEntryAtmosphere.Begin", e);
                }
            }

            private static void Finalizer()
            {
                try
                {
                    BattleTimeContext.End();
                }
                catch (Exception e)
                {
                    Diagnostics.Error("VanillaEntryAtmosphere.End", e);
                }
            }
        }
    }
}
