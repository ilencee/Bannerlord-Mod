using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace AutoTrader.Warsails
{
    /// <summary>
    /// Detects at runtime whether the Warsails DLC (NavalDLC) is available.
    /// Failures are retried because non-standard Steam library layouts are common.
    /// </summary>
    public static class WarsailsDetector
    {
        private const long RetryIntervalTicks = TimeSpan.TicksPerSecond * 30L;
        private static bool? _isWarsailsDLCAvailable = null;
        private static long _lastFailureTicks;
        private static Assembly _warsailsDLCAssembly = null;

        /// <summary>
        /// Checks if NavalDLC is loaded or can be found in common installation layouts.
        /// </summary>
        public static bool IsWarsailsDLCAvailable()
        {
            if (_isWarsailsDLCAvailable == true) { return true; }
            if (_isWarsailsDLCAvailable == false)
            {
                long now = DateTime.UtcNow.Ticks;
                if (_lastFailureTicks > 0L && now - _lastFailureTicks < RetryIntervalTicks) { return false; }
            }

            try
            {
                var navalDLCAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, "NavalDLC", StringComparison.OrdinalIgnoreCase));

                if (navalDLCAssembly != null)
                {
                    _warsailsDLCAssembly = navalDLCAssembly;
                    _isWarsailsDLCAvailable = true;
                    AutoTraderHelpers.PrintDebugMessage("WarsailsDetector: NavalDLC assembly already loaded");
                    return true;
                }

                foreach (string candidate in GetCandidatePaths())
                {
                    if (!File.Exists(candidate)) { continue; }

                    try
                    {
                        _warsailsDLCAssembly = Assembly.LoadFrom(candidate);
                        _isWarsailsDLCAvailable = true;
                        AutoTraderHelpers.PrintDebugMessage("WarsailsDetector: NavalDLC loaded from " + candidate);
                        return true;
                    }
                    catch (Exception loadEx)
                    {
                        AutoTraderHelpers.PrintException("WarsailsDetector.LoadFrom", loadEx);
                    }
                }

                AutoTraderHelpers.PrintDebugMessage("WarsailsDetector: NavalDLC.dll not found in known paths");
                MarkFailure();
                return false;
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.PrintException("WarsailsDetector.Detect", ex);
                MarkFailure();
                return false;
            }
        }

        private static void MarkFailure()
        {
            _isWarsailsDLCAvailable = false;
            _warsailsDLCAssembly = null;
            _lastFailureTicks = DateTime.UtcNow.Ticks;
        }

        private static IEnumerable<string> GetCandidatePaths()
        {
            string relative = Path.Combine("Modules", "NavalDLC", "bin", "Win64_Shipping_Client", "NavalDLC.dll");
            var candidates = new List<string>
            {
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", relative)),
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", relative))
            };

            string envGameDir = Environment.GetEnvironmentVariable("BANNERLORD_GAME_DIR");
            if (!string.IsNullOrWhiteSpace(envGameDir))
            {
                candidates.Add(Path.GetFullPath(Path.Combine(envGameDir, relative)));
            }

            string modulesDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "Modules"));
            if (Directory.Exists(modulesDir))
            {
                foreach (string dir in Directory.GetDirectories(modulesDir, "NavalDLC", SearchOption.TopDirectoryOnly))
                {
                    candidates.Add(Path.Combine(dir, "bin", "Win64_Shipping_Client", "NavalDLC.dll"));
                }
            }

            return candidates.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the loaded Warsails DLC assembly if available.
        /// </summary>
        public static Assembly GetWarsailsDLCAssembly()
        {
            if (_warsailsDLCAssembly == null)
            {
                IsWarsailsDLCAvailable();
            }
            return _warsailsDLCAssembly;
        }
    }
}
