using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.Core; // Game / IGameStarter

namespace AlwaysDaylight
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string HarmonyId = "AlwaysDaylight";
        private static Harmony _harmony;
        private static bool _patched;
        private static readonly List<string> _patchFailures = new List<string>();

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Diagnostics.Initialize();
            ApplyPatches();
        }

        /// <summary>
        /// 每帧 fail-safe 工作：战斗重开调度、实时采样诊断、战斗时钟。
        /// 每一项都单独 try/catch，任何 UI/诊断问题都不会影响 Harmony 补丁或游戏。
        /// 设置改动不需要轮询：MCM setter 直接写 DaylightRuntime，补丁每次调用都读最新值。
        /// </summary>
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);

            try
            {
                // v1.1.0：战斗中确认重开后，等任务结束再发起同一场野战。
                MissionRestart.Tick();
            }
            catch (Exception e)
            {
                Diagnostics.Error("MissionRestart.Tick", e);
            }

            try
            {
                DetailedDiagnostics.Tick();
            }
            catch (Exception e)
            {
                Diagnostics.Error("DetailedDiagnostics.Tick", e);
            }

            try
            {
                ClockOverlay.Tick();
            }
            catch (Exception e)
            {
                Diagnostics.Error("ClockOverlay", e);
            }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            if (!_patched) { ApplyPatches(); }
            Diagnostics.Heartbeat("Campaign started");
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            MissionRestart.RememberFieldBattleEnemy();
            Diagnostics.Heartbeat("Mission initialized: " +
                                  (mission == null ? "unknown" : mission.GetType().Name));
        }

        public override void OnGameEnd(Game game)
        {
            Diagnostics.Shutdown("Game ended");
            base.OnGameEnd(game);
        }

        protected override void OnSubModuleUnloaded()
        {
            try
            {
                if (_harmony != null)
                {
                    _harmony.UnpatchAll(HarmonyId);
                    _harmony = null;
                }
                _patched = false;
                _patchFailures.Clear();
            }
            catch (Exception e)
            {
                Diagnostics.Error("SubModule.UnpatchAll", e);
            }
            Diagnostics.Shutdown("SubModule unloaded");
            base.OnSubModuleUnloaded();
        }

        private static void ApplyPatches()
        {
            if (_patched)
            {
                return;
            }
            _patchFailures.Clear();

            try
            {
                _harmony = new Harmony(HarmonyId);

                // Mission scenes: battles, towns, villages, hideouts, sieges, etc.
                SafePatch(
                    _harmony,
                    typeof(TaleWorlds.Engine.Scene),
                    "set_TimeOfDay",
                    new[] { typeof(float) },
                    AccessTools.Method(typeof(Patches.SceneTimeOfDayPatch), "Prefix"));

                // Keep gameplay checks (mount speed / AI accuracy at night) tied to the
                // real campaign clock when the setting is on. Always install the patch
                // and let it check the live flag, so toggling in-game works instantly.
                SafePatch(
                    _harmony,
                    typeof(TaleWorlds.Engine.Scene),
                    "get_IsDayTime",
                    Type.EmptyTypes,
                    AccessTools.Method(typeof(Patches.SceneIsDayTimePatch), "Prefix"));

                // 任务场景大气：进场时 DefaultMapWeatherModel.GetAtmosphereModel()
                // 会调用私有 GetHourOfDay()。只在 BattleTimeContext 存活期间把返回值
                // 换成锁定小时；上下文外完全放行原版，不再全局覆盖。
                Type weatherType = FindType("TaleWorlds.CampaignSystem.GameComponents.DefaultMapWeatherModel");
                if (weatherType != null)
                {
                    MethodInfo weatherPrefix = AccessTools.Method(
                        typeof(Patches.MapWeatherTimePatch), "Prefix");
                    SafePatch(_harmony, weatherType, "GetHourOfDay", Type.EmptyTypes, weatherPrefix);
                }
                else
                {
                    Diagnostics.PatchResult("DefaultMapWeatherModel.GetHourOfDay", false,
                        "type not found; mission atmosphere patch skipped");
                    Debug.Print("[AlwaysDaylight] DefaultMapWeatherModel not found; mission atmosphere patch skipped.");
                }

                // v1.3.0：进场大气统一时间基准。GetAtmosphereModel 调用期间
                // BattleTimeContext 保存原始时间并提供目标时间；CampaignTime.Now
                // 与 GetHourOfDay 都读它，游戏自己按同一时刻烘焙全套 AtmosphereInfo。
                SafePatch(
                    _harmony,
                    typeof(CampaignTime),
                    "get_Now",
                    Type.EmptyTypes,
                    AccessTools.Method(typeof(Patches.VanillaEntryAtmospherePatch.NowPatch), "Prefix"));
                SafePatchPrefixFinalizer(
                    _harmony,
                    typeof(DefaultMapWeatherModel),
                    "GetAtmosphereModel",
                    new[] { typeof(CampaignVec2) },
                    AccessTools.Method(typeof(Patches.VanillaEntryAtmospherePatch.AtmospherePatch), "Prefix"),
                    AccessTools.Method(typeof(Patches.VanillaEntryAtmospherePatch.AtmospherePatch), "Finalizer"));

                // v1.2.1：完整大气字段指纹（只写日志，不改光照逻辑）。
                SafePatchPostfix(
                    _harmony,
                    typeof(DefaultMapWeatherModel),
                    "GetAtmosphereModel",
                    new[] { typeof(CampaignVec2) },
                    AccessTools.Method(typeof(DetailedDiagnostics.AtmosphereDetailPatch), "Postfix"));

                // Embed the clock directly into the game's own bottom-right info bar
                // (MapInfoVM.PrimaryInfoItems) instead of floating an overlay on top.
                Type mapInfoType = AccessTools.TypeByName(
                    "TaleWorlds.CampaignSystem.ViewModelCollection.Map.MapBar.MapInfoVM");
                if (mapInfoType != null)
                {
                    MethodInfo createItemsPostfix = AccessTools.Method(
                        typeof(Patches.MapInfoClockPatch), "OnCreateItems");
                    MethodInfo refreshPostfix = AccessTools.Method(
                        typeof(Patches.MapInfoClockPatch), "OnRefresh");
                    SafePatchPostfix(_harmony, mapInfoType, "CreateItems", Type.EmptyTypes, createItemsPostfix);
                    SafePatchPostfix(_harmony, mapInfoType, "Refresh", Type.EmptyTypes, refreshPostfix);
                }
                else
                {
                    Diagnostics.PatchResult("MapInfoVM", false, "type not found; embedded map clock skipped");
                    Debug.Print("[AlwaysDaylight] MapInfoVM not found; embedded map clock skipped.");
                }

                // Campaign map: atmosphere + colour grade are driven by a scene script.
                Type mapType = FindType("TaleWorlds.MountAndBlade.View.Scripts.MapColorGradeManager");
                if (mapType != null)
                {
                    MethodInfo mapPrefix = AccessTools.Method(typeof(Patches.MapColorGradePatch), "Prefix");
                    SafePatch(_harmony, mapType, "ApplyAtmosphere", new[] { typeof(bool) }, mapPrefix);
                    SafePatch(_harmony, mapType, "ApplyColorGrade", new[] { typeof(float) }, mapPrefix);
                }
                else
                {
                    Diagnostics.PatchResult("MapColorGradeManager", false, "type not found; campaign map patch skipped");
                    Debug.Print("[AlwaysDaylight] MapColorGradeManager not found; campaign map patch skipped.");
                }

                // Independently confirm with Harmony that our prefixes are really installed.
                Diagnostics.Verify(_harmony,
                    "set_TimeOfDay", "get_IsDayTime", "GetHourOfDay", "CreateItems", "Refresh",
                    "ApplyAtmosphere", "ApplyColorGrade");

                string failures = string.Join("; ", _patchFailures);
                Diagnostics.PatchResult("PatchSummary", _patchFailures.Count == 0, failures);
                if (_patchFailures.Count > 0)
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        "Light Time Lock: some patches failed; check AlwaysDaylight.log."));
                }
                _patched = true;
                Debug.Print("[AlwaysDaylight] Patches applied (map hour = " + DaylightRuntime.Hour + ", campaign hour = " + DaylightRuntime.CampaignHour + ").");
            }
            catch (Exception e)
            {
                // Keep _patched=false so OnGameStart can retry once the game is ready.
                Diagnostics.Error("AlwaysDaylight.ApplyPatches", e);
                Debug.Print("[AlwaysDaylight] Patch failed: " + e);
                InformationManager.DisplayMessage(new InformationMessage(
                    "Light Time Lock: patch initialization failed; check AlwaysDaylight.log."));
            }
        }

        private static void SafePatchPostfix(
            Harmony harmony,
            Type target,
            string methodName,
            Type[] parameters,
            MethodInfo postfix)
        {
            if (target == null || postfix == null)
            {
                return;
            }

            string label = target.FullName + "." + methodName;
            try
            {
                MethodInfo original = AccessTools.Method(target, methodName, parameters);
                if (original == null)
                {
                    string msg = "Method not found: " + label;
                    RecordPatchFailure(label, msg);
                    Diagnostics.PatchResult(label, false, msg);
                    Debug.Print("[AlwaysDaylight] " + msg);
                    return;
                }

                harmony.Patch(original, postfix: new HarmonyMethod(postfix));
                Diagnostics.PatchResult(label, true, "");
            }
            catch (Exception e)
            {
                RecordPatchFailure(label, e.Message);
                Diagnostics.PatchResult(label, false, e.Message);
                Debug.Print("[AlwaysDaylight] Failed to patch " + methodName + ": " + e.Message);
            }
        }

        /// <summary>先走 Harmony 类型缓存，再遍历已加载程序集，兼容尚未加载的程序集。</summary>
        private static Type FindType(string fullName)
        {
            string expectedAssembly = null;
            const string taleWorldsPrefix = "TaleWorlds.";
            if (fullName != null && fullName.StartsWith(taleWorldsPrefix, StringComparison.Ordinal))
            {
                int secondDot = fullName.IndexOf('.', taleWorldsPrefix.Length);
                if (secondDot > 0)
                {
                    expectedAssembly = fullName.Substring(0, secondDot);
                }
            }

            Type type = AccessTools.TypeByName(fullName);
            if (IsExpectedAssembly(type, expectedAssembly)) { return type; }

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(fullName, false);
                if (IsExpectedAssembly(type, expectedAssembly)) { return type; }
            }
            return null;
        }

        private static bool IsExpectedAssembly(Type type, string expectedAssembly)
        {
            if (type == null) { return false; }
            if (string.IsNullOrEmpty(expectedAssembly)) { return true; }
            return string.Equals(type.Assembly.GetName().Name, expectedAssembly, StringComparison.OrdinalIgnoreCase);
        }


        private static void SafePatchPrefixFinalizer(
            Harmony harmony,
            Type target,
            string methodName,
            Type[] parameters,
            MethodInfo prefix,
            MethodInfo finalizer)
        {
            if (target == null || prefix == null || finalizer == null) { return; }
            string label = target.FullName + "." + methodName;
            try
            {
                MethodInfo original = AccessTools.Method(target, methodName, parameters);
                if (original == null)
                {
                    string msg = "Method not found: " + label;
                    RecordPatchFailure(label, msg);
                    Diagnostics.PatchResult(label, false, msg);
                    return;
                }
                harmony.Patch(original, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                Diagnostics.PatchResult(label, true, "");
            }
            catch (Exception e)
            {
                RecordPatchFailure(label, e.Message);
                Diagnostics.PatchResult(label, false, e.Message);
                Debug.Print("[AlwaysDaylight] Failed to patch " + methodName + ": " + e.Message);
            }
        }

        private static void SafePatch(
            Harmony harmony,
            Type target,
            string methodName,
            Type[] parameters,
            MethodInfo prefix)
        {
            if (target == null || prefix == null)
            {
                return;
            }

            string label = target.FullName + "." + methodName;
            try
            {
                MethodInfo original = AccessTools.Method(target, methodName, parameters);
                if (original == null)
                {
                    string msg = "Method not found: " + label;
                    RecordPatchFailure(label, msg);
                    Diagnostics.PatchResult(label, false, msg);
                    Debug.Print("[AlwaysDaylight] " + msg);
                    return;
                }

                harmony.Patch(original, prefix: new HarmonyMethod(prefix));
                Diagnostics.PatchResult(label, true, "");
            }
            catch (Exception e)
            {
                RecordPatchFailure(label, e.Message);
                Diagnostics.PatchResult(label, false, e.Message);
                Debug.Print("[AlwaysDaylight] Failed to patch " + methodName + ": " + e.Message);
            }
        }

        private static void RecordPatchFailure(string label, string detail)
        {
            string entry = label + ": " + detail;
            if (!_patchFailures.Contains(entry))
            {
                _patchFailures.Add(entry);
            }
        }
    }
}
