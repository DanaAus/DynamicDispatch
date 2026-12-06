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
    public readonly struct SurveillanceAlert
    {
        public bool Triggered { get; }
        public bool IsAlprHit { get; }
        public bool IsCctvCrimeCapture { get; }
        public Vector3 Position { get; }
        public int SuggestedStars { get; }
        public bool PlayerWasMasked { get; }

        public SurveillanceAlert(
            bool triggered,
            bool isAlprHit,
            bool isCctvCrimeCapture,
            Vector3 position,
            int suggestedStars,
            bool playerWasMasked)
        {
            Triggered = triggered;
            IsAlprHit = isAlprHit;
            IsCctvCrimeCapture = isCctvCrimeCapture;
            Position = position;
            SuggestedStars = suggestedStars;
            PlayerWasMasked = playerWasMasked;
        }

        public static SurveillanceAlert None => new SurveillanceAlert(false, false, false, Vector3.Zero, 0, false);
    }

    public sealed class SurveillanceManager
    {
        private static readonly Model[] CctvModels =
        {
            new Model("prop_cctv_cam_01a"),
            new Model("prop_cctv_cam_01b"),
            new Model("prop_cctv_cam_02a"),
            new Model("prop_cctv_cam_03a"),
            new Model("prop_cctv_cam_04a"),
            new Model("prop_cctv_cam_04b"),
            new Model("prop_cctv_cam_04c"),
            new Model("prop_cctv_cam_05a"),
            new Model("prop_cctv_cam_06a"),
            new Model("prop_cctv_cam_07a"),
            new Model("ba_prop_battle_cctv_cam_01a")
        };

        private static readonly Model[] TrafficCameraModels =
        {
            new Model("prop_traffic_01a"),
            new Model("prop_traffic_01b"),
            new Model("prop_traffic_01d"),
            new Model("prop_traffic_02a"),
            new Model("prop_traffic_02b"),
            new Model("prop_traffic_03a"),
            new Model("prop_traffic_03b")
        };

        private readonly ModConfig _config;
        private readonly HashSet<int> _disabledCameraHandles = new HashSet<int>();
        private readonly Dictionary<int, int> _sourceCooldownUntilMs = new Dictionary<int, int>();

        private int _nextPropScanMs;
        private float _scanElapsed;
        private float _scanDuration;
        private int _activeSourceHandle;
        private int _activeSuggestedStars;
        private Ped _activeCruiserCop;

        public Prop ActiveScanCamera { get; private set; }
        public Vector3 ActiveScanPosition { get; private set; }
        public bool IsActiveScanAlpr { get; private set; }

        public float ScanProgressNormalized
        {
            get
            {
                if (_activeSourceHandle == 0 || _scanDuration <= 0.01f) return 0f;
                float p = _scanElapsed / _scanDuration;
                return p < 0f ? 0f : (p > 1f ? 1f : p);
            }
        }

        public bool IsScanning => _activeSourceHandle != 0;

        public SurveillanceManager(ModConfig config)
        {
            _config = config;
        }

        public void Reset()
        {
            ClearActiveScan();
            _sourceCooldownUntilMs.Clear();
            _disabledCameraHandles.Clear();
        }

        public SurveillanceAlert Update(
            float dt,
            Ped playerPed,
            CrimeEvent recentCrime,
            bool isHeatedOrPursuit,
            bool hasMatchingVisualTraces,
            PlayerProfileTracker profile,
            WorldScanCache cache)
        {
            if (playerPed == null || !playerPed.Exists() || (!_config.EnableCctv && !_config.EnableAlpr))
            {
                ClearActiveScan();
                return SurveillanceAlert.None;
            }

            int nowMs = Game.GameTime;

            // Check if current scanning CCTV camera was shot/broken/damaged by player
            if (ActiveScanCamera != null)
            {
                if (!ActiveScanCamera.Exists() || IsCameraDisabled(ActiveScanCamera, playerPed))
                {
                    if (ActiveScanCamera.Exists())
                    {
                        _disabledCameraHandles.Add(ActiveScanCamera.Handle);
                    }
                    PlayAudioCue("CANCEL", "HUD_FRONTEND_DEFAULT_SOUNDSET");
                    ClearActiveScan();
                    return SurveillanceAlert.None;
                }
            }

            // If we're actively locking on a source, verify LOS & range every tick
            if (_activeSourceHandle != 0)
            {
                return UpdateActiveScan(dt, playerPed, recentCrime, isHeatedOrPursuit, hasMatchingVisualTraces, profile, nowMs);
            }

            if (nowMs < _nextPropScanMs)
            {
                return SurveillanceAlert.None;
            }
            _nextPropScanMs = nowMs + 300;

            bool isHotVehicle = _config.EnableAlpr && profile.IsCurrentVehicleHot(playerPed, out _);

            // 1. ALPR check from nearby patrol cruisers (fastest, works anywhere on roads)
            if (isHotVehicle)
            {
                Ped cruiserCop = FindAlprPoliceUnit(playerPed, nowMs, cache);
                if (cruiserCop != null)
                {
                    StartScan(null, cruiserCop, cruiserCop.Handle, cruiserCop.Position, isAlpr: true, duration: 1.0f, suggestedStars: 2);
                    return SurveillanceAlert.None;
                }
            }

            // 2. ALPR check from nearby traffic cameras
            if (isHotVehicle)
            {
                Prop trafficCam = FindNearestValidProp(playerPed, TrafficCameraModels, _config.TrafficCamScanRadius, nowMs, checkDisabled: false);
                if (trafficCam != null)
                {
                    StartScan(trafficCam, null, trafficCam.Handle, trafficCam.Position, isAlpr: true, duration: 1.2f, suggestedStars: 2);
                    return SurveillanceAlert.None;
                }
            }

            // 3. CCTV crime / heated-suspect check
            if (_config.EnableCctv)
            {
                bool shouldCctvWatch = recentCrime != null ||
                                       (isHeatedOrPursuit && hasMatchingVisualTraces && !PlayerProfileTracker.IsPlayerMasked(playerPed));

                if (shouldCctvWatch)
                {
                    Prop cctv = FindNearestValidProp(playerPed, CctvModels, _config.CctvScanRadius, nowMs, checkDisabled: true);
                    if (cctv != null)
                    {
                        int stars = recentCrime != null ? recentCrime.SeverityStars : 1;
                        StartScan(cctv, null, cctv.Handle, cctv.Position, isAlpr: false, duration: _config.CctvScanDurationSeconds, suggestedStars: stars);
                    }
                }
            }

            return SurveillanceAlert.None;
        }

        private SurveillanceAlert UpdateActiveScan(
            float dt,
            Ped playerPed,
            CrimeEvent recentCrime,
            bool isHeatedOrPursuit,
            bool hasMatchingVisualTraces,
            PlayerProfileTracker profile,
            int nowMs)
        {
            if (IsActiveScanAlpr)
            {
                if (!profile.IsCurrentVehicleHot(playerPed, out _))
                {
                    ClearActiveScan();
                    return SurveillanceAlert.None;
                }

                if (ActiveScanCamera != null)
                {
                    if (!ActiveScanCamera.Exists() ||
                        ActiveScanCamera.Position.DistanceToSquared(playerPed.Position) > (_config.TrafficCamScanRadius + 5f) * (_config.TrafficCamScanRadius + 5f) ||
                        !Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, ActiveScanCamera.Handle, playerPed.Handle, 17))
                    {
                        ClearActiveScan();
                        return SurveillanceAlert.None;
                    }
                    ActiveScanPosition = ActiveScanCamera.Position;
                }
                else
                {
                    if (_activeCruiserCop == null || !_activeCruiserCop.Exists() || _activeCruiserCop.IsDead ||
                        _activeCruiserCop.Position.DistanceToSquared(playerPed.Position) > (_config.AlprCruiserScanRadius + 5f) * (_config.AlprCruiserScanRadius + 5f) ||
                        !Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, _activeCruiserCop.Handle, playerPed.Handle, 17))
                    {
                        ClearActiveScan();
                        return SurveillanceAlert.None;
                    }
                    ActiveScanPosition = _activeCruiserCop.Position;
                }
            }
            else
            {
                // CCTV scan
                bool stillRelevant = recentCrime != null ||
                                     (isHeatedOrPursuit && hasMatchingVisualTraces && !PlayerProfileTracker.IsPlayerMasked(playerPed));

                if (!stillRelevant || ActiveScanCamera == null || !ActiveScanCamera.Exists() ||
                    ActiveScanCamera.Position.DistanceToSquared(playerPed.Position) > (_config.CctvScanRadius + 4f) * (_config.CctvScanRadius + 4f) ||
                    !Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, ActiveScanCamera.Handle, playerPed.Handle, 17))
                {
                    ClearActiveScan();
                    return SurveillanceAlert.None;
                }

                if (recentCrime != null && recentCrime.SeverityStars > _activeSuggestedStars)
                {
                    _activeSuggestedStars = recentCrime.SeverityStars;
                }
                ActiveScanPosition = ActiveScanCamera.Position;
            }

            _scanElapsed += dt;
            if (_scanElapsed >= _scanDuration)
            {
                int sourceHandle = _activeSourceHandle;
                bool wasAlpr = IsActiveScanAlpr;
                int stars = _activeSuggestedStars;
                bool masked = PlayerProfileTracker.IsPlayerMasked(playerPed);
                Vector3 playerPos = playerPed.Position;

                _sourceCooldownUntilMs[sourceHandle] = nowMs + 15000;
                ClearActiveScan();
                PlayAudioCue("5_SEC_WARNING", "HUD_MINI_GAME_SOUNDSET");

                return new SurveillanceAlert(
                    triggered: true,
                    isAlprHit: wasAlpr,
                    isCctvCrimeCapture: !wasAlpr,
                    position: playerPos,
                    suggestedStars: stars,
                    playerWasMasked: masked);
            }

            return SurveillanceAlert.None;
        }

        private void StartScan(Prop camProp, Ped cruiserCop, int handle, Vector3 pos, bool isAlpr, float duration, int suggestedStars)
        {
            ActiveScanCamera = camProp;
            _activeCruiserCop = cruiserCop;
            _activeSourceHandle = handle;
            ActiveScanPosition = pos;
            IsActiveScanAlpr = isAlpr;
            _scanElapsed = 0f;
            _scanDuration = Math.Max(0.4f, duration);
            _activeSuggestedStars = Math.Max(1, suggestedStars);
        }

        private void ClearActiveScan()
        {
            ActiveScanCamera = null;
            _activeCruiserCop = null;
            _activeSourceHandle = 0;
            ActiveScanPosition = Vector3.Zero;
            IsActiveScanAlpr = false;
            _scanElapsed = 0f;
            _scanDuration = 0f;
            _activeSuggestedStars = 0;
        }

        private Prop FindNearestValidProp(Ped playerPed, Model[] models, float radius, int nowMs, bool checkDisabled)
        {
            Prop[] props = World.GetNearbyProps(playerPed.Position, radius, models);
            if (props == null || props.Length == 0)
            {
                return null;
            }

            Prop best = null;
            float bestDistSq = float.MaxValue;
            Vector3 playerPos = playerPed.Position;

            for (int i = 0; i < props.Length; i++)
            {
                Prop prop = props[i];
                if (prop == null || !prop.Exists())
                {
                    continue;
                }

                if (_disabledCameraHandles.Contains(prop.Handle))
                {
                    continue;
                }

                if (_sourceCooldownUntilMs.TryGetValue(prop.Handle, out int cooldownMs) && nowMs < cooldownMs)
                {
                    continue;
                }

                if (checkDisabled && IsCameraDisabled(prop, playerPed))
                {
                    _disabledCameraHandles.Add(prop.Handle);
                    continue;
                }

                float distSq = prop.Position.DistanceToSquared(playerPos);
                if (distSq >= bestDistSq)
                {
                    continue;
                }

                if (!Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, prop.Handle, playerPed.Handle, 17))
                {
                    continue;
                }

                best = prop;
                bestDistSq = distSq;
            }

            return best;
        }

        private Ped FindAlprPoliceUnit(Ped playerPed, int nowMs, WorldScanCache cache)
        {
            if (cache == null)
            {
                return null;
            }

            IReadOnlyList<Ped> nearbyCops = cache.NearbyCops;
            if (nearbyCops.Count == 0)
            {
                return null;
            }

            Vector3 playerPos = playerPed.Position;
            float radiusSq = _config.AlprCruiserScanRadius * _config.AlprCruiserScanRadius;

            for (int i = 0; i < nearbyCops.Count; i++)
            {
                Ped ped = nearbyCops[i];
                if (ped == null || !ped.Exists() || ped.IsDead || !ped.IsInVehicle())
                {
                    continue;
                }

                if (ped.Position.DistanceToSquared(playerPos) > radiusSq)
                {
                    continue;
                }

                if (_sourceCooldownUntilMs.TryGetValue(ped.Handle, out int cooldownMs) && nowMs < cooldownMs)
                {
                    continue;
                }

                Vehicle cruiser = ped.CurrentVehicle;
                if (cruiser == null || !cruiser.Exists())
                {
                    continue;
                }

                if (Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, cruiser.Handle, playerPed.Handle, 17))
                {
                    return ped;
                }
            }

            return null;
        }

        private static bool IsCameraDisabled(Prop cam, Ped playerPed)
        {
            if (Function.Call<bool>(Hash.HAS_OBJECT_BEEN_BROKEN, cam.Handle))
            {
                return true;
            }

            if (Function.Call<int>(Hash.GET_ENTITY_HEALTH, cam.Handle) <= 0)
            {
                return true;
            }

            if (Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, cam.Handle, playerPed.Handle, true))
            {
                return true;
            }

            return false;
        }

        private void PlayAudioCue(string soundName, string soundSet)
        {
            if (!_config.EnableAudioCues) return;
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, soundName, soundSet, true);
        }
    }
}
