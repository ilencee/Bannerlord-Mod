namespace AlwaysDaylight.Patches
{
    /// <summary>
    /// v1.3.0：只在进场大气烘焙（BattleTimeContext 存活）时替换小时。
    ///
    /// DefaultMapWeatherModel.GetAtmosphereModel() 在生成整套 AtmosphereInfo
    /// 时会调用私有 helper GetHourOfDay()。这里让它读取 BattleTimeContext
    /// 里与目标 CampaignTime 相同的小时，保证太阳/天空/天气等所有字段
    /// 使用同一个时间基准。上下文不存在时完全放行原版计算，不做全局覆盖。
    /// </summary>
    internal static class MapWeatherTimePatch
    {
        private static bool Prefix(ref float __result, object __instance)
        {
            if (__instance != null)
            {
                // 进场烘焙大气时顺带记录野战敌人，供战斗中改时刻重开使用。
                MissionRestart.RememberFieldBattleEnemy();
            }

            if (!BattleTimeContext.Active)
            {
                return true; // 非大气烘焙期间：完全使用游戏原版时间
            }

            float applied = BattleTimeContext.AppliedHour;
            __result = applied;
            Diagnostics.RecordWeatherHour(applied);
            return false;
        }
    }
}
