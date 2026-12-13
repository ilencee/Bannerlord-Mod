using System;
using System.Reflection;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;

namespace AutoTrader.Warsails
{
    /// <summary>
    /// Optional integration with the Cargo Holds mod (WarSailsCargoHolds).
    /// Everything is resolved through reflection so AutoTrader keeps working when the mod is not installed.
    /// Failures are retried because the optional mod may load its assemblies later than this module.
    /// </summary>
    public static class CargoHoldsCompat
    {
        private const long RetryIntervalTicks = TimeSpan.TicksPerSecond * 30L;
        private static bool _resolvedSuccess;
        private static long _lastAttemptTicks;
        private static MethodInfo _getPlayerFleetHold;
        private static MethodInfo _isPlayerFleetDockedAt;
        private static MethodInfo _openFleetTrade;

        private static void Resolve()
        {
            if (_resolvedSuccess && AllMethodsResolved()) { return; }

            long now = DateTime.UtcNow.Ticks;
            if (_lastAttemptTicks > 0L && now - _lastAttemptTicks < RetryIntervalTicks) { return; }
            _lastAttemptTicks = now;

            try
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var bridgeType = assembly.GetType("WarSailsCargoHolds.CaravaneerBridge");
                    var rerouterType = assembly.GetType("WarSailsCargoHolds.TradeRerouter");
                    if (bridgeType == null || rerouterType == null)
                        continue;

                    _getPlayerFleetHold = bridgeType.GetMethod("GetPlayerFleetHold", BindingFlags.Public | BindingFlags.Static);
                    _isPlayerFleetDockedAt = bridgeType.GetMethod("IsPlayerFleetDockedAt", BindingFlags.Public | BindingFlags.Static);
                    _openFleetTrade = rerouterType.GetMethod("OpenFleetTrade", BindingFlags.Public | BindingFlags.Static);
                    if (AllMethodsResolved())
                    {
                        _resolvedSuccess = true;
                        AutoTraderHelpers.PrintDebugMessage("CargoHoldsCompat: Cargo Holds available");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.PrintException("CargoHoldsCompat.Resolve", ex);
            }

            _resolvedSuccess = false;
        }

        private static bool AllMethodsResolved()
        {
            return _getPlayerFleetHold != null && _isPlayerFleetDockedAt != null && _openFleetTrade != null;
        }

        /// <summary>
        /// True if the Cargo Holds mod is loaded and exposes everything AutoTrader needs.
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                Resolve();
                return _resolvedSuccess && AllMethodsResolved();
            }
        }

        /// <summary>
        /// Gets the player's fleet cargo hold, or null if Cargo Holds is not available.
        /// </summary>
        public static ItemRoster GetPlayerFleetHold()
        {
            if (!IsAvailable)
                return null;

            try
            {
                return _getPlayerFleetHold.Invoke(null, null) as ItemRoster;
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.PrintException("CargoHoldsCompat.GetPlayerFleetHold", ex);
                return null;
            }
        }

        /// <summary>
        /// True if the player's fleet is docked at the given settlement.
        /// </summary>
        public static bool IsPlayerFleetDockedAt(Settlement settlement)
        {
            if (!IsAvailable || settlement == null)
                return false;

            try
            {
                return (bool)_isPlayerFleetDockedAt.Invoke(null, new object[] { settlement });
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.PrintException("CargoHoldsCompat.IsPlayerFleetDockedAt", ex);
                return false;
            }
        }

        /// <summary>
        /// Opens the trade screen between the settlement and the fleet's cargo hold.
        /// </summary>
        /// <returns>True if the trade screen was opened</returns>
        public static bool OpenFleetTrade(Settlement settlement)
        {
            if (!IsAvailable || settlement == null)
                return false;

            try
            {
                _openFleetTrade.Invoke(null, new object[] { settlement });
                return true;
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.PrintException("CargoHoldsCompat.OpenFleetTrade", ex);
                return false;
            }
        }
    }
}
