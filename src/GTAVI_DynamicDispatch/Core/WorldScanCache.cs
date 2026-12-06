using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTAVI_DynamicDispatch.Detection;

namespace GTAVI_DynamicDispatch.Core
{
    public sealed class WorldScanCache
    {
        private const int PedRefreshIntervalMs = 180;
        private const int VehicleRefreshIntervalMs = 300;
        private const int HighwayRefreshIntervalMs = 500;
        private const float MaxPedScanRadius = 85.0f;
        private const float MaxVehicleScanRadius = 55.0f;

        public List<Ped> NearbyAllPeds { get; } = new List<Ped>(64);
        public List<Ped> NearbyCops { get; } = new List<Ped>(24);
        public List<Ped> NearbyCivilians { get; } = new List<Ped>(64);
        public List<Ped> NearbyRelatives { get; } = new List<Ped>(8);
        public List<Vehicle> NearbyVehicles { get; } = new List<Vehicle>(32);

        public bool IsPlayerOnHighway { get; private set; }

        private int _lastPedScanMs = -10000;
        private int _lastVehicleScanMs = -10000;
        private int _lastHighwayCheckMs = -10000;

        public void Refresh(Ped playerPed, bool needVehicles)
        {
            if (playerPed == null || !playerPed.Exists())
            {
                Clear();
                return;
            }

            int nowMs = Game.GameTime;

            if (nowMs - _lastPedScanMs >= PedRefreshIntervalMs)
            {
                _lastPedScanMs = nowMs;
                RefreshPeds(playerPed);
            }

            if (needVehicles && nowMs - _lastVehicleScanMs >= VehicleRefreshIntervalMs)
            {
                _lastVehicleScanMs = nowMs;
                RefreshVehicles(playerPed);
            }

            if (nowMs - _lastHighwayCheckMs >= HighwayRefreshIntervalMs)
            {
                _lastHighwayCheckMs = nowMs;
                IsPlayerOnHighway = DetectHighway(playerPed.Position);
            }
        }

        public void Clear()
        {
            NearbyAllPeds.Clear();
            NearbyCops.Clear();
            NearbyCivilians.Clear();
            NearbyRelatives.Clear();
            NearbyVehicles.Clear();
            IsPlayerOnHighway = false;
            _lastPedScanMs = -10000;
            _lastVehicleScanMs = -10000;
            _lastHighwayCheckMs = -10000;
        }

        private void RefreshPeds(Ped playerPed)
        {
            NearbyAllPeds.Clear();
            NearbyCops.Clear();
            NearbyCivilians.Clear();
            NearbyRelatives.Clear();

            Ped[] raw = World.GetNearbyPeds(playerPed, MaxPedScanRadius);
            if (raw == null || raw.Length == 0)
            {
                return;
            }

            int playerHandle = playerPed.Handle;
            for (int i = 0; i < raw.Length; i++)
            {
                Ped ped = raw[i];
                if (ped == null || !ped.Exists() || ped.Handle == playerHandle || ped.IsPlayer)
                {
                    continue;
                }

                NearbyAllPeds.Add(ped);

                if (WitnessScanner.IsPolicePed(ped))
                {
                    NearbyCops.Add(ped);
                }
                else if (RelativeProtection.IsProtectedRelativeOrAlly(ped, playerPed))
                {
                    NearbyRelatives.Add(ped);
                }
                else
                {
                    NearbyCivilians.Add(ped);
                }
            }
        }

        private void RefreshVehicles(Ped playerPed)
        {
            NearbyVehicles.Clear();

            Vehicle[] raw = World.GetNearbyVehicles(playerPed, MaxVehicleScanRadius);
            if (raw == null || raw.Length == 0)
            {
                return;
            }

            for (int i = 0; i < raw.Length; i++)
            {
                Vehicle veh = raw[i];
                if (veh != null && veh.Exists())
                {
                    NearbyVehicles.Add(veh);
                }
            }
        }

        private static bool DetectHighway(Vector3 pos)
        {
            var outDensity = new OutputArgument();
            var outFlags = new OutputArgument();

            bool foundNode = Function.Call<bool>(
                Hash.GET_VEHICLE_NODE_PROPERTIES,
                pos.X,
                pos.Y,
                pos.Z,
                outDensity,
                outFlags);

            if (foundNode)
            {
                int flags = outFlags.GetResult<int>();
                // Node flag bit 64 indicates highway/freeway road node in GTA V
                if ((flags & 64) != 0)
                {
                    return true;
                }
            }

            string street = World.GetStreetName(pos);
            if (!string.IsNullOrEmpty(street))
            {
                if (street.IndexOf("Freeway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    street.IndexOf("Fwy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    street.IndexOf("Highway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    street.IndexOf("Hwy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    street.IndexOf("Interstate", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
