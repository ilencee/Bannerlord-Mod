using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;

namespace AlwaysDaylight
{
    /// <summary>
    /// Lightweight, fail-safe diagnostics for AlwaysDaylight.
    ///
    /// Goals:
    ///   1. Prove at startup that every intended patch actually got installed
    ///      (Harmony can silently skip or fail a patch; Debug.Print was not enough).
    ///   2. Count runtime hits so we can tell whether a patch is exercised at all.
    ///   3. Record the raw values the game tried to write, so we can verify the
    ///      override is doing what we think (e.g. game wrote 23.0, we applied 12.0).
    ///   4. Dump everything into one easy-to-find log file with a clear verdict.
    ///
    /// Every public method is wrapped in try/catch. Diagnostics must NEVER be able
    /// to crash the game: if logging fails, it silently degrades.
    /// </summary>
    internal static class Diagnostics
    {
        private const string HarmonyId = "AlwaysDaylight";
        private const string LogFileName = "AlwaysDaylight.log";
        private const long MaxLogBytes = 5L * 1024L * 1024L;

        private static readonly object Sync = new object();
        private static string _logPath;
        private static bool _enabled;
        private static bool _headerWritten;
        private static int _writeCounter;

        // Patch installation results: name -> "OK" / "FAIL: reason"
        private static readonly Dictionary<string, string> PatchResults =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Runtime hit counters, one per patch.
        private static int _timeOfDayHits;
        private static int _isDayTimeHits;
        private static int _mapAtmosphereHits;
        private static int _mapColorGradeHits;
        private static int _weatherHourHits;

        // Sample of raw values seen, to prove the override is active.
        private const int MaxSamples = 12;
        private static readonly List<string> Samples = new List<string>(MaxSamples + 4);
        private static int _sampleTimer;

        internal static bool Enabled
        {
            get { return _enabled; }
        }

        /// <summary>
        /// Call once at SubModule load, before applying patches.
        /// </summary>
        internal static void Initialize()
        {
            try
            {
                string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string dir = Path.Combine(documents, "Mount and Blade II Bannerlord", "Configs", "ModLogs");
                Directory.CreateDirectory(dir);
                _logPath = Path.Combine(dir, LogFileName);
            }
            catch (Exception e)
            {
                _enabled = false;
                _logPath = null;
                SafeDebug("[AlwaysDaylight] Diagnostics path failed: " + e.Message);
                return;
            }

            if (DaylightRuntime.EnableDiagnostics)
            {
                WriteHeader();
            }
            else
            {
                _enabled = false;
            }
        }

        /// <summary>
        /// Called from the MCM "诊断日志" setter so toggling it in-game takes
        /// effect immediately: enabling starts a fresh log, disabling stops writes.
        /// </summary>
        internal static void Refresh()
        {
            try
            {
                if (string.IsNullOrEmpty(_logPath))
                {
                    Initialize();
                }

                // Diagnostics run only while the whole mod is enabled AND the
                // dedicated diagnostics setting is on. The master switch setter
                // calls Refresh(), so turning the mod off stops all writes.
                bool shouldRun = DaylightRuntime.ModEnabled && DaylightRuntime.EnableDiagnostics;
                if (shouldRun)
                {
                    if (!_enabled || !_headerWritten)
                    {
                        WriteHeader();
                    }
                    Append("[SETTING] Diagnostics enabled");
                }
                else if (_enabled)
                {
                    Append("[SETTING] Diagnostics disabled (mod off or setting off)");
                    _enabled = false;
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.Refresh: " + e.Message);
            }
        }

        private static void WriteHeader()
        {
            try
            {
                // Truncate previous session so the file is always a fresh, readable report.
                File.WriteAllText(_logPath, "", Encoding.UTF8);

                var sb = new StringBuilder();
                sb.AppendLine("================================================================================");
                sb.AppendLine("AlwaysDaylight diagnostics");
                sb.AppendLine("Session: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("Mod version: " + typeof(Diagnostics).Assembly.GetName().Version);
                sb.AppendLine("Game assembly: " + typeof(TaleWorlds.MountAndBlade.MBSubModuleBase).Assembly.GetName().Version);
                sb.AppendLine("Scope: Map=" + DaylightRuntime.LockCampaignMap + " Mission=" + DaylightRuntime.LockMissionScenes);
                sb.AppendLine("Map hour: " + DaylightRuntime.Hour.ToString("0.##") + "  Campaign hour: " + DaylightRuntime.CampaignHour.ToString("0.##") + "  Follow: " + DaylightRuntime.CampaignHourFollowsMap);
                sb.AppendLine("LockCampaignMap: " + DaylightRuntime.LockCampaignMap);
                sb.AppendLine("LockMissionScenes: " + DaylightRuntime.LockMissionScenes);
                sb.AppendLine("UseRealTimeForGameplayChecks: " + DaylightRuntime.UseRealTimeForGameplayChecks);
                sb.AppendLine("ShowClock: " + DaylightRuntime.ShowClock +
                              "  Real=" + DaylightRuntime.ClockShowReal +
                              "  Visual=" + DaylightRuntime.ClockShowVisual);
                sb.AppendLine("Harmony ID: " + HarmonyId);
                sb.AppendLine("================================================================================");
                sb.AppendLine();
                _enabled = true;
                AppendRaw(sb.ToString());
                _headerWritten = true;
            }
            catch (Exception e)
            {
                _enabled = false;
                SafeDebug("[AlwaysDaylight] Diagnostics header failed: " + e.Message);
            }
        }

        /// <summary>
        /// Record the outcome of one patch attempt.
        /// </summary>
        internal static void PatchResult(string name, bool success, string detail)
        {
            try
            {
                lock (Sync)
                {
                    PatchResults[name] = success ? "OK" : "FAIL: " + detail;
                }
                if (_enabled)
                {
                    Append("[PATCH] " + name + " -> " + (success ? "OK" : "FAIL") +
                           (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")"));
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.PatchResult: " + e.Message);
            }
        }

        /// <summary>
        /// Independently verify with Harmony that our prefixes are REALLY installed
        /// on the intended methods. This is the "ensure it is in effect" check.
        /// </summary>
        internal static void Verify(Harmony harmony, params string[] methodNames)
        {
            try
            {
                if (!_enabled || harmony == null)
                {
                    return;
                }

                List<MethodBase> patched;
                try
                {
                    patched = new List<MethodBase>(HarmonyLib.Harmony.GetAllPatchedMethods());
                }
                catch (Exception e)
                {
                    Append("[VERIFY] Could not enumerate patched methods: " + e.Message);
                    return;
                }

                var found = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (string m in methodNames)
                {
                    found[m] = false;
                }

                foreach (MethodBase method in patched)
                {
                    string simpleName = method == null ? null : method.Name;
                    if (simpleName == null || !found.ContainsKey(simpleName))
                    {
                        continue;
                    }

                    try
                    {
                        HarmonyLib.Patches info = HarmonyLib.Harmony.GetPatchInfo(method);
                        if (info != null && (HasOurPrefix(info) || HasOurPostfix(info)))
                        {
                            found[simpleName] = true;
                        }
                    }
                    catch (Exception)
                    {
                        // leave as not found
                    }
                }

                Append("[VERIFY] Harmony patches actually installed:");
                foreach (string m in methodNames)
                {
                    bool ok;
                    found.TryGetValue(m, out ok);
                    Append("    " + m + " : " + (ok ? "ACTIVE" : "NOT ACTIVE"));
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.Verify: " + e.Message);
            }
        }

        private static bool HasOurPrefix(HarmonyLib.Patches info)
        {
            if (info.Prefixes == null)
            {
                return false;
            }
            foreach (HarmonyLib.Patch p in info.Prefixes)
            {
                if (p != null && string.Equals(p.owner, HarmonyId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasOurPostfix(HarmonyLib.Patches info)
        {
            if (info.Postfixes == null)
            {
                return false;
            }
            foreach (HarmonyLib.Patch p in info.Postfixes)
            {
                if (p != null && string.Equals(p.owner, HarmonyId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        internal static void RecordTimeOfDay(float rawValue, float appliedValue)
        {
            try
            {
                Interlocked.Increment(ref _timeOfDayHits);
                int n;
                if (ShouldSample(out n))
                {
                    AddSample(n, "TimeOfDay", "game wrote " + rawValue.ToString("0.##") +
                                              " -> applied " + appliedValue.ToString("0.##"));
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.RecordTimeOfDay: " + e.Message);
            }
        }

        /// <summary>
        /// Record one hit of the mission-atmosphere hour patch. This is the patch
        /// that actually controls lighting inside battles/towns/villages.
        /// </summary>
        internal static void RecordWeatherHour(float appliedValue)
        {
            try
            {
                Interlocked.Increment(ref _weatherHourHits);
                int n;
                if (ShouldSample(out n))
                {
                    AddSample(n, "MissionAtmosphere", "GetHourOfDay -> applied " +
                                                      appliedValue.ToString("0.##"));
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.RecordWeatherHour: " + e.Message);
            }
        }

        internal static void RecordIsDayTime(bool returnedValue)
        {
            try
            {
                Interlocked.Increment(ref _isDayTimeHits);
                int n;
                if (ShouldSample(out n))
                {
                    AddSample(n, "IsDayTime", "returned " + returnedValue);
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.RecordIsDayTime: " + e.Message);
            }
        }

        internal static void RecordMap(string which, float rawValue, float appliedValue)
        {
            try
            {
                if (which == "atmosphere")
                {
                    Interlocked.Increment(ref _mapAtmosphereHits);
                }
                else
                {
                    Interlocked.Increment(ref _mapColorGradeHits);
                }
                int n;
                if (ShouldSample(out n))
                {
                    AddSample(n, "Map." + which, "game wrote " + rawValue.ToString("0.##") +
                                                 " -> applied " + appliedValue.ToString("0.##"));
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.RecordMap: " + e.Message);
            }
        }

        internal static void Error(string where, Exception e)
        {
            try
            {
                if (!_enabled)
                {
                    return;
                }
                Append("[ERROR] " + where + ": " + (e == null ? "null" : e.ToString()));
            }
            catch (Exception)
            {
                // swallow
            }
        }

        internal static void ClockEvent(string detail)
        {
            try
            {
                Append("[UI] clock " + detail);
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.ClockEvent: " + e.Message);
            }
        }

        /// <summary>
        /// Write a runtime snapshot. Safe to call from anywhere, any thread.
        /// </summary>
        internal static void Heartbeat(string context)
        {
            try
            {
                if (!_enabled || !_headerWritten)
                {
                    return;
                }

                var sb = new StringBuilder();
                sb.AppendLine("--- " + DateTime.Now.ToString("HH:mm:ss") + "  " + context + " ---");
                sb.AppendLine("Scope: Map=" + DaylightRuntime.LockCampaignMap + " Mission=" + DaylightRuntime.LockMissionScenes);
                sb.AppendLine("Hits: set_TimeOfDay=" + Volatile.Read(ref _timeOfDayHits) +
                              "  get_IsDayTime=" + Volatile.Read(ref _isDayTimeHits) +
                              "  MissionAtmosphere=" + Volatile.Read(ref _weatherHourHits) +
                              "  ApplyAtmosphere=" + Volatile.Read(ref _mapAtmosphereHits) +
                              "  ApplyColorGrade=" + Volatile.Read(ref _mapColorGradeHits));
                sb.AppendLine("--------------------------------------------------------------------------------");
                AppendRaw(sb.ToString());
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.Heartbeat: " + e.Message);
            }
        }

        /// <summary>
        /// Final summary with an overall verdict. Called at game end / module unload.
        /// </summary>
        internal static void Shutdown(string context)
        {
            try
            {
                if (!_enabled || !_headerWritten)
                {
                    return;
                }

                var sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("================================================================================");
                sb.AppendLine("SUMMARY (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ") - " + context);

                bool allOk = true;
                lock (Sync)
                {
                    foreach (KeyValuePair<string, string> kv in PatchResults)
                    {
                        sb.AppendLine("  " + kv.Key + ": " + kv.Value);
                        if (!string.Equals(kv.Value, "OK", StringComparison.Ordinal))
                        {
                            allOk = false;
                        }
                    }
                }

                int todHits = Volatile.Read(ref _timeOfDayHits);
                int dayHits = Volatile.Read(ref _isDayTimeHits);
                int weatherHits = Volatile.Read(ref _weatherHourHits);
                int atmoHits = Volatile.Read(ref _mapAtmosphereHits);
                int gradeHits = Volatile.Read(ref _mapColorGradeHits);

                sb.AppendLine("Runtime hits: TimeOfDay=" + todHits + "  IsDayTime=" + dayHits +
                              "  MissionAtmosphere=" + weatherHits +
                              "  Atmosphere=" + atmoHits + "  ColorGrade=" + gradeHits);

                lock (Sync)
                {
                    if (Samples.Count == 0)
                    {
                        sb.AppendLine("Value samples: none (no patch was exercised this session).");
                    }
                    else
                    {
                        sb.AppendLine("Value samples (first " + Samples.Count + "):");
                        foreach (string s in Samples)
                        {
                            sb.AppendLine("    " + s);
                        }
                    }
                }

                // Verdict: patches all OK, and at least one visual patch actually fired.
                bool exercised = todHits > 0 || weatherHits > 0 || atmoHits > 0 || gradeHits > 0;
                string verdict;
                if (!allOk)
                {
                    verdict = "PROBLEM - at least one patch failed to install. See [PATCH] lines above.";
                }
                else if (!exercised)
                {
                    verdict = "INCONCLUSIVE - patches installed but no scene patch fired. Did you enter a scene?";
                }
                else
                {
                    verdict = "OK - all patches installed and the daylight override is active.";
                }
                sb.AppendLine("VERDICT: " + verdict);
                sb.AppendLine("================================================================================");

                AppendRaw(sb.ToString());
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics.Shutdown: " + e.Message);
            }
        }

        /// <summary>
        /// Decide whether this particular hit deserves a value sample.
        /// Callers build the (relatively expensive) string only when this
        /// returns true, so per-frame patches do not allocate on every call.
        /// </summary>
        private static bool ShouldSample(out int n)
        {
            n = 0;
            if (!_enabled)
            {
                return false;
            }

            n = Interlocked.Increment(ref _sampleTimer);
            return n <= MaxSamples || (n % 250 == 0);
        }

        private static void AddSample(int n, string key, string detail)
        {
            lock (Sync)
            {
                if (Samples.Count < MaxSamples)
                {
                    Samples.Add("[" + key + "] " + detail);
                }
            }

            if (n <= MaxSamples)
            {
                Append("[SAMPLE] " + key + ": " + detail);
            }
        }

        /// <summary>v1.2.1：详细诊断专用通道，不受 MaxSamples 限制。</summary>
        internal static void Detailed(string line)
        {
            Append("[DETAIL] " + line);
        }

        private static void Append(string line)
        {
            if (!_enabled)
            {
                return;
            }
            AppendRaw("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine);
        }

        private static void AppendRaw(string text)
        {
            if (!_enabled || string.IsNullOrEmpty(_logPath))
            {
                return;
            }
            try
            {
                lock (Sync)
                {
                    _writeCounter++;
                    if ((_writeCounter & 31) == 0)
                    {
                        RotateIfNeeded();
                    }
                    File.AppendAllText(_logPath, text, Encoding.UTF8);
                }
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics write failed: " + e.Message);
            }
        }

        private static void RotateIfNeeded()
        {
            try
            {
                if (string.IsNullOrEmpty(_logPath) || !File.Exists(_logPath)) { return; }
                var info = new FileInfo(_logPath);
                if (!info.Exists || info.Length <= MaxLogBytes) { return; }

                string oldPath = _logPath + ".old";
                if (File.Exists(oldPath)) { File.Delete(oldPath); }
                File.Move(_logPath, oldPath);
                File.WriteAllText(_logPath,
                    "Log rotated at " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                    "; previous session moved to " + Path.GetFileName(oldPath) + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch (Exception e)
            {
                SafeDebug("[AlwaysDaylight] Diagnostics rotate failed: " + e.Message);
            }
        }

        private static void SafeDebug(string message)
        {
            try
            {
                Debug.Print(message);
            }
            catch (Exception)
            {
                // swallow
            }
        }
    }
}
