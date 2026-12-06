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
    public sealed class WitnessScanner
    {
        private static readonly int CopRelationshipGroupHash = Game.GenerateHash("COP");

        private readonly ModConfig _config;
        private readonly Random _rng = new Random();
        private readonly Dictionary<int, int> _silencedWitnessExpiryMs = new Dictionary<int, int>();
        private int _lastPruneMs;

        public WitnessScanner(ModConfig config)
        {
            _config = config;
        }

        public void MarkWitnessSilenced(Ped ped, float cooldownSeconds)
        {
            if (ped == null || !ped.Exists())
            {
                return;
            }

            int expiry = Game.GameTime + (int)(cooldownSeconds * 1000f);
            _silencedWitnessExpiryMs[ped.Handle] = expiry;
        }

        public bool IsSilenced(Ped ped)
        {
            if (ped == null || !ped.Exists())
            {
                return true;
            }

            return _silencedWitnessExpiryMs.TryGetValue(ped.Handle, out int expiryMs) && Game.GameTime < expiryMs;
        }

        public void ClearHistory()
        {
            _silencedWitnessExpiryMs.Clear();
        }

        public static bool IsPolicePed(Ped ped)
        {
            if (ped == null || !ped.Exists())
            {
                return false;
            }

            // GTA V PedTypes: 6 = Cop, 27 = SWAT, 29 = Army
            int pedType = Function.Call<int>(Hash.GET_PED_TYPE, ped.Handle);
            if (pedType == 6 || pedType == 27 || pedType == 29)
            {
                return true;
            }

            int relGroup = Function.Call<int>(Hash.GET_PED_RELATIONSHIP_GROUP_HASH, ped.Handle);
            if (relGroup == CopRelationshipGroupHash)
            {
                return true;
            }

            return ped.IsInPoliceVehicle;
        }

        public static bool HasClearLos(Ped observer, Ped target)
        {
            if (observer == null || target == null || !observer.Exists() || !target.Exists())
            {
                return false;
            }

            if (Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, observer.Handle, target.Handle, 17))
            {
                return true;
            }

            if (observer.IsInVehicle())
            {
                Vehicle veh = observer.CurrentVehicle;
                if (veh != null && veh.Exists() &&
                    Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, veh.Handle, target.Handle, 17))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsWithinVisionCone(Ped observer, Vector3 targetPos, float dotThreshold)
        {
            if (observer == null || !observer.Exists())
            {
                return false;
            }

            Vector3 toTarget = targetPos - observer.Position;
            float lenSq = toTarget.LengthSquared();
            if (lenSq < 0.0001f)
            {
                return true;
            }

            Vector3 dirToPlayer = toTarget / (float)Math.Sqrt(lenSq);
            return Vector3.Dot(observer.ForwardVector, dirToPlayer) > dotThreshold;
        }

        public Ped FindDirectPoliceWitness(Ped playerPed, float radius, bool isLoudCrime, WorldScanCache cache)
        {
            if (playerPed == null || !playerPed.Exists() || cache == null)
            {
                return null;
            }

            IReadOnlyList<Ped> cops = cache.NearbyCops;
            if (cops.Count == 0)
            {
                return null;
            }

            Ped closestCop = null;
            float closestDistSq = float.MaxValue;
            float radiusSq = radius * radius;
            Vector3 playerPos = playerPed.Position;

            for (int i = 0; i < cops.Count; i++)
            {
                Ped ped = cops[i];
                if (!IsCapableObserver(ped, playerPed))
                {
                    continue;
                }

                float distSq = ped.Position.DistanceToSquared(playerPos);
                if (distSq > radiusSq || distSq >= closestDistSq)
                {
                    continue;
                }

                if (!HasClearLos(ped, playerPed))
                {
                    continue;
                }

                bool closeLoudAwareness = isLoudCrime && distSq <= 15f * 15f;
                bool veryClose = distSq <= 8f * 8f;
                if (veryClose || closeLoudAwareness || IsWithinVisionCone(ped, playerPos, _config.VisionConeDotThreshold))
                {
                    closestCop = ped;
                    closestDistSq = distSq;
                }
            }

            return closestCop;
        }

        public Ped FindClosestCivilianWitness(Ped playerPed, CrimeEvent crime, WorldScanCache cache)
        {
            if (playerPed == null || !playerPed.Exists() || crime == null || cache == null)
            {
                return null;
            }

            PruneExpiredSilenced(Game.GameTime);

            IReadOnlyList<Ped> civilians = cache.NearbyCivilians;
            if (civilians.Count == 0)
            {
                return null;
            }

            Ped closestOnFoot = null;
            float closestOnFootDistSq = float.MaxValue;

            Ped closestInVehicle = null;
            float closestInVehicleDistSq = float.MaxValue;

            float radiusSq = crime.Radius * crime.Radius;
            float fovThreshold = crime.OverrideFovDotThreshold ?? _config.VisionConeDotThreshold;
            Vector3 playerPos = playerPed.Position;

            for (int i = 0; i < civilians.Count; i++)
            {
                Ped ped = civilians[i];
                if (!IsValidCivilianCandidate(ped, playerPed))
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
                    if (distSq >= closestInVehicleDistSq) continue;
                }
                else
                {
                    if (distSq >= closestOnFootDistSq) continue;
                }

                if (!HasClearLos(ped, playerPed))
                {
                    continue;
                }

                if (crime.RequiresStrictFov && !IsWithinVisionCone(ped, playerPos, fovThreshold))
                {
                    continue;
                }

                if (inVeh)
                {
                    closestInVehicle = ped;
                    closestInVehicleDistSq = distSq;
                }
                else
                {
                    closestOnFoot = ped;
                    closestOnFootDistSq = distSq;
                }
            }

            // Always prefer an on-foot witness over a passing vehicle occupant
            if (closestOnFoot != null)
            {
                return closestOnFoot;
            }

            if (closestInVehicle != null)
            {
                float chance = cache.IsPlayerOnHighway
                    ? _config.VehicleWitnessHighwayChance
                    : _config.VehicleWitnessCityChance;

                if (_rng.NextDouble() <= chance)
                {
                    return closestInVehicle;
                }

                // Failed roll: put this passing vehicle occupant on short 6s cooldown so it doesn't re-roll every tick
                MarkWitnessSilenced(closestInVehicle, 6.0f);
            }

            return null;
        }

        private bool IsValidCivilianCandidate(Ped ped, Ped playerPed)
        {
            if (!IsCapableObserver(ped, playerPed))
            {
                return false;
            }

            if (IsPolicePed(ped) || RelativeProtection.IsProtectedRelativeOrAlly(ped, playerPed))
            {
                return false;
            }

            // Do not pick the ped the player is actively aiming at or has already damaged
            if (Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, ped.Handle))
            {
                return false;
            }

            if (Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, playerPed.Handle, true))
            {
                return false;
            }

            if (playerPed.IsInVehicle())
            {
                Vehicle playerVeh = playerPed.CurrentVehicle;
                if (playerVeh != null && playerVeh.Exists() &&
                    Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ped.Handle, playerVeh.Handle, true))
                {
                    return false;
                }
            }

            if (ped.IsInVehicle())
            {
                Vehicle veh = ped.CurrentVehicle;
                if (veh == null || !veh.Exists() || veh.IsDead)
                {
                    return false;
                }
            }

            if (IsSilenced(ped))
            {
                return false;
            }

            return true;
        }

        private static bool IsCapableObserver(Ped ped, Ped playerPed)
        {
            if (ped == null || !ped.Exists() || ped.Handle == playerPed.Handle || ped.IsPlayer)
            {
                return false;
            }

            if (ped.IsDead || ped.IsInjured || ped.IsRagdoll || ped.IsBeingStunned || !ped.IsHuman)
            {
                return false;
            }

            return true;
        }

        private void PruneExpiredSilenced(int nowMs)
        {
            if (nowMs - _lastPruneMs < 5000 || _silencedWitnessExpiryMs.Count == 0)
            {
                return;
            }

            _lastPruneMs = nowMs;
            var expired = new List<int>();
            foreach (var kvp in _silencedWitnessExpiryMs)
            {
                if (nowMs >= kvp.Value)
                {
                    expired.Add(kvp.Key);
                }
            }

            for (int i = 0; i < expired.Count; i++)
            {
                _silencedWitnessExpiryMs.Remove(expired[i]);
            }
        }
    }
}
