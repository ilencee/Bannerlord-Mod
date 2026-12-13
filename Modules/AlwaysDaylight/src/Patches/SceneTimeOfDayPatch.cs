using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// Scene.TimeOfDay is the engine value that drives sun position, sky and lighting
    /// for mission scenes (battles, towns, villages, hideouts, sieges, etc.).
    /// The setter is a managed method, so a simple Prefix replaces any value the
    /// game tries to write with the visual hour chosen in Mod Options.
    /// CampaignTime / the campaign clock is a completely separate system and is untouched.
    /// Reads the live runtime field on every call, so an in-game setting change
    /// takes effect on the next frame.
    /// Only campaign mission scenes are affected; main menu/editor/multiplayer scenes
    /// and diagnostic calls outside a campaign are left untouched.
    /// </summary>
    internal static class SceneTimeOfDayPatch
    {
        private static bool Prefix(ref float value)
        {
            try
            {
                if (!DaylightRuntime.MissionVisualLocked)
                {
                    return true; // map-only mode / scope off: let real day/night through
                }
                if (Campaign.Current == null || Mission.Current == null)
                {
                    return true; // main menu, editor, multiplayer or pre-campaign scene
                }

                float raw = value;
                value = DaylightRuntime.CampaignHour;
                Diagnostics.RecordTimeOfDay(raw, value);
            }
            catch (Exception e)
            {
                Diagnostics.Error("SceneTimeOfDayPatch.Prefix", e);
            }
            return true;
        }
    }
}
