using System;
using TaleWorlds.CampaignSystem;

namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// Scene.IsDayTime is a derived boolean, not a rendering input. Rendering follows
    /// Scene.TimeOfDay (which this mod pins to the chosen visual hour); IsDayTime only
    /// feeds gameplay:
    ///   1. GetEnvironmentSpeedFactor: mounts/animals move 10% slower at night
    ///   2. SetAiRelatedProperties: AI shooter error +0.1 at night
    ///
    /// When "玩法判定按真实时间" is on, this patch makes IsDayTime follow the real
    /// CampaignTime so those checks keep the true night state while the scene stays
    /// visually bright. When it is off, the original logic is left alone.
    /// </summary>
    internal static class SceneIsDayTimePatch
    {
        private static bool Prefix(ref bool __result)
        {
            // 只在任务场景画面被锁定时介入；大地图覆盖开关单独控制地图，不影响任务场景。
            if (!DaylightRuntime.MissionVisualLocked ||
                !DaylightRuntime.UseRealTimeForGameplayChecks)
            {
                return true;
            }

            try
            {
                if (Campaign.Current != null)
                {
                    // CampaignTime uses the same 02:00-22:00 window as Scene.IsDayTime.
                    __result = CampaignTime.Now.IsDayTime;
                    Diagnostics.RecordIsDayTime(__result);
                    return false; // skip the original TimeOfDay-based calculation
                }
            }
            catch (Exception e)
            {
                Diagnostics.Error("get_IsDayTime", e);
            }

            return true;
        }
    }
}
