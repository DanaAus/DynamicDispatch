using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Models;
using GTAVI_DynamicDispatch.Core;

namespace GTAVI_DynamicDispatch.Detection
{
    public sealed class CrimeDetector
    {
        private readonly ModConfig _config;
        private readonly HashSet<int> _recordedKillHandles = new HashSet<int>();
        private readonly Queue<int> _recentKillTimestampsMs = new Queue<int>();

        private readonly HashSet<int> _heatInjuredPedHandles = new HashSet<int>();
        private readonly HashSet<int> _heatKilledPedHandles = new HashSet<int>();
        private readonly HashSet<int> _heatDamagedVehicleHandles = new HashSet<int>();

        private float _lastVehicleSpeed;
        private int _lastVehicleHandle;
        private float _brandishTimer;
        private int _lastKillScanMs;
        private int _lastExplosionCheckMs;
        private int _lastHeatDamageScanMs;
        private int _lastSoloCuriosityMs;

        private readonly Dictionary<CrimeType, int> _lastEmitMs = new Dictionary<CrimeType, int>();

        public CrimeDetector(ModConfig config)
        {
            _config = config;
        }

        public void Reset()
        {
            _recordedKillHandles.Clear();
            _recentKillTimestampsMs.Clear();
            _heatInjuredPedHandles.Clear();
            _heatKilledPedHandles.Clear();
            _heatDamagedVehicleHandles.Clear();
            _lastVehicleSpeed = 0f;
            _lastVehicleHandle = 0;
            _brandishTimer = 0f;
            _lastKillScanMs = 0;
            _lastExplosionCheckMs = 0;
            _lastHeatDamageScanMs = 0;
            _lastSoloCuriosityMs = 0;
            _lastEmitMs.Clear();
        }

        /// <summary>
        /// Tracks cumulative injuries, civilian/police kills, and destroyed/damaged vehicles
        /// caused by the player across all states and returns bonus Heat seconds to add.
        /// </summary>
        public float CollectHeatDamageSeconds(Ped playerPed, WorldScanCache cache)
        {
            if (playerPed == null || !playerPed.Exists() || cache == null)
            {
                return 0f;
            }

            int nowMs = Game.GameTime;
            if (nowMs - _lastHeatDamageScanMs < 300)
            {
                return 0f;
            }
            _lastHeatDamageScanMs = nowMs;

            float bonusSeconds = 0f;
            Vehicle playerVeh = playerPed.IsInVehicle() ? playerPed.CurrentVehicle : playerPed.LastVehicle;
            Vector3 playerPos = playerPed.Position;
            const float pedScanSq = 55.0f * 55.0f;

            IReadOnlyList<Ped> nearbyPeds = cache.NearbyAllPeds;
            for (int i = 0; i < nearbyPeds.Count; i++)
            {
                Ped ped = nearbyPeds[i];
                if (ped == null || !ped.Exists() || !ped.IsHuman || ped.Position.DistanceToSquared(playerPos) > pedScanSq)
                {
                    continue;
                }

                bool damagedByPlayer = Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, playerPed.Handle, true);
                bool damagedByVeh = playerVeh != null && playerVeh.Exists() &&
                                    Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, playerVeh.Handle, true);

                if (!damagedByPlayer && !damagedByVeh)
                {
                    continue;
                }

                if (ped.IsDead)
                {
                    if (!_heatKilledPedHandles.Contains(ped.Handle))
                    {
                        _heatKilledPedHandles.Add(ped.Handle);
                        _heatInjuredPedHandles.Add(ped.Handle);
                        bonusSeconds += WitnessScanner.IsPolicePed(ped)
                            ? _config.HeatAddCopKillSeconds
                            : _config.HeatAddCivilianKillSeconds;
                    }
                }
                else if (ped.IsInjured || ped.Health < ped.MaxHealth)
                {
                    if (!_heatInjuredPedHandles.Contains(ped.Handle))
                    {
                        _heatInjuredPedHandles.Add(ped.Handle);
                        bonusSeconds += _config.HeatAddPedInjuredSeconds;
                    }
                }
            }

            IReadOnlyList<Vehicle> nearbyVehs = cache.NearbyVehicles;
            for (int i = 0; i < nearbyVehs.Count; i++)
            {
                Vehicle veh = nearbyVehs[i];
                if (veh == null || !veh.Exists())
                {
                    continue;
                }

                if (_heatDamagedVehicleHandles.Contains(veh.Handle))
                {
                    continue;
                }

                bool damagedByPlayer = Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, veh.Handle, playerPed.Handle, true);
                bool damagedByVeh = playerVeh != null && playerVeh.Exists() && veh.Handle != playerVeh.Handle &&
                                    Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, veh.Handle, playerVeh.Handle, true);

                if ((damagedByPlayer || damagedByVeh) && (veh.IsDead || veh.EngineHealth < 200f || veh.Health < 300))
                {
                    _heatDamagedVehicleHandles.Add(veh.Handle);
                    bonusSeconds += _config.HeatAddVehicleDamageSeconds;
                }
            }

            if (_heatInjuredPedHandles.Count > 256) _heatInjuredPedHandles.Clear();
            if (_heatKilledPedHandles.Count > 256) _heatKilledPedHandles.Clear();
            if (_heatDamagedVehicleHandles.Count > 256) _heatDamagedVehicleHandles.Clear();

            return bonusSeconds;
        }

        public CrimeEvent Update(float dt, Ped playerPed, WorldScanCache cache)
        {
            if (playerPed == null || !playerPed.Exists() || playerPed.IsDead || cache == null)
            {
                _brandishTimer = 0f;
                return null;
            }

            int nowMs = Game.GameTime;
            CrimeEvent bestCrime = null;

            // 1. Explosions caused by player (highest severity: 3*)
            if (nowMs - _lastExplosionCheckMs >= 150)
            {
                _lastExplosionCheckMs = nowMs;
                CrimeEvent explosion = DetectExplosion(playerPed, nowMs);
                bestCrime = PickHigherPriority(bestCrime, explosion);
            }

            // 2. Homicide & MassViolence (throttled ~250ms)
            if (nowMs - _lastKillScanMs >= 250)
            {
                _lastKillScanMs = nowMs;
                CrimeEvent homicide = DetectHomicides(playerPed, nowMs, cache);
                bestCrime = PickHigherPriority(bestCrime, homicide);
            }

            // 3. Gunfire (loud vs. suppressed)
            CrimeEvent gunfire = DetectGunfire(playerPed, nowMs);
            bestCrime = PickHigherPriority(bestCrime, gunfire);

            // 4. Carjacking
            CrimeEvent carjack = DetectCarjacking(playerPed, nowMs);
            bestCrime = PickHigherPriority(bestCrime, carjack);

            // 5. Melee assault
            CrimeEvent melee = DetectMeleeAssault(playerPed, nowMs, cache);
            bestCrime = PickHigherPriority(bestCrime, melee);

            // 6. Fatal traffic accidents (non-fatal / solo crashes draw brief curiosity only)
            CrimeEvent collision = DetectRecklessCollision(playerPed, nowMs, cache);
            bestCrime = PickHigherPriority(bestCrime, collision);

            // 7. Weapon brandishing
            CrimeEvent brandishing = DetectBrandishing(dt, playerPed, nowMs);
            bestCrime = PickHigherPriority(bestCrime, brandishing);

            return bestCrime;
        }

        private CrimeEvent DetectExplosion(Ped playerPed, int nowMs)
        {
            Vector3 pos = playerPed.Position;
            bool explosionNearby = Function.Call<bool>(
                Hash.IS_EXPLOSION_IN_SPHERE,
                -1,
                pos.X,
                pos.Y,
                pos.Z,
                45.0f);

            if (!explosionNearby)
            {
                return null;
            }

            int ownerHandle = Function.Call<int>(
                Hash.GET_OWNER_OF_EXPLOSION_IN_SPHERE,
                -1,
                pos.X,
                pos.Y,
                pos.Z,
                45.0f);

            if (ownerHandle <= 0 || ownerHandle != playerPed.Handle)
            {
                return null;
            }

            return TryCreateDebounced(
                CrimeType.Explosion,
                3,
                _config.ExplosionRadius,
                requiresStrictFov: false,
                isViolent: true,
                pos,
                nowMs,
                debounceMs: 1200);
        }

        private CrimeEvent DetectHomicides(Ped playerPed, int nowMs, WorldScanCache cache)
        {
            while (_recentKillTimestampsMs.Count > 0 && nowMs - _recentKillTimestampsMs.Peek() > 20000)
            {
                _recentKillTimestampsMs.Dequeue();
            }

            IReadOnlyList<Ped> nearby = cache.NearbyAllPeds;
            if (nearby.Count == 0)
            {
                return null;
            }

            Vector3 playerPos = playerPed.Position;
            const float scanSq = 45.0f * 45.0f;
            Vehicle playerVeh = playerPed.IsInVehicle() ? playerPed.CurrentVehicle : playerPed.LastVehicle;
            Weapon currentWeapon = playerPed.Weapons.Current;
            bool isUnarmedOnFoot = !playerPed.IsInVehicle() &&
                                   (currentWeapon == null || currentWeapon.Hash == WeaponHash.Unarmed);

            int newNonMeleeKills = 0;
            bool hadUnarmedKill = false;

            for (int i = 0; i < nearby.Count; i++)
            {
                Ped ped = nearby[i];
                if (ped == null || !ped.Exists() || !ped.IsDead || !ped.IsHuman || ped.Position.DistanceToSquared(playerPos) > scanSq)
                {
                    continue;
                }

                if (_recordedKillHandles.Contains(ped.Handle))
                {
                    continue;
                }

                bool damagedByPlayer = Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, playerPed.Handle, true);
                bool damagedByPlayerVehicle = playerVeh != null && playerVeh.Exists() &&
                    Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, playerVeh.Handle, true);

                if (damagedByPlayer || damagedByPlayerVehicle)
                {
                    _recordedKillHandles.Add(ped.Handle);
                    if (isUnarmedOnFoot && !damagedByPlayerVehicle)
                    {
                        hadUnarmedKill = true;
                    }
                    else
                    {
                        _recentKillTimestampsMs.Enqueue(nowMs);
                        newNonMeleeKills++;
                    }
                }
            }

            if (_recordedKillHandles.Count > 256)
            {
                _recordedKillHandles.Clear();
            }

            if (newNonMeleeKills <= 0)
            {
                if (hadUnarmedKill)
                {
                    return TryCreateDebounced(
                        CrimeType.MeleeAssault,
                        1,
                        _config.MeleeRadius,
                        requiresStrictFov: true,
                        isViolent: false,
                        playerPed.Position,
                        nowMs,
                        debounceMs: 1000);
                }
                return null;
            }

            if (_recentKillTimestampsMs.Count >= 3)
            {
                return TryCreateDebounced(
                    CrimeType.MassViolence,
                    3,
                    _config.ExplosionRadius,
                    requiresStrictFov: false,
                    isViolent: true,
                    playerPed.Position,
                    nowMs,
                    debounceMs: 800);
            }

            return TryCreateDebounced(
                CrimeType.Homicide,
                2,
                Math.Max(45.0f, _config.SuppressedGunRadius),
                requiresStrictFov: true,
                isViolent: true,
                playerPed.Position,
                nowMs,
                debounceMs: 800);
        }

        private CrimeEvent DetectGunfire(Ped playerPed, int nowMs)
        {
            if (!playerPed.IsShooting)
            {
                return null;
            }

            Weapon current = playerPed.Weapons.Current;
            if (current == null || current.Hash == WeaponHash.Unarmed || current.Hash == WeaponHash.Parachute)
            {
                return null;
            }

            bool silenced = Function.Call<bool>(Hash.IS_PED_CURRENT_WEAPON_SILENCED, playerPed.Handle);
            if (silenced)
            {
                // Suppress vanilla ambient shocking events so nearby NPCs with backs turned don't hear suppressed shots
                Function.Call(Hash.SUPPRESS_SHOCKING_EVENTS_NEXT_FRAME);
                Function.Call(Hash.REMOVE_ALL_SHOCKING_EVENTS, false);
            }

            float radius = silenced ? _config.SuppressedGunRadius : _config.UnsuppressedGunRadius;

            return TryCreateDebounced(
                CrimeType.Gunfire,
                2,
                radius,
                requiresStrictFov: silenced,
                isViolent: true,
                playerPed.Position,
                nowMs,
                debounceMs: 350,
                overrideFovDotThreshold: silenced ? _config.SuppressedVisionConeDotThreshold : (float?)null);
        }

        private CrimeEvent DetectCarjacking(Ped playerPed, int nowMs)
        {
            if (!playerPed.IsJacking)
            {
                return null;
            }

            return TryCreateDebounced(
                CrimeType.Carjacking,
                1,
                _config.CarjackRadius,
                requiresStrictFov: true,
                isViolent: false,
                playerPed.Position,
                nowMs,
                debounceMs: 1200);
        }

        private CrimeEvent DetectMeleeAssault(Ped playerPed, int nowMs, WorldScanCache cache)
        {
            if (!playerPed.IsInMeleeCombat)
            {
                return null;
            }

            IReadOnlyList<Ped> closePeds = cache.NearbyAllPeds;
            if (closePeds.Count == 0)
            {
                return null;
            }

            Vector3 playerPos = playerPed.Position;
            const float meleeSq = 5.5f * 5.5f;
            bool hitSomeone = false;

            for (int i = 0; i < closePeds.Count; i++)
            {
                Ped target = closePeds[i];
                if (target == null || !target.Exists() || target.Position.DistanceToSquared(playerPos) > meleeSq)
                {
                    continue;
                }

                if (Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, target.Handle, playerPed.Handle, true))
                {
                    hitSomeone = true;
                    break;
                }
            }

            if (!hitSomeone)
            {
                return null;
            }

            return TryCreateDebounced(
                CrimeType.MeleeAssault,
                1,
                _config.MeleeRadius,
                requiresStrictFov: true,
                isViolent: false,
                playerPed.Position,
                nowMs,
                debounceMs: 1000);
        }

        private CrimeEvent DetectRecklessCollision(Ped playerPed, int nowMs, WorldScanCache cache)
        {
            if (!playerPed.IsInVehicle())
            {
                _lastVehicleHandle = 0;
                _lastVehicleSpeed = 0f;
                return null;
            }

            Vehicle veh = playerPed.CurrentVehicle;
            if (veh == null || !veh.Exists() || veh.Driver == null || veh.Driver.Handle != playerPed.Handle)
            {
                _lastVehicleHandle = 0;
                _lastVehicleSpeed = 0f;
                return null;
            }

            float currentSpeed = veh.Speed;
            if (_lastVehicleHandle != veh.Handle)
            {
                _lastVehicleHandle = veh.Handle;
                _lastVehicleSpeed = currentSpeed;
                return null;
            }

            float speedDrop = _lastVehicleSpeed - currentSpeed;
            bool wasFast = _lastVehicleSpeed >= _config.RecklessMinSpeedMps;
            _lastVehicleSpeed = currentSpeed;

            if (!wasFast)
            {
                return null;
            }

            bool collided = Function.Call<bool>(Hash.HAS_ENTITY_COLLIDED_WITH_ANYTHING, veh.Handle);
            if (!collided && speedDrop < _config.RecklessSpeedDropMps)
            {
                return null;
            }

            // Strictly FATAL traffic accidents trigger 911; non-fatal / solo crashes only draw brief curiosity
            bool fatalHit = false;
            Vector3 vehPos = veh.Position;
            const float crashRadiusSq = 12.0f * 12.0f;

            IReadOnlyList<Ped> closePeds = cache.NearbyAllPeds;
            for (int i = 0; i < closePeds.Count; i++)
            {
                Ped ped = closePeds[i];
                if (ped == null || !ped.Exists() || !ped.IsDead || !ped.IsHuman || ped.Position.DistanceToSquared(vehPos) > crashRadiusSq)
                {
                    continue;
                }

                if (Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, veh.Handle, true))
                {
                    fatalHit = true;
                    break;
                }
            }

            if (fatalHit)
            {
                return TryCreateDebounced(
                    CrimeType.RecklessCollision,
                    1,
                    _config.RecklessCollisionRadius,
                    requiresStrictFov: true,
                    isViolent: false,
                    playerPed.Position,
                    nowMs,
                    debounceMs: 1500);
            }

            if (speedDrop >= _config.RecklessSpeedDropMps && nowMs - _lastSoloCuriosityMs >= 4000)
            {
                _lastSoloCuriosityMs = nowMs;
                TriggerSoloCrashCuriosity(veh, cache);
            }

            return null;
        }

        private void TriggerSoloCrashCuriosity(Vehicle crashedVeh, WorldScanCache cache)
        {
            IReadOnlyList<Ped> civilians = cache.NearbyCivilians;
            if (civilians.Count == 0)
            {
                return;
            }

            Vector3 vehPos = crashedVeh.Position;
            float radiusSq = _config.SoloCrashCuriosityRadius * _config.SoloCrashCuriosityRadius;
            int alerted = 0;

            for (int i = 0; i < civilians.Count && alerted < 3; i++)
            {
                Ped ped = civilians[i];
                if (ped == null || !ped.Exists() || ped.IsDead || ped.IsInjured || ped.IsRagdoll ||
                    ped.IsInVehicle() || ped.IsInCombat || !ped.IsHuman)
                {
                    continue;
                }

                if (ped.Position.DistanceToSquared(vehPos) > radiusSq)
                {
                    continue;
                }

                if (!Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, ped.Handle, crashedVeh.Handle, 17))
                {
                    continue;
                }

                // Brief curiosity glance (~2.2s) before walking away normally
                Function.Call(Hash.TASK_TURN_PED_TO_FACE_ENTITY, ped.Handle, crashedVeh.Handle, 2200);
                Function.Call(Hash.TASK_LOOK_AT_ENTITY, ped.Handle, crashedVeh.Handle, 2500, 0, 2);
                alerted++;
            }
        }

        private CrimeEvent DetectBrandishing(float dt, Ped playerPed, int nowMs)
        {
            if (playerPed.IsInVehicle())
            {
                _brandishTimer = 0f;
                return null;
            }

            bool aiming = Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING, Game.Player.Handle);
            Weapon current = playerPed.Weapons.Current;
            bool hasWeapon = current != null &&
                             current.Hash != WeaponHash.Unarmed &&
                             current.Hash != WeaponHash.Parachute &&
                             current.Hash != WeaponHash.PetrolCan;

            if (!aiming || !hasWeapon)
            {
                _brandishTimer = 0f;
                return null;
            }

            _brandishTimer += dt;
            if (_brandishTimer < _config.BrandishingHoldSeconds)
            {
                return null;
            }

            return TryCreateDebounced(
                CrimeType.Brandishing,
                1,
                _config.BrandishingRadius,
                requiresStrictFov: true,
                isViolent: false,
                playerPed.Position,
                nowMs,
                debounceMs: 1500);
        }

        private CrimeEvent TryCreateDebounced(
            CrimeType type,
            int severityStars,
            float radius,
            bool requiresStrictFov,
            bool isViolent,
            Vector3 position,
            int nowMs,
            int debounceMs,
            float? overrideFovDotThreshold = null)
        {
            if (_lastEmitMs.TryGetValue(type, out int lastMs) && nowMs - lastMs < debounceMs)
            {
                return null;
            }

            _lastEmitMs[type] = nowMs;
            return new CrimeEvent(type, severityStars, radius, requiresStrictFov, isViolent, position, nowMs, overrideFovDotThreshold);
        }

        private static CrimeEvent PickHigherPriority(CrimeEvent current, CrimeEvent candidate)
        {
            if (candidate == null)
            {
                return current;
            }

            if (current == null)
            {
                return candidate;
            }

            if (candidate.SeverityStars != current.SeverityStars)
            {
                return candidate.SeverityStars > current.SeverityStars ? candidate : current;
            }

            return candidate.Radius > current.Radius ? candidate : current;
        }
    }
}
