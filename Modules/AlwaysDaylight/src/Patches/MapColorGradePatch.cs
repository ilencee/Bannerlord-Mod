using System;
using System.Reflection;
using HarmonyLib;

namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// The campaign map is not lit by Scene.TimeOfDay alone. An entity script called
    /// MapColorGradeManager (TaleWorlds.MountAndBlade.View.dll) carries a public
    /// float field "TimeOfDay" which is pushed into the map atmosphere and colour
    /// grade. Forcing that field just before the game applies atmosphere / colour
    /// grade keeps the world map bright while the campaign clock still runs.
    ///
    /// 「启用 Mod 总开关」与「大地图覆盖开关」都在每次调用时实时读取，改动立即生效。
    /// </summary>
    internal static class MapColorGradePatch
    {
        // ApplyAtmosphere / ApplyColorGrade fire thousands of times per battle.
        // Resolving the field by reflection on every call is pure waste: the type
        // never changes, so cache the FieldInfo once per type.
        private static readonly System.Collections.Generic.Dictionary<Type, FieldInfo>
            FieldCache = new System.Collections.Generic.Dictionary<Type, FieldInfo>();
        private static readonly object FieldCacheLock = new object();

        // Fast path: ApplyAtmosphere/ApplyColorGrade fire thousands of times per
        // battle, always on the same type. Once resolved, skip the lock entirely.
        // volatile write of _lastField happens after _lastType so a reader that
        // sees the field also sees the matching type.
        private static Type _lastType;
        private static volatile FieldInfo _lastField;

        private static FieldInfo GetTimeOfDayField(Type type)
        {
            FieldInfo cached = _lastField;
            if (cached != null && ReferenceEquals(_lastType, type))
            {
                return cached;
            }

            lock (FieldCacheLock)
            {
                FieldInfo field;
                if (!FieldCache.TryGetValue(type, out field))
                {
                    field = AccessTools.Field(type, "TimeOfDay");
                    FieldCache[type] = field;
                }
                _lastType = type;
                _lastField = field;
                return field;
            }
        }

        private static void Prefix(object __instance, MethodBase __originalMethod)
        {
            // The campaign map stays visual in BOTH states of the MCM "战役覆盖开关"
            // switch (ON = map only, OFF = global), so it is not gated by that flag.
            if (!DaylightRuntime.MapVisualLocked || __instance == null)
            {
                return;
            }

            string which = "grade";
            if (__originalMethod != null &&
                __originalMethod.Name.IndexOf("Atmosphere", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                which = "atmosphere";
            }

            try
            {
                FieldInfo field = GetTimeOfDayField(__instance.GetType());
                if (field != null)
                {
                    object raw = field.GetValue(__instance);
                    field.SetValue(__instance, DaylightRuntime.Hour);

                    float rawFloat = 0f;
                    if (raw is float)
                    {
                        rawFloat = (float)raw;
                    }
                    else if (raw != null)
                    {
                        float.TryParse(raw.ToString(), out rawFloat);
                    }
                    Diagnostics.RecordMap(which, rawFloat, DaylightRuntime.Hour);
                }
            }
            catch (Exception e)
            {
                Diagnostics.Error("MapColorGrade." + which, e);
            }
        }
    }
}
