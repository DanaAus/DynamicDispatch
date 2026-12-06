using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Detection;
using GTAVI_DynamicDispatch.Core;

namespace GTAVI_DynamicDispatch.Dispatch
{
    public enum InvestigationOutcome
    {
        Ongoing = 0,
        SpottedByPolice = 1,
        TimedOut = 2
    }

    public sealed class InvestigationManager
    {
        private readonly ModConfig _config;
        private readonly List<Ped> _fallbackCops = new List<Ped>();
        private Vehicle _fallbackCruiser;
        private bool _fallbackDispatched;
        private bool _fallbackArrived;

        private int _incidentId;
        private Blip _radiusBlip;
        private Blip _centerBlip;
        private float _elapsedSeconds;
        private int _lastCopScanMs;
        private float _blipFlashTimer;
        private bool _blipIsRed = true;

        public bool IsActive { get; private set; }
        public Vector3 SearchCenter { get; private set; }
        public int ReportedSeverity { get; private set; }
        public float RemainingSeconds { get; private set; }

        public InvestigationManager(ModConfig config)
        {
            _config = config;
        }

        public void StartOrUpdateInvestigation(Vector3 lastKnownPos, int severity)
        {
            SearchCenter = lastKnownPos;
            ReportedSeverity = Math.Max(ReportedSeverity, Math.Max(1, severity));
            RemainingSeconds = _config.SearchDurationSeconds;
            _elapsedSeconds = 0f;

            if (!IsActive)
            {
                IsActive = true;
                _fallbackDispatched = false;
                _fallbackArrived = false;
            }
            else
            {
                // Clean old incident and blips so we relocate search zone cleanly
                DeleteIncidentOnly();
                RemoveBlips();
            }

            CreateBlips(SearchCenter);
            CreatePoliceIncident(SearchCenter);
        }

        /// <summary>
        /// Updates the active crime-scene investigation.
        /// Returns SpottedByPolice if an officer spots the player, or TimedOut when the scene cools into Persistent Heat.
        /// </summary>
        public InvestigationOutcome Update(float dt, Ped playerPed, WitnessScanner scanner, WorldScanCache cache, out int reportedStars, out Vector3 searchCenter)
        {
            reportedStars = 0;
            searchCenter = SearchCenter;

            if (!IsActive || playerPed == null || !playerPed.Exists())
            {
                return InvestigationOutcome.Ongoing;
            }

            _elapsedSeconds += dt;
            RemainingSeconds -= dt;

            if (RemainingSeconds <= 0f)
            {
                reportedStars = Math.Max(1, ReportedSeverity);
                searchCenter = SearchCenter;
                if (_config.EnableAudioCues)
                {
                    Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Goal_Reached", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true);
                }
                Cleanup();
                return InvestigationOutcome.TimedOut;
            }

            UpdateBlipFlash(dt);
            UpdateFallbackPatrol();

            int nowMs = Game.GameTime;
            if (nowMs - _lastCopScanMs >= 150)
            {
                _lastCopScanMs = nowMs;
                if (IsPlayerSpottedByPolice(playerPed, cache))
                {
                    reportedStars = Math.Max(1, ReportedSeverity);
                    searchCenter = SearchCenter;
                    Cleanup();
                    return InvestigationOutcome.SpottedByPolice;
                }
            }

            return InvestigationOutcome.Ongoing;
        }

        public void Cleanup()
        {
            IsActive = false;
            ReportedSeverity = 0;
            RemainingSeconds = 0f;
            _elapsedSeconds = 0f;

            DeleteIncidentOnly();
            RemoveBlips();
            ReleaseFallbackEntities();
        }

        private void CreateBlips(Vector3 center)
        {
            if (!_config.ShowSearchZoneBlip)
            {
                return;
            }

            _blipFlashTimer = 0f;
            _blipIsRed = true;

            _radiusBlip = World.CreateBlip(center, _config.SearchBlipRadius);
            if (_radiusBlip != null && _radiusBlip.Exists())
            {
                _radiusBlip.IsShortRange = false;
                Function.Call(Hash.SET_BLIP_HIGH_DETAIL, _radiusBlip.Handle, true);
                Function.Call(Hash.SET_BLIP_DISPLAY, _radiusBlip.Handle, 4);
                Function.Call(Hash.SET_BLIP_ALPHA, _radiusBlip.Handle, 120);
                Function.Call(Hash.SET_BLIP_COLOUR, _radiusBlip.Handle, 1);
            }

            _centerBlip = World.CreateBlip(center);
            if (_centerBlip != null && _centerBlip.Exists())
            {
                _centerBlip.Sprite = BlipSprite.PoliceStation;
                _centerBlip.Scale = 0.9f;
                _centerBlip.IsShortRange = false;
                _centerBlip.Name = "Police Search Area";
                Function.Call(Hash.SET_BLIP_DISPLAY, _centerBlip.Handle, 4);
                Function.Call(Hash.SET_BLIP_COLOUR, _centerBlip.Handle, 1);
            }
        }

        private void UpdateBlipFlash(float dt)
        {
            _blipFlashTimer += dt;
            if (_blipFlashTimer < 0.45f)
            {
                return;
            }

            _blipFlashTimer = 0f;
            _blipIsRed = !_blipIsRed;
            int colorId = _blipIsRed ? 1 : 3; // 1 = Red, 3 = Blue

            if (_radiusBlip != null && _radiusBlip.Exists())
            {
                Function.Call(Hash.SET_BLIP_COLOUR, _radiusBlip.Handle, colorId);
            }

            if (_centerBlip != null && _centerBlip.Exists())
            {
                Function.Call(Hash.SET_BLIP_COLOUR, _centerBlip.Handle, colorId);
            }
        }

        private void RemoveBlips()
        {
            if (_radiusBlip != null)
            {
                if (_radiusBlip.Exists()) _radiusBlip.Delete();
                _radiusBlip = null;
            }

            if (_centerBlip != null)
            {
                if (_centerBlip.Exists()) _centerBlip.Delete();
                _centerBlip = null;
            }
        }

        private void CreatePoliceIncident(Vector3 center)
        {
            var incidentOut = new OutputArgument();
            bool created = Function.Call<bool>(
                Hash.CREATE_INCIDENT,
                7, // PoliceAutomobile
                center.X,
                center.Y,
                center.Z,
                _config.DispatchUnitsCount,
                _config.SearchBlipRadius,
                incidentOut,
                0,
                0);

            if (created)
            {
                _incidentId = incidentOut.GetResult<int>();
                Function.Call(Hash.SET_IDEAL_SPAWN_DISTANCE_FOR_INCIDENT, _incidentId, 95.0f);
            }
            else
            {
                _incidentId = 0;
            }
        }

        private void DeleteIncidentOnly()
        {
            if (_incidentId != 0)
            {
                if (Function.Call<bool>(Hash.IS_INCIDENT_VALID, _incidentId))
                {
                    Function.Call(Hash.DELETE_INCIDENT, _incidentId);
                }
                _incidentId = 0;
            }
        }

        private void UpdateFallbackPatrol()
        {
            if (!_fallbackDispatched && _elapsedSeconds >= _config.FallbackSpawnDelaySeconds)
            {
                if (!HasAnyPoliceNearSearchCenter(_config.SearchBlipRadius + 40f))
                {
                    SpawnFallbackPatrol();
                }
                _fallbackDispatched = true;
            }

            if (_fallbackDispatched && !_fallbackArrived && _fallbackCruiser != null && _fallbackCruiser.Exists())
            {
                if (_fallbackCruiser.Position.DistanceToSquared(SearchCenter) <= 22f * 22f)
                {
                    _fallbackArrived = true;
                    for (int i = 0; i < _fallbackCops.Count; i++)
                    {
                        Ped cop = _fallbackCops[i];
                        if (cop != null && cop.Exists() && !cop.IsDead)
                        {
                            cop.Task.ClearAll();
                            if (cop.IsInVehicle())
                            {
                                cop.Task.LeaveVehicle(LeaveVehicleFlags.None);
                            }
                            cop.Task.WanderAround(SearchCenter, _config.SearchBlipRadius * 0.7f);
                        }
                    }
                }
            }
        }

        private bool HasAnyPoliceNearSearchCenter(float radius)
        {
            Ped[] nearby = World.GetNearbyPeds(SearchCenter, radius);
            if (nearby == null)
            {
                return false;
            }

            for (int i = 0; i < nearby.Length; i++)
            {
                Ped ped = nearby[i];
                if (ped != null && ped.Exists() && !ped.IsDead && WitnessScanner.IsPolicePed(ped))
                {
                    return true;
                }
            }

            return false;
        }

        private void SpawnFallbackPatrol()
        {
            Vector3 probePos = SearchCenter + new Vector3(85f, 45f, 0f);
            var outNodePos = new OutputArgument();
            var outHeading = new OutputArgument();

            bool foundNode = Function.Call<bool>(
                Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING,
                probePos.X,
                probePos.Y,
                probePos.Z,
                outNodePos,
                outHeading,
                1,
                3.0f,
                0);

            if (!foundNode)
            {
                return;
            }

            Vector3 spawnPos = outNodePos.GetResult<Vector3>();
            float heading = outHeading.GetResult<float>();

            Model cruiserModel = new Model(VehicleHash.Police);
            Model copModel = new Model(PedHash.Cop01SMY);

            if (!cruiserModel.IsValid || !copModel.IsValid)
            {
                return;
            }

            // Wait briefly only if not yet loaded? Keep non-blocking; if uncached, request once and skip if not ready yet
            cruiserModel.Request(250);
            copModel.Request(250);
            if (!cruiserModel.IsLoaded || !copModel.IsLoaded)
            {
                return;
            }

            _fallbackCruiser = World.CreateVehicle(cruiserModel, spawnPos, heading);
            cruiserModel.MarkAsNoLongerNeeded();

            if (_fallbackCruiser == null || !_fallbackCruiser.Exists())
            {
                copModel.MarkAsNoLongerNeeded();
                return;
            }

            _fallbackCruiser.IsSirenActive = true;

            Ped driver = _fallbackCruiser.CreatePedOnSeat(VehicleSeat.Driver, copModel);
            Ped passenger = _fallbackCruiser.CreatePedOnSeat(VehicleSeat.Passenger, copModel);
            copModel.MarkAsNoLongerNeeded();

            if (driver != null && driver.Exists())
            {
                _fallbackCops.Add(driver);
                driver.BlockPermanentEvents = false;
                driver.Task.DriveTo(_fallbackCruiser, SearchCenter, 12.0f, 22.0f, DrivingStyle.Rushed);
            }

            if (passenger != null && passenger.Exists())
            {
                _fallbackCops.Add(passenger);
                passenger.BlockPermanentEvents = false;
            }
        }

        private void ReleaseFallbackEntities()
        {
            for (int i = 0; i < _fallbackCops.Count; i++)
            {
                Ped cop = _fallbackCops[i];
                if (cop != null && cop.Exists())
                {
                    cop.MarkAsNoLongerNeeded();
                }
            }
            _fallbackCops.Clear();

            if (_fallbackCruiser != null)
            {
                if (_fallbackCruiser.Exists())
                {
                    _fallbackCruiser.IsSirenActive = false;
                    _fallbackCruiser.MarkAsNoLongerNeeded();
                }
                _fallbackCruiser = null;
            }

            _fallbackDispatched = false;
            _fallbackArrived = false;
        }

        private bool IsPlayerSpottedByPolice(Ped playerPed, WorldScanCache cache)
        {
            if (cache == null)
            {
                return false;
            }

            IReadOnlyList<Ped> nearbyCops = cache.NearbyCops;
            if (nearbyCops.Count == 0)
            {
                return false;
            }

            Vector3 playerPos = playerPed.Position;
            float closeSq = _config.CopCloseSpotRadius * _config.CopCloseSpotRadius;
            float spotSq = _config.CopSpotRadius * _config.CopSpotRadius;

            for (int i = 0; i < nearbyCops.Count; i++)
            {
                Ped ped = nearbyCops[i];
                if (ped == null || !ped.Exists() || ped.IsDead || ped.IsInjured || ped.IsRagdoll)
                {
                    continue;
                }

                float distSq = ped.Position.DistanceToSquared(playerPos);
                if (distSq > spotSq)
                {
                    continue;
                }

                bool hasLos = WitnessScanner.HasClearLos(ped, playerPed);
                Vehicle copVehicle = ped.IsInVehicle() ? ped.CurrentVehicle : null;
                if (!hasLos && copVehicle != null && copVehicle.Exists())
                {
                    hasLos = Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, copVehicle.Handle, playerPed.Handle, 17);
                }

                if (!hasLos)
                {
                    continue;
                }

                bool inCone = WitnessScanner.IsWithinVisionCone(ped, playerPos, _config.CopVisionDotThreshold);
                if (!inCone && copVehicle != null && copVehicle.Exists())
                {
                    Vector3 toPlayer = playerPos - copVehicle.Position;
                    float lenSq = toPlayer.LengthSquared();
                    if (lenSq > 0.0001f)
                    {
                        toPlayer /= (float)Math.Sqrt(lenSq);
                        inCone = Vector3.Dot(copVehicle.ForwardVector, toPlayer) > _config.CopVisionDotThreshold;
                    }
                }

                if (distSq <= closeSq || inCone)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
