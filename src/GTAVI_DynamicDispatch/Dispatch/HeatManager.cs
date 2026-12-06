using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Detection;
using GTAVI_DynamicDispatch.Models;
using GTAVI_DynamicDispatch.Core;

namespace GTAVI_DynamicDispatch.Dispatch
{
    public readonly struct HeatUpdateResult
    {
        public int EscalateToPursuitStars { get; }
        public Ped RecognizedByCivilian { get; }

        public HeatUpdateResult(int escalateToPursuitStars, Ped recognizedByCivilian)
        {
            EscalateToPursuitStars = escalateToPursuitStars;
            RecognizedByCivilian = recognizedByCivilian;
        }

        public static HeatUpdateResult None => new HeatUpdateResult(0, null);
    }

    public sealed class HeatManager
    {
        private readonly ModConfig _config;
        private readonly Random _rng = new Random();
        private readonly List<Vehicle> _patrolVehicles = new List<Vehicle>();
        private readonly List<Ped> _patrolPeds = new List<Ped>();

        private float _patrolSpawnTimer;
        private int _lastCopCheckMs;
        private int _lastForensicsCheckMs;
        private int _lastSurroundingCheckMs;
        private int _lastCrowdRecognitionMs;
        private bool _missionPausedBlipsRemoved;

        public HeatState State { get; } = new HeatState();

        public HeatManager(ModConfig config)
        {
            _config = config;
        }

        public void ActivateOrEscalateHeat(
            int stars,
            Vector3 crimeScenePos,
            bool idConfirmed,
            bool playerWasMasked,
            bool hasBodiesOrCasings,
            bool hasVehicleTrace,
            bool recordedByCctv,
            int witnessCount = 0)
        {
            int clampedStars = ClampStars(stars);
            int previousStars = State.HeatStars;

            State.IsActive = true;
            State.HeatStars = Math.Max(State.HeatStars, clampedStars);

            float targetDuration = ComputeDurationForStars(State.HeatStars);
            if (targetDuration > State.InitialDurationSeconds)
            {
                State.InitialDurationSeconds = Math.Min(_config.MaxHeatDurationSeconds, targetDuration);
            }
            if (targetDuration > State.RemainingSeconds)
            {
                State.RemainingSeconds = Math.Min(_config.MaxHeatDurationSeconds, targetDuration);
            }

            if (idConfirmed)
            {
                State.IdStatus = IdentificationStatus.Confirmed;
            }

            AddOrUpdateCrimeScene(
                crimeScenePos,
                clampedStars,
                playerWasMasked,
                hasBodiesOrCasings,
                hasVehicleTrace,
                witnessCount,
                recordedByCctv);

            if (State.IsMapWideLockdown)
            {
                // 5-star map-wide SWAT & Military lockdown replaces small regional zones
                ClearZoneBlipsOnly();
                if (previousStars < 5)
                {
                    PlayAudioCue("5_SEC_WARNING", "HUD_MINI_GAME_SOUNDSET");
                }
            }
            else
            {
                AddOrMergeHeatZone(crimeScenePos, State.HeatStars);
            }
        }

        public bool TryRollIdentification(float chance, PlayerProfileTracker profile, Ped playerPed)
        {
            if (chance <= 0f)
            {
                return false;
            }

            if (State.IdStatus == IdentificationStatus.Confirmed)
            {
                RefreshKnownProfile(profile, playerPed);
                return true;
            }

            if (_rng.NextDouble() <= chance)
            {
                State.IdStatus = IdentificationStatus.Confirmed;
                RefreshKnownProfile(profile, playerPed);
                return true;
            }

            return false;
        }

        public void AddHeatTime(float additionalSeconds)
        {
            if (!State.IsActive || additionalSeconds <= 0f)
            {
                return;
            }

            State.RemainingSeconds = Math.Min(_config.MaxHeatDurationSeconds, State.RemainingSeconds + additionalSeconds);
            if (State.RemainingSeconds > State.InitialDurationSeconds)
            {
                State.InitialDurationSeconds = State.RemainingSeconds;
            }
        }

        public void ConfirmIdentification(PlayerProfileTracker profile, Ped playerPed)
        {
            State.IdStatus = IdentificationStatus.Confirmed;
            RefreshKnownProfile(profile, playerPed);
        }

        public void SetHeatStarsFromTrainer(int stars)
        {
            if (!State.IsActive)
            {
                return;
            }

            int clamped = ClampStars(stars);
            State.HeatStars = clamped;
            if (!State.IsMapWideLockdown && State.Zones.Count > 0 && _config.ShowHeatZoneBlip)
            {
                for (int i = 0; i < State.Zones.Count; i++)
                {
                    State.Zones[i].Stars = clamped;
                    State.Zones[i].Radius = GetRadiusForStars(clamped);
                    CreateZoneBlips(State.Zones[i]);
                }
            }
            else if (State.IsMapWideLockdown)
            {
                ClearZoneBlipsOnly();
            }
        }

        public HeatUpdateResult Update(
            float dt,
            Ped playerPed,
            bool isInActiveVanillaPursuit,
            PlayerProfileTracker profile,
            WitnessScanner scanner,
            WorldScanCache cache)
        {
            if (!State.IsActive || playerPed == null || !playerPed.Exists() || cache == null)
            {
                return HeatUpdateResult.None;
            }

            if (_missionPausedBlipsRemoved)
            {
                RestoreBlipsAfterMission();
            }

            // Evaluate every individual trace (Face, Haircut, Outfit, Mask, Vehicle) independently
            PoliceEvidenceFlags activeTraces = profile.EvaluateActiveMatchingTraces(playerPed, out bool inHotVehicle);
            State.ActiveMatchingTraces = activeTraces;
            State.ActiveMatchingTraceCount = PlayerProfileTracker.CountFlags(activeTraces);
            State.IdStatus = activeTraces != PoliceEvidenceFlags.None
                ? IdentificationStatus.Confirmed
                : IdentificationStatus.Unknown;

            int nowMs = Game.GameTime;

            // Update whether police units are nearby/surrounding the player (turns stars Red)
            if (nowMs - _lastSurroundingCheckMs >= 250)
            {
                _lastSurroundingCheckMs = nowMs;
                State.CopsNearbyOrSurrounding = AreCopsSurrounding(playerPed, cache);
            }

            // Examine crime scenes for forensic traces -> may record new traces on suspect
            if (nowMs - _lastForensicsCheckMs >= 2500)
            {
                _lastForensicsCheckMs = nowMs;
                UpdateCrimeSceneForensics(nowMs, profile, playerPed);
            }

            bool insideZone = IsPlayerInsideAnyZone(playerPed.Position);
            State.PlayerInsideAnyZone = insideZone;

            int nearbyCivilians = CountNearbyCivilians(playerPed, 25.0f, cache);
            State.PlayerExposedInPublic = insideZone || State.CopsNearbyOrSurrounding || nearbyCivilians >= 2;

            if (isInActiveVanillaPursuit)
            {
                // Combine with vanilla chase: keep Heat active & synced with peak stars
                int wanted = Game.Player.WantedLevel;
                if (wanted > State.HeatStars)
                {
                    State.HeatStars = ClampStars(wanted);
                    if (State.IsMapWideLockdown)
                    {
                        ClearZoneBlipsOnly();
                    }
                }

                float minDuration = ComputeDurationForStars(State.HeatStars);
                if (State.RemainingSeconds < minDuration)
                {
                    State.RemainingSeconds = Math.Min(_config.MaxHeatDurationSeconds, minDuration);
                }

                State.IsCoolingPausedByCrowd = false;
                State.IsDisguisedDecayBoost = false;
                return HeatUpdateResult.None;
            }

            // Active map-wide Public / Crowd BOLO recognition whenever visual traces still match!
            Ped recognizedByCiv = null;
            int boloIntervalMs = (int)(_config.PublicBoloIntervalSeconds * 1000f);
            if (State.HasVisualTraceMatch && nowMs - _lastCrowdRecognitionMs >= boloIntervalMs)
            {
                _lastCrowdRecognitionMs = nowMs;
                int visualMatches = PlayerProfileTracker.CountVisualFlags(activeTraces);
                float baseChance = visualMatches == 1 ? 0.12f : (visualMatches == 2 ? 0.35f : 0.60f);
                if (nearbyCivilians >= 4)
                {
                    baseChance += 0.15f;
                }
                if (baseChance > 0.85f) baseChance = 0.85f;

                Ped candidateCiv = FindRecognizingCivilian(playerPed, cache, scanner);
                if (candidateCiv != null)
                {
                    if (candidateCiv.IsInVehicle())
                    {
                        float vehMult = cache.IsPlayerOnHighway
                            ? _config.VehicleWitnessHighwayChance
                            : _config.VehicleWitnessCityChance;
                        baseChance *= vehMult;
                    }

                    if (_rng.NextDouble() <= baseChance)
                    {
                        recognizedByCiv = candidateCiv;
                    }
                }
            }

            // Crowded public areas while visual traces match pause Heat cooldown
            bool crowded = nearbyCivilians >= _config.CrowdPedThreshold;
            if (crowded && State.HasVisualTraceMatch)
            {
                State.IsCoolingPausedByCrowd = true;
                State.IsDisguisedDecayBoost = false;
            }
            else
            {
                State.IsCoolingPausedByCrowd = false;

                float decayRate = 1.0f;
                bool layingLow = (!insideZone || State.IsMapWideLockdown) && !crowded && activeTraces == PoliceEvidenceFlags.None;
                if (layingLow)
                {
                    decayRate = _config.DisguisedDecayMultiplier;
                    State.IsDisguisedDecayBoost = true;
                }
                else
                {
                    State.IsDisguisedDecayBoost = false;
                }

                State.RemainingSeconds -= dt * decayRate;
                if (State.RemainingSeconds <= 0f)
                {
                    PlayAudioCue("Goal_Reached", "DLC_HEIST_HACKING_SNAKE_SOUNDS");
                    ClearAll();
                    return HeatUpdateResult.None;
                }
            }

            // Spawn & maintain regional patrols (1-4*) or map-wide SWAT/Military (5*)
            UpdatePatrols(dt, playerPed, insideZone);

            // Check if patrolling cops/SWAT/Military spot and recognize the player
            if (nowMs - _lastCopCheckMs >= 200)
            {
                _lastCopCheckMs = nowMs;
                if (IsPlayerRecognizedByPatrol(playerPed, inHotVehicle, insideZone, cache))
                {
                    RefreshKnownProfile(profile, playerPed);
                    return new HeatUpdateResult(State.HeatStars, null);
                }
            }

            return new HeatUpdateResult(0, recognizedByCiv);
        }

        public void PauseForMission()
        {
            if (!State.IsActive)
            {
                return;
            }

            if (!_missionPausedBlipsRemoved)
            {
                ClearZoneBlipsOnly();
                ReleaseAllPatrols();
                _missionPausedBlipsRemoved = true;
            }
        }

        public void ClearAll()
        {
            State.Reset();
            ReleaseAllPatrols();
            _patrolSpawnTimer = 0f;
            _missionPausedBlipsRemoved = false;
        }

        private void RestoreBlipsAfterMission()
        {
            _missionPausedBlipsRemoved = false;
            if (!State.IsActive || State.IsMapWideLockdown || !_config.ShowHeatZoneBlip)
            {
                return;
            }

            for (int i = 0; i < State.Zones.Count; i++)
            {
                CreateZoneBlips(State.Zones[i]);
            }
        }

        private float ComputeDurationForStars(int stars)
        {
            float baseSec;
            switch (stars)
            {
                case 5: baseSec = _config.HeatBaseSeconds5Star; break;
                case 4: baseSec = _config.HeatBaseSeconds4Star; break;
                case 3: baseSec = _config.HeatBaseSeconds3Star; break;
                case 2: baseSec = _config.HeatBaseSeconds2Star; break;
                default: baseSec = _config.HeatBaseSeconds1Star; break;
            }
            return Math.Min(_config.MaxHeatDurationSeconds, Math.Max(30.0f, baseSec));
        }

        private float GetRadiusForStars(int stars)
        {
            switch (stars)
            {
                case 1: return _config.HeatRadius1Star;
                case 2: return _config.HeatRadius2Star;
                case 3: return _config.HeatRadius3Star;
                default: return _config.HeatRadius4Star;
            }
        }

        private void AddOrUpdateCrimeScene(
            Vector3 pos,
            int stars,
            bool playerWasMasked,
            bool hasBodiesOrCasings,
            bool hasVehicleTrace,
            int witnessCount,
            bool recordedByCctv)
        {
            for (int i = 0; i < State.CrimeScenes.Count; i++)
            {
                CrimeSceneRecord existing = State.CrimeScenes[i];
                if (existing.Position.DistanceToSquared(pos) <= 50f * 50f)
                {
                    existing.SeverityStars = Math.Max(existing.SeverityStars, stars);
                    existing.HasBodiesOrCasings |= hasBodiesOrCasings;
                    existing.HasVehicleTrace |= hasVehicleTrace;
                    existing.WitnessCount += witnessCount;
                    existing.RecordedByCctv |= recordedByCctv;
                    if (!playerWasMasked) existing.PlayerWasMasked = false;
                    return;
                }
            }

            if (State.CrimeScenes.Count >= 8)
            {
                State.CrimeScenes.RemoveAt(0);
            }

            State.CrimeScenes.Add(new CrimeSceneRecord(
                pos,
                Game.GameTime,
                stars,
                playerWasMasked,
                hasBodiesOrCasings,
                hasVehicleTrace,
                witnessCount,
                recordedByCctv));
        }

        private void AddOrMergeHeatZone(Vector3 center, int stars)
        {
            float radius = GetRadiusForStars(stars);

            for (int i = 0; i < State.Zones.Count; i++)
            {
                HeatZone zone = State.Zones[i];
                if (zone.Center.DistanceToSquared(center) <= 150f * 150f)
                {
                    zone.Stars = Math.Max(zone.Stars, stars);
                    zone.Radius = Math.Max(zone.Radius, radius);
                    zone.DeleteBlips();
                    if (_config.ShowHeatZoneBlip)
                    {
                        CreateZoneBlips(zone);
                    }
                    return;
                }
            }

            if (State.Zones.Count >= 4)
            {
                State.Zones[0].DeleteBlips();
                State.Zones.RemoveAt(0);
            }

            var newZone = new HeatZone
            {
                Center = center,
                Radius = radius,
                Stars = stars
            };

            if (_config.ShowHeatZoneBlip)
            {
                CreateZoneBlips(newZone);
            }

            State.Zones.Add(newZone);
        }

        private static void CreateZoneBlips(HeatZone zone)
        {
            zone.DeleteBlips();

            Blip radiusBlip = World.CreateBlip(zone.Center, zone.Radius);
            if (radiusBlip != null && radiusBlip.Exists())
            {
                radiusBlip.IsShortRange = false;
                Function.Call(Hash.SET_BLIP_HIGH_DETAIL, radiusBlip.Handle, true);
                Function.Call(Hash.SET_BLIP_DISPLAY, radiusBlip.Handle, 4);
                Function.Call(Hash.SET_BLIP_ALPHA, radiusBlip.Handle, 75);
                Function.Call(Hash.SET_BLIP_COLOUR, radiusBlip.Handle, 1); // Red heat zone
                zone.ZoneBlip = radiusBlip;
            }

            Blip centerBlip = World.CreateBlip(zone.Center);
            if (centerBlip != null && centerBlip.Exists())
            {
                centerBlip.Sprite = BlipSprite.PoliceStation;
                centerBlip.Scale = 0.75f;
                centerBlip.IsShortRange = true;
                centerBlip.Name = "Active Heat Zone";
                Function.Call(Hash.SET_BLIP_COLOUR, centerBlip.Handle, 1);
                zone.CenterBlip = centerBlip;
            }
        }

        private void ClearZoneBlipsOnly()
        {
            for (int i = 0; i < State.Zones.Count; i++)
            {
                State.Zones[i].DeleteBlips();
            }
        }

        private void UpdateCrimeSceneForensics(int nowMs, PlayerProfileTracker profile, Ped playerPed)
        {
            if (State.IdStatus == IdentificationStatus.Confirmed)
            {
                return;
            }

            for (int i = 0; i < State.CrimeScenes.Count; i++)
            {
                CrimeSceneRecord scene = State.CrimeScenes[i];
                if (scene.ForensicsExamined)
                {
                    continue;
                }

                bool enoughTimeElapsed = (nowMs - scene.CreatedAtMs) >= 35000;
                bool copAtScene = HasPoliceNearPoint(scene.Position, 28.0f);

                if (copAtScene || enoughTimeElapsed)
                {
                    scene.ForensicsExamined = true;
                    float chance = scene.ComputeEvidenceIdChance(_config);
                    if (TryRollIdentification(chance, profile, playerPed))
                    {
                        PlayAudioCue("Highlight_Move", "DLC_HEIST_PLANNING_BOARD_SOUNDS");
                        return;
                    }
                }
            }
        }

        private void UpdatePatrols(float dt, Ped playerPed, bool insideZone)
        {
            PruneDeadOrDistantPatrols(playerPed.Position);

            if (!State.IsMapWideLockdown && !IsNearAnyZone(playerPed.Position, 280.0f))
            {
                if (_patrolVehicles.Count > 0 || _patrolPeds.Count > 0)
                {
                    ReleaseAllPatrols();
                }
                return;
            }

            if (_config.MaxHeatPatrolVehicles <= 0)
            {
                return;
            }

            bool shouldPatrolHere = State.IsMapWideLockdown || insideZone || IsNearAnyZone(playerPed.Position, 100.0f);
            if (!shouldPatrolHere)
            {
                return;
            }

            _patrolSpawnTimer += dt;
            if (_patrolSpawnTimer < _config.PatrolSpawnIntervalSeconds)
            {
                return;
            }
            _patrolSpawnTimer = 0f;

            if (_patrolVehicles.Count >= _config.MaxHeatPatrolVehicles)
            {
                return;
            }

            TrySpawnHeatPatrol(playerPed.Position);
        }

        private void TrySpawnHeatPatrol(Vector3 playerPos)
        {
            // Pick a road node ~115m away from the player
            double angle = _rng.NextDouble() * Math.PI * 2.0;
            float dist = 105.0f + (float)(_rng.NextDouble() * 35.0);
            Vector3 probe = playerPos + new Vector3((float)Math.Cos(angle) * dist, (float)Math.Sin(angle) * dist, 0f);

            var outPos = new OutputArgument();
            var outHeading = new OutputArgument();
            bool found = Function.Call<bool>(
                Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING,
                probe.X,
                probe.Y,
                probe.Z,
                outPos,
                outHeading,
                1,
                3.0f,
                0);

            if (!found)
            {
                return;
            }

            Vector3 spawnPos = outPos.GetResult<Vector3>();
            float heading = outHeading.GetResult<float>();

            if (spawnPos.DistanceToSquared(playerPos) < 60f * 60f)
            {
                return;
            }

            Model vehModel;
            Model pedModel;
            bool armWithRifle = false;

            if (State.IsMapWideLockdown)
            {
                bool spawnMilitary = (_patrolVehicles.Count % 2 == 1);
                vehModel = spawnMilitary ? new Model(VehicleHash.Crusader) : new Model(VehicleHash.FBI2);
                pedModel = spawnMilitary ? new Model(PedHash.Marine03SMY) : new Model(PedHash.Swat01SMY);
                armWithRifle = true;
            }
            else if (State.HeatStars >= 3)
            {
                vehModel = new Model(VehicleHash.Police3);
                pedModel = new Model(PedHash.Cop01SMY);
            }
            else
            {
                vehModel = new Model(VehicleHash.Police);
                pedModel = new Model(PedHash.Cop01SMY);
            }

            if (!vehModel.IsValid || !pedModel.IsValid)
            {
                return;
            }

            // Non-blocking request; if uncached, skip this interval and spawn next tick once loaded
            if (!vehModel.IsLoaded) vehModel.Request();
            if (!pedModel.IsLoaded) pedModel.Request();
            if (!vehModel.IsLoaded || !pedModel.IsLoaded)
            {
                return;
            }

            Vehicle cruiser = World.CreateVehicle(vehModel, spawnPos, heading);
            vehModel.MarkAsNoLongerNeeded();

            if (cruiser == null || !cruiser.Exists())
            {
                pedModel.MarkAsNoLongerNeeded();
                return;
            }

            cruiser.IsSirenActive = State.IsMapWideLockdown;
            _patrolVehicles.Add(cruiser);

            Vector3 patrolTarget = State.IsMapWideLockdown ? playerPos : GetNearestZoneCenter(playerPos);

            Ped driver = cruiser.CreatePedOnSeat(VehicleSeat.Driver, pedModel);
            Ped passenger = cruiser.CreatePedOnSeat(VehicleSeat.Passenger, pedModel);
            pedModel.MarkAsNoLongerNeeded();

            ConfigurePatrolPed(driver, armWithRifle);
            ConfigurePatrolPed(passenger, armWithRifle);

            if (driver != null && driver.Exists())
            {
                driver.Task.DriveTo(cruiser, patrolTarget, 15.0f, 18.0f, DrivingStyle.Normal);
            }
        }

        private void ConfigurePatrolPed(Ped ped, bool armWithRifle)
        {
            if (ped == null || !ped.Exists())
            {
                return;
            }

            Function.Call(Hash.SET_PED_AS_COP, ped.Handle, true);
            if (armWithRifle)
            {
                ped.Weapons.Give(WeaponHash.CarbineRifle, 120, true, true);
            }
            _patrolPeds.Add(ped);
        }

        private void PruneDeadOrDistantPatrols(Vector3 playerPos)
        {
            const float maxDistSq = 280f * 280f;

            for (int i = _patrolPeds.Count - 1; i >= 0; i--)
            {
                Ped ped = _patrolPeds[i];
                if (ped == null || !ped.Exists() || ped.IsDead || ped.Position.DistanceToSquared(playerPos) > maxDistSq)
                {
                    if (ped != null && ped.Exists()) ped.MarkAsNoLongerNeeded();
                    _patrolPeds.RemoveAt(i);
                }
            }

            for (int i = _patrolVehicles.Count - 1; i >= 0; i--)
            {
                Vehicle veh = _patrolVehicles[i];
                if (veh == null || !veh.Exists() || veh.IsDead || veh.Position.DistanceToSquared(playerPos) > maxDistSq)
                {
                    if (veh != null && veh.Exists())
                    {
                        veh.IsSirenActive = false;
                        veh.MarkAsNoLongerNeeded();
                    }
                    _patrolVehicles.RemoveAt(i);
                }
            }
        }

        private void ReleaseAllPatrols()
        {
            for (int i = 0; i < _patrolPeds.Count; i++)
            {
                Ped ped = _patrolPeds[i];
                if (ped != null && ped.Exists())
                {
                    ped.MarkAsNoLongerNeeded();
                }
            }
            _patrolPeds.Clear();

            for (int i = 0; i < _patrolVehicles.Count; i++)
            {
                Vehicle veh = _patrolVehicles[i];
                if (veh != null && veh.Exists())
                {
                    veh.IsSirenActive = false;
                    veh.MarkAsNoLongerNeeded();
                }
            }
            _patrolVehicles.Clear();
        }

        private bool IsPlayerRecognizedByPatrol(Ped playerPed, bool inHotVehicle, bool insideZone, WorldScanCache cache)
        {
            float spotRadius;
            float closeRadius;

            if (!State.IsMapWideLockdown && !insideZone)
            {
                // Outside 1-4* Heat Zones: if no traces match at all, ambient patrols ignore player
                if (State.ActiveMatchingTraces == PoliceEvidenceFlags.None)
                {
                    return false;
                }

                if (inHotVehicle)
                {
                    spotRadius = _config.CopSpotRadius;
                    closeRadius = _config.CopCloseSpotRadius;
                }
                else
                {
                    int visualMatches = PlayerProfileTracker.CountVisualFlags(State.ActiveMatchingTraces);
                    spotRadius = visualMatches >= 2 ? 26.0f : 14.0f;
                    closeRadius = 8.0f;
                }
            }
            else if (State.ActiveMatchingTraces != PoliceEvidenceFlags.None)
            {
                spotRadius = _config.CopSpotRadius;
                closeRadius = _config.CopCloseSpotRadius;
            }
            else
            {
                // All traces cleared inside zone: dramatic reduction in spotting range
                spotRadius = Math.Max(10.0f, _config.CopSpotRadius * _config.DisguisedCopSpotMultiplier);
                closeRadius = Math.Max(4.0f, _config.CopCloseSpotRadius * _config.DisguisedCopSpotMultiplier);
            }

            if (State.IsMapWideLockdown && (inHotVehicle || !PlayerProfileTracker.IsPlayerMasked(playerPed)))
            {
                spotRadius += 10.0f;
            }

            IReadOnlyList<Ped> nearbyCops = cache.NearbyCops;
            if (nearbyCops.Count == 0)
            {
                return false;
            }

            Vector3 playerPos = playerPed.Position;
            float spotSq = spotRadius * spotRadius;
            float closeSq = closeRadius * closeRadius;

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
                Vehicle copVeh = ped.IsInVehicle() ? ped.CurrentVehicle : null;
                if (!hasLos && copVeh != null && copVeh.Exists())
                {
                    hasLos = Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, copVeh.Handle, playerPed.Handle, 17);
                }

                if (!hasLos)
                {
                    continue;
                }

                bool inCone = WitnessScanner.IsWithinVisionCone(ped, playerPos, _config.CopVisionDotThreshold);
                if (!inCone && copVeh != null && copVeh.Exists())
                {
                    Vector3 toPlayer = playerPos - copVeh.Position;
                    float lenSq = toPlayer.LengthSquared();
                    if (lenSq > 0.0001f)
                    {
                        toPlayer /= (float)Math.Sqrt(lenSq);
                        inCone = Vector3.Dot(copVeh.ForwardVector, toPlayer) > _config.CopVisionDotThreshold;
                    }
                }

                if (distSq <= closeSq || inCone)
                {
                    return true;
                }
            }

            return false;
        }

        private bool AreCopsSurrounding(Ped playerPed, WorldScanCache cache)
        {
            IReadOnlyList<Ped> nearbyCops = cache.NearbyCops;
            if (nearbyCops.Count == 0)
            {
                return false;
            }

            Vector3 playerPos = playerPed.Position;
            float radSq = _config.CopsSurroundingRadius * _config.CopsSurroundingRadius;

            for (int i = 0; i < nearbyCops.Count; i++)
            {
                Ped ped = nearbyCops[i];
                if (ped != null && ped.Exists() && !ped.IsDead && ped.Position.DistanceToSquared(playerPos) <= radSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasPoliceNearPoint(Vector3 pos, float radius)
        {
            Ped[] nearby = World.GetNearbyPeds(pos, radius);
            if (nearby == null) return false;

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

        private static int CountNearbyCivilians(Ped playerPed, float radius, WorldScanCache cache)
        {
            IReadOnlyList<Ped> civilians = cache.NearbyCivilians;
            if (civilians.Count == 0)
            {
                return 0;
            }

            Vector3 playerPos = playerPed.Position;
            float radSq = radius * radius;
            int count = 0;

            for (int i = 0; i < civilians.Count; i++)
            {
                Ped ped = civilians[i];
                if (ped != null && ped.Exists() && !ped.IsDead && ped.IsHuman && ped.Position.DistanceToSquared(playerPos) <= radSq)
                {
                    count++;
                }
            }
            return count;
        }

        private bool IsPlayerInsideAnyZone(Vector3 pos)
        {
            for (int i = 0; i < State.Zones.Count; i++)
            {
                HeatZone zone = State.Zones[i];
                if (pos.DistanceToSquared(zone.Center) <= zone.Radius * zone.Radius)
                {
                    return true;
                }
            }
            return false;
        }

        private bool IsNearAnyZone(Vector3 pos, float extraMargin)
        {
            for (int i = 0; i < State.Zones.Count; i++)
            {
                HeatZone zone = State.Zones[i];
                float r = zone.Radius + extraMargin;
                if (pos.DistanceToSquared(zone.Center) <= r * r)
                {
                    return true;
                }
            }
            return false;
        }

        private Vector3 GetNearestZoneCenter(Vector3 pos)
        {
            if (State.Zones.Count == 0)
            {
                return pos;
            }

            Vector3 best = State.Zones[0].Center;
            float bestDistSq = pos.DistanceToSquared(best);
            for (int i = 1; i < State.Zones.Count; i++)
            {
                float d = pos.DistanceToSquared(State.Zones[i].Center);
                if (d < bestDistSq)
                {
                    bestDistSq = d;
                    best = State.Zones[i].Center;
                }
            }
            return best;
        }

        private Ped FindRecognizingCivilian(Ped playerPed, WorldScanCache cache, WitnessScanner scanner)
        {
            IReadOnlyList<Ped> civilians = cache.NearbyCivilians;
            if (civilians.Count == 0)
            {
                return null;
            }

            Vector3 playerPos = playerPed.Position;
            float radiusSq = _config.PublicBoloRecognitionRadius * _config.PublicBoloRecognitionRadius;
            Ped bestOnFoot = null;
            float bestOnFootDistSq = float.MaxValue;
            Ped bestInVeh = null;
            float bestInVehDistSq = float.MaxValue;

            for (int i = 0; i < civilians.Count; i++)
            {
                Ped ped = civilians[i];
                if (ped == null || !ped.Exists() || ped.IsDead || ped.IsInjured || ped.IsRagdoll ||
                    ped.IsBeingStunned || !ped.IsHuman || scanner.IsSilenced(ped))
                {
                    continue;
                }

                float distSq = ped.Position.DistanceToSquared(playerPos);
                if (distSq > radiusSq)
                {
                    continue;
                }

                bool inVeh = ped.IsInVehicle();
                if (inVeh)
                {
                    Vehicle veh = ped.CurrentVehicle;
                    if (veh == null || !veh.Exists() || veh.IsDead || distSq >= bestInVehDistSq)
                    {
                        continue;
                    }
                }
                else if (distSq >= bestOnFootDistSq)
                {
                    continue;
                }

                if (!WitnessScanner.HasClearLos(ped, playerPed))
                {
                    continue;
                }

                if (!WitnessScanner.IsWithinVisionCone(ped, playerPos, _config.VisionConeDotThreshold))
                {
                    continue;
                }

                if (inVeh)
                {
                    bestInVeh = ped;
                    bestInVehDistSq = distSq;
                }
                else
                {
                    bestOnFoot = ped;
                    bestOnFootDistSq = distSq;
                }
            }

            return bestOnFoot ?? bestInVeh;
        }

        private static void RefreshKnownProfile(PlayerProfileTracker profile, Ped playerPed)
        {
            if (profile == null || playerPed == null || !playerPed.Exists())
            {
                return;
            }
            profile.RecordKnownAppearance(playerPed, includeVehicle: true);
        }

        private static int ClampStars(int stars)
        {
            if (stars < 1) return 1;
            if (stars > 5) return 5;
            return stars;
        }

        private void PlayAudioCue(string soundName, string soundSet)
        {
            if (!_config.EnableAudioCues) return;
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, soundName, soundSet, true);
        }
    }
}
