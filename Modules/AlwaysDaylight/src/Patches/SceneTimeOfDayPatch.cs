namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// Scene.TimeOfDay is the engine value that drives sun position, sky and lighting
    /// for mission scenes (battles, towns, villages, hideouts, etc.).
    /// The setter is a managed method, so a simple Prefix replaces any value the
    /// game tries to write with the visual hour chosen in Mod Options.
    /// CampaignTime / the campaign clock is a completely separate system and is untouched.
    /// Reads the live runtime field on every call, so an in-game setting change
    /// takes effect on the next frame.
    /// </summary>
    internal static class SceneTimeOfDayPatch
    {
        private static bool Prefix(ref float value)
        {
            if (!DaylightRuntime.MissionVisualLocked)
            {
                return true; // map-only mode / scope off: let real day/night through
            }

            float raw = value;
            value = DaylightRuntime.CampaignHour;
            Diagnostics.RecordTimeOfDay(raw, value);
            return true;
        }
    }
}
