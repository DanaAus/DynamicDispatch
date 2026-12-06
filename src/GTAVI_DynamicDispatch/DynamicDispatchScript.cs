using System;
using System.IO;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Detection;
using GTAVI_DynamicDispatch.Dispatch;
using GTAVI_DynamicDispatch.Models;
using GTAVI_DynamicDispatch.UI;
using GTAVI_DynamicDispatch.Core;

namespace GTAVI_DynamicDispatch
{
    public sealed class DynamicDispatchScript : Script
    {
        private readonly ModConfig _config;
        private readonly WantedSuppressor _wantedSuppressor;
        private readonly CrimeDetector _crimeDetector;
        private readonly WitnessScanner _witnessScanner;
        private readonly WitnessCallStateMachine _witnessCall;
        private readonly InvestigationManager _investigation;
        private readonly PlayerProfileTracker _profileTracker;
        private readonly SurveillanceManager _surveillance;
        private readonly HeatManager _heatManager;
        private readonly WitnessHudRenderer _hudRenderer;
        private readonly WantedStarsHud _wantedStarsHud;
        private readonly WorldScanCache _scanCache;
        private readonly string _logPath;

        private CrimeEvent _pendingCrime;
        private int _pendingCrimeExpiresMs;
        private int _nextWitnessScanMs;

        private CrimeEvent _lastSignificantCrime;
        private int _lastSignificantCrimeMs;
        private bool _lastCrimeWasMasked;
        private bool _lastCrimeHadBodiesOrCasings;
        private bool _lastCrimeHadVehicle;

        private bool _hasEnteredGameplay;
        private float _gameplayReadyTimer;
        private bool _fatalDisabled;
        private bool _noiseDampened;

        private Vector3 _lastConfirmedSightingPos;
        private int _lastCopSightingMs;
        private Vector3 _prevPlayerPos;
        private float _pendingDamageHeatBuffer;
        private int _consecutiveTickErrors;
        private int _lastHudErrorLogMs;
        private int _lastCrimeActivityMs;
        private int _lastCrimeActivitySeverity;

        public DynamicDispatchScript()
        {
            _logPath = ResolveLogPath(Filename);

            try
            {
                _config = ModConfig.Load(Filename);
            }
            catch (Exception ex)
            {
                _config = new ModConfig();
                LogError("Config load failed; using defaults", ex);
            }

            _wantedSuppressor = new WantedSuppressor();
            _crimeDetector = new CrimeDetector(_config);
            _witnessScanner = new WitnessScanner(_config);
            _witnessCall = new WitnessCallStateMachine(_config);
            _investigation = new InvestigationManager(_config);
            _profileTracker = new PlayerProfileTracker();
            _surveillance = new SurveillanceManager(_config);
            _heatManager = new HeatManager(_config);
            _hudRenderer = new WitnessHudRenderer(_config);
            _wantedStarsHud = new WantedStarsHud(_config);
            _scanCache = new WorldScanCache();

            Tick += OnTick;
            Aborted += OnAborted;
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_fatalDisabled || !_config.Enabled)
            {
                return;
            }

            try
            {
                // Strict loading-screen gate BEFORE touching any gameplay or police natives
                if (Game.IsLoading)
                {
                    _gameplayReadyTimer = 0f;
                    return;
                }

                if (Function.Call<bool>(Hash.GET_IS_LOADING_SCREEN_ACTIVE))
                {
                    _gameplayReadyTimer = 0f;
                    return;
                }

                float dt = Game.LastFrameTime;
                if (dt <= 0f || dt > 0.25f)
                {
                    dt = 0.016f;
                }

                if (!_hasEnteredGameplay)
                {
                    Player player = Game.Player;
                    Ped initialPed = player != null ? player.Character : null;
                    bool ready = Screen.IsFadedIn &&
                                 player != null &&
                                 player.IsPlaying &&
                                 initialPed != null &&
                                 initialPed.Exists() &&
                                 !Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS);

                    if (!ready)
                    {
                        _gameplayReadyTimer = 0f;
                        return;
                    }

                    _gameplayReadyTimer += dt;
                    if (_gameplayReadyTimer < 2.0f)
                    {
                        return;
                    }

                    _hasEnteredGameplay = true;
                    if (_config.DebugLogging)
                    {
                        LogMessage("Entered gameplay; GTAVI_DynamicDispatch active.");
                    }
                }

                Ped playerPed = Game.Player.Character;
                if (playerPed == null || !playerPed.Exists())
                {
                    return;
                }

                bool isDeadOrArrested = playerPed.IsDead ||
                                        !Game.Player.IsPlaying ||
                                        Function.Call<bool>(Hash.IS_PLAYER_BEING_ARRESTED, Game.Player.Handle, true);

                if (isDeadOrArrested)
                {
                    _prevPlayerPos = Vector3.Zero;
                    RestorePlayerNoiseMultiplier();
                    ResetAllHeatAndIncidents();
                    _wantedSuppressor.Update(dt, pauseForMission: true, _config.TrainerCompatibility, playerPed, null, null);
                    return;
                }

                if (ShouldPauseForMissionOrCutscene())
                {
                    _prevPlayerPos = Vector3.Zero;
                    RestorePlayerNoiseMultiplier();
                    ResetActiveIncidentsOnly();
                    _heatManager.PauseForMission();
                    _wantedSuppressor.Update(dt, pauseForMission: true, _config.TrainerCompatibility, playerPed, null, null);
                    return;
                }

                // Trainer "Never Wanted" compatibility (GET_MAX_WANTED_LEVEL == 0 in Menyoo / Native Trainer)
                if (_config.TrainerCompatibility && Function.Call<int>(Hash.GET_MAX_WANTED_LEVEL) <= 0)
                {
                    _prevPlayerPos = Vector3.Zero;
                    RestorePlayerNoiseMultiplier();
                    ResetAllHeatAndIncidents();
                    _wantedSuppressor.Update(dt, pauseForMission: true, trainerCompatEnabled: true, playerPed, null, null);
                    return;
                }

                // Dampen ambient AI noise radius whenever the player is holding a suppressed weapon
                UpdateSuppressedNoiseMultiplier(playerPed);

                // Refresh shared spatial ped/vehicle/highway cache once per tick window
                _scanCache.Refresh(playerPed, needVehicles: true);

                // Prohibit character switching & keep protected relatives calm while Wanted or Heated
                bool isWantedOrHeated = Game.Player.WantedLevel > 0 || _heatManager.State.IsActive || _investigation.IsActive;
                if (isWantedOrHeated)
                {
                    DisableCharacterSwitchingThisFrame();
                    RelativeProtection.SuppressFleeForNearbyRelatives(_scanCache.NearbyRelatives);
                }

                int nowMs = Game.GameTime;
                if (playerPed.IsShooting || playerPed.IsJacking || playerPed.IsInMeleeCombat)
                {
                    _lastCrimeActivityMs = nowMs;
                }

                // 1. Update vanilla wanted suppressor & detect transitions (unexpected jump, trainer override, or escaped chase)
                PursuitTransition transition = _wantedSuppressor.Update(
                    dt: dt,
                    pauseForMission: false,
                    trainerCompatEnabled: _config.TrainerCompatibility,
                    playerPed: playerPed,
                    hasDirectPoliceWitness: () =>
                    {
                        bool isLoud = _pendingCrime != null && _pendingCrime.IsLoud;
                        return _witnessScanner.FindDirectPoliceWitness(playerPed, _config.DirectCopDetectionRadius, isLoud, _scanCache) != null;
                    },
                    isTrainerStarOverride: wantedNow =>
                    {
                        bool noRecentCrime = (nowMs - _lastCrimeActivityMs > 1500) &&
                                             _pendingCrime == null &&
                                             !_witnessCall.IsActive &&
                                             !_investigation.IsActive;
                        bool jumpedHighWithoutCrime = wantedNow >= 3 &&
                                                      (_lastCrimeActivitySeverity < 3 || nowMs - _lastCrimeActivityMs > 1500);
                        return noRecentCrime || jumpedHighWithoutCrime;
                    });

                if (transition == PursuitTransition.ClearedByDeathOrArrest || transition == PursuitTransition.ClearedByTrainer)
                {
                    ResetAllHeatAndIncidents();
                    return;
                }

                if (transition == PursuitTransition.TrainerLoweredStars)
                {
                    _heatManager.SetHeatStarsFromTrainer(Game.Player.WantedLevel);
                }
                else if (transition == PursuitTransition.EscalatedUnexpected || transition == PursuitTransition.EscalatedByTrainer)
                {
                    ClearWitnessAndInvestigationOnly();
                    EnsureHeatSeededForPursuit(playerPed);
                }
                else if (transition == PursuitTransition.EscapedToHeat)
                {
                    // Player evaded vanilla stars -> seamlessly carry peak stars & evidence into 10+ min Persistent Heat!
                    int peakStars = Math.Max(1, _wantedSuppressor.PeakPursuitStars);
                    Vector3 scenePos = _lastSignificantCrime != null && (nowMs - _lastSignificantCrimeMs < 180000)
                        ? _lastSignificantCrime.Position
                        : _wantedSuppressor.LastPursuitPosition;

                    if (scenePos == Vector3.Zero)
                    {
                        scenePos = playerPed.Position;
                    }

                    bool alreadyConfirmed = _heatManager.State.IdStatus == IdentificationStatus.Confirmed;
                    ActivateHeatAndFlushDamage(
                        peakStars,
                        scenePos,
                        idConfirmed: alreadyConfirmed,
                        playerWasMasked: _lastSignificantCrime != null ? _lastCrimeWasMasked : PlayerProfileTracker.IsPlayerMasked(playerPed),
                        hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                        hasVehicleTrace: _lastCrimeHadVehicle || _profileTracker.HasAnyHotVehicle,
                        recordedByCctv: false);

                    _wantedSuppressor.ResetPeakStats();
                }

                bool inPursuit = _wantedSuppressor.State == WantedSuppressionState.AuthorizedPursuit;

                // Collect cumulative injury, kill, and vehicle destruction Heat across all states
                float damageBonusSeconds = _crimeDetector.CollectHeatDamageSeconds(playerPed, _scanCache);
                if (damageBonusSeconds > 0f)
                {
                    AddOrBufferHeatTime(damageBonusSeconds);
                }

                // 2. Detect player crimes (even during chases, so peak evidence/CCTV stays live)
                CrimeEvent detectedCrime = _crimeDetector.Update(dt, playerPed, _scanCache);
                if (detectedCrime != null)
                {
                    _lastCrimeActivityMs = nowMs;
                    _lastCrimeActivitySeverity = Math.Max(_lastCrimeActivitySeverity, detectedCrime.SeverityStars);
                    RecordCrimeTraceMetadata(detectedCrime, playerPed, nowMs);
                    float crimeBonus = GetBonusHeatForCrime(detectedCrime);
                    if (crimeBonus > 0f)
                    {
                        AddOrBufferHeatTime(crimeBonus);
                    }

                    if (!inPursuit)
                    {
                        HandleDetectedCrime(detectedCrime, playerPed);
                        inPursuit = _wantedSuppressor.State == WantedSuppressionState.AuthorizedPursuit;
                    }
                    else
                    {
                        // Refresh crime scene during ongoing pursuit
                        ActivateHeatAndFlushDamage(
                            Math.Max(detectedCrime.SeverityStars, Game.Player.WantedLevel),
                            detectedCrime.Position,
                            idConfirmed: _heatManager.State.IdStatus == IdentificationStatus.Confirmed,
                            playerWasMasked: PlayerProfileTracker.IsPlayerMasked(playerPed),
                            hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                            hasVehicleTrace: _lastCrimeHadVehicle,
                            recordedByCctv: false);
                    }
                }

                // 3. Surveillance system (CCTV + Traffic Cameras + Cruiser ALPR) runs both during chases and Persistent Heat/Freeroam
                CrimeEvent recentCrimeForCctv = (_lastSignificantCrime != null && nowMs - _lastSignificantCrimeMs <= 8000)
                    ? _lastSignificantCrime
                    : null;

                bool isHeatedOrPursuit = inPursuit || _heatManager.State.IsActive || _investigation.IsActive;
                SurveillanceAlert survAlert = _surveillance.Update(
                    dt,
                    playerPed,
                    recentCrimeForCctv,
                    isHeatedOrPursuit,
                    _heatManager.State.HasVisualTraceMatch,
                    _profileTracker,
                    _scanCache);

                if (survAlert.Triggered)
                {
                    HandleSurveillanceAlert(survAlert, playerPed, inPursuit);
                    inPursuit = _wantedSuppressor.State == WantedSuppressionState.AuthorizedPursuit;
                }

                // 4. Persistent Heat update (runs during BOTH active pursuit and post-escape Heat!)
                if (_heatManager.State.IsActive)
                {
                    HeatUpdateResult heatResult = _heatManager.Update(dt, playerPed, inPursuit, _profileTracker, _witnessScanner, _scanCache);
                    if (!inPursuit && heatResult.EscalateToPursuitStars > 0)
                    {
                        EscalateToPursuit(heatResult.EscalateToPursuitStars, playerPed.Position, confirmId: true, playerPed);
                        inPursuit = true;
                    }
                    else if (!inPursuit && heatResult.RecognizedByCivilian != null && !_witnessCall.IsActive)
                    {
                        // A civilian anywhere on the map recognized our matching visual traces -> live 911 report!
                        var boloCrime = new CrimeEvent(
                            CrimeType.Brandishing,
                            _heatManager.State.HeatStars,
                            _config.PublicBoloRecognitionRadius,
                            requiresStrictFov: true,
                            isViolent: false,
                            playerPed.Position,
                            nowMs);
                        _pendingCrime = null;
                        _witnessCall.StartCall(heatResult.RecognizedByCivilian, boloCrime, playerPed);
                    }
                }

                // 5. While actively chased by vanilla cops, keep profile synced & prevent distant/teleport cop spawns
                if (inPursuit)
                {
                    bool teleported = _prevPlayerPos != Vector3.Zero &&
                                      playerPed.Position.DistanceToSquared(_prevPlayerPos) > 120f * 120f;
                    if (teleported)
                    {
                        _lastCopSightingMs = 0;
                    }

                    Ped spottingCop = _witnessScanner.FindDirectPoliceWitness(playerPed, _config.CopSpotRadius, isLoudCrime: false, _scanCache);
                    if (spottingCop != null)
                    {
                        _lastConfirmedSightingPos = playerPed.Position;
                        _lastCopSightingMs = nowMs;
                        _wantedSuppressor.ResumePursuitDispatch(playerPed.Position);

                        if (!PlayerProfileTracker.IsPlayerMasked(playerPed))
                        {
                            _heatManager.ConfirmIdentification(_profileTracker, playerPed);
                        }
                        else
                        {
                            _profileTracker.RecordKnownAppearance(playerPed, includeVehicle: true);
                        }
                    }
                    else if (Game.Player.WantedLevel < 5 &&
                             _lastConfirmedSightingPos != Vector3.Zero &&
                             (nowMs - _lastCopSightingMs >= 2500 || teleported) &&
                             playerPed.Position.DistanceToSquared(_lastConfirmedSightingPos) > 220f * 220f)
                    {
                        // Player escaped far out of the region (or teleported away) -> pin search at last known scene and stop remote spawns
                        _wantedSuppressor.SuppressRemotePursuitDispatch(_lastConfirmedSightingPos);
                    }

                    _prevPlayerPos = playerPed.Position;
                    bool copHasRecentLosPursuit = (nowMs - _lastCopSightingMs) < 2000;

                    // Render custom Red/Outlined stars & CCTV scan indicator during chase too
                    _hudRenderer.Cleanup();
                    RenderHudSafe(copHasRecentLosPursuit, includeWitnessHud: false);
                    _consecutiveTickErrors = 0;
                    return;
                }

                // 6. Active crime-scene investigation (pre-Heat when fleeing before 911 completed)
                if (_investigation.IsActive)
                {
                    InvestigationOutcome invOutcome = _investigation.Update(dt, playerPed, _witnessScanner, _scanCache, out int invStars, out Vector3 invCenter);
                    if (invOutcome == InvestigationOutcome.SpottedByPolice)
                    {
                        EscalateToPursuit(invStars, playerPed.Position, confirmId: !PlayerProfileTracker.IsPlayerMasked(playerPed), playerPed);
                        RenderHudSafe(copHasRecentLos: true, includeWitnessHud: false);
                        _consecutiveTickErrors = 0;
                        return;
                    }
                    else if (invOutcome == InvestigationOutcome.TimedOut)
                    {
                        // Investigation finished without spotting you -> area stays Heated
                        ActivateHeatAndFlushDamage(
                            invStars,
                            invCenter,
                            idConfirmed: _heatManager.State.IdStatus == IdentificationStatus.Confirmed,
                            playerWasMasked: PlayerProfileTracker.IsPlayerMasked(playerPed),
                            hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                            hasVehicleTrace: _lastCrimeHadVehicle,
                            recordedByCctv: false);
                    }
                }

                // 7. Find a civilian witness if we have a pending unreported crime
                if (_pendingCrime != null && nowMs <= _pendingCrimeExpiresMs &&
                    !_witnessCall.IsActive && !_witnessCall.IsInHandoffCooldown &&
                    nowMs >= _nextWitnessScanMs)
                {
                    _nextWitnessScanMs = nowMs + _config.ScanIntervalMs;

                    Ped directCop = _witnessScanner.FindDirectPoliceWitness(
                        playerPed,
                        Math.Max(_config.DirectCopDetectionRadius, _pendingCrime.Radius),
                        _pendingCrime.IsLoud,
                        _scanCache);

                    if (directCop != null)
                    {
                        EscalateToPursuit(_pendingCrime.SeverityStars, playerPed.Position, confirmId: !PlayerProfileTracker.IsPlayerMasked(playerPed), playerPed);
                        RenderHudSafe(copHasRecentLos: true, includeWitnessHud: false);
                        _consecutiveTickErrors = 0;
                        return;
                    }

                    Ped witness = _witnessScanner.FindClosestCivilianWitness(playerPed, _pendingCrime, _scanCache);
                    if (witness != null)
                    {
                        _witnessCall.StartCall(witness, _pendingCrime, playerPed);
                        _pendingCrime = null;
                    }
                }
                else if (_pendingCrime != null && nowMs > _pendingCrimeExpiresMs)
                {
                    _pendingCrime = null;
                }

                // 8. Update active 911 witness call
                if (_witnessCall.IsActive)
                {
                    WitnessUpdateResult result = _witnessCall.Update(dt, playerPed, _witnessScanner);
                    switch (result.Outcome)
                    {
                        case WitnessUpdateOutcome.Completed:
                            float witnessChance = result.WitnessSawUnmaskedPlayer
                                ? _config.UnmaskedWitnessIdChance
                                : _config.MaskedWitnessIdChance;
                            bool witnessIdConfirmed = _heatManager.TryRollIdentification(witnessChance, _profileTracker, playerPed);

                            ActivateHeatAndFlushDamage(
                                result.SeverityStars,
                                result.LastKnownPosition,
                                idConfirmed: witnessIdConfirmed,
                                playerWasMasked: !result.WitnessSawUnmaskedPlayer,
                                hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                                hasVehicleTrace: _lastCrimeHadVehicle,
                                recordedByCctv: false,
                                witnessCount: 1);

                            if (result.OnSceneWithLiveLos)
                            {
                                EscalateToPursuit(result.SeverityStars, playerPed.Position, confirmId: witnessIdConfirmed, playerPed);
                                RenderHudSafe(copHasRecentLos: false, includeWitnessHud: false);
                                _consecutiveTickErrors = 0;
                                return;
                            }
                            else
                            {
                                _investigation.StartOrUpdateInvestigation(result.LastKnownPosition, result.SeverityStars);
                            }
                            break;

                        case WitnessUpdateOutcome.Interrupted:
                        case WitnessUpdateOutcome.Intimidated:
                            _pendingCrime = new CrimeEvent(
                                CrimeType.Gunfire,
                                Math.Max(1, result.SeverityStars),
                                result.IsLoudCrime ? _config.UnsuppressedGunRadius : _config.CarjackRadius,
                                requiresStrictFov: !result.IsLoudCrime,
                                isViolent: true,
                                playerPed.Position,
                                nowMs);
                            _pendingCrimeExpiresMs = nowMs + 6000;
                            break;
                    }
                }

                // 9. Render world-to-screen witness HUD & custom wanted stars / CCTV scan HUD
                _prevPlayerPos = playerPed.Position;
                RenderHudSafe(copHasRecentLos: false, includeWitnessHud: true);
                _consecutiveTickErrors = 0;
            }
            catch (Exception ex)
            {
                _consecutiveTickErrors++;
                if (_consecutiveTickErrors >= 5)
                {
                    LogError("Repeated OnTick exceptions; disabling dynamic dispatch for this session", ex);
                    _fatalDisabled = true;
                    SafeCleanupOnError();
                }
                else
                {
                    LogError($"Transient OnTick exception ({_consecutiveTickErrors}/5)", ex);
                }
            }
        }

        private void RenderHudSafe(bool copHasRecentLos, bool includeWitnessHud)
        {
            try
            {
                if (includeWitnessHud)
                {
                    _hudRenderer.Render(_witnessCall);
                }
                _wantedStarsHud.Render(_heatManager, _investigation, _surveillance, copHasRecentLos);
            }
            catch (Exception ex)
            {
                int nowMs = Game.GameTime;
                if (nowMs - _lastHudErrorLogMs >= 30000)
                {
                    _lastHudErrorLogMs = nowMs;
                    LogError("HUD render exception (non-fatal)", ex);
                }
            }
        }

        private void HandleDetectedCrime(CrimeEvent crime, Ped playerPed)
        {
            Ped directCop = _witnessScanner.FindDirectPoliceWitness(
                playerPed,
                Math.Max(_config.DirectCopDetectionRadius, crime.Radius),
                crime.IsLoud,
                _scanCache);

            if (directCop != null)
            {
                bool masked = PlayerProfileTracker.IsPlayerMasked(playerPed);
                ActivateHeatAndFlushDamage(
                    crime.SeverityStars,
                    crime.Position,
                    idConfirmed: !masked,
                    playerWasMasked: masked,
                    hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                    hasVehicleTrace: _lastCrimeHadVehicle,
                    recordedByCctv: false);

                EscalateToPursuit(crime.SeverityStars, playerPed.Position, confirmId: !masked, playerPed);
                return;
            }

            if (_witnessCall.IsActive)
            {
                _witnessCall.UpgradeCrime(crime);
                return;
            }

            _pendingCrime = crime;
            _pendingCrimeExpiresMs = Game.GameTime + 4000;
            _nextWitnessScanMs = 0;
        }

        private void HandleSurveillanceAlert(SurveillanceAlert alert, Ped playerPed, bool inPursuit)
        {
            if (alert.IsAlprHit)
            {
                bool confirmed = _heatManager.TryRollIdentification(_config.AlprIdChance, _profileTracker, playerPed);
                if (inPursuit)
                {
                    _wantedSuppressor.UpdateWantedCentre(alert.Position);
                    if (confirmed) _heatManager.ConfirmIdentification(_profileTracker, playerPed);
                    return;
                }

                int stars = Math.Max(alert.SuggestedStars, _heatManager.State.IsActive ? _heatManager.State.HeatStars : 2);
                ActivateHeatAndFlushDamage(
                    stars,
                    alert.Position,
                    idConfirmed: true,
                    playerWasMasked: alert.PlayerWasMasked,
                    hasBodiesOrCasings: false,
                    hasVehicleTrace: true,
                    recordedByCctv: true);

                EscalateToPursuit(stars, alert.Position, confirmId: true, playerPed);
                return;
            }

            if (alert.IsCctvCrimeCapture)
            {
                float chance = alert.PlayerWasMasked ? _config.CctvMaskedIdChance : _config.CctvUnmaskedIdChance;
                bool confirmed = _heatManager.TryRollIdentification(chance, _profileTracker, playerPed);

                if (inPursuit)
                {
                    _wantedSuppressor.UpdateWantedCentre(alert.Position);
                    return;
                }

                int stars = Math.Max(alert.SuggestedStars, _heatManager.State.IsActive ? _heatManager.State.HeatStars : 1);
                ActivateHeatAndFlushDamage(
                    stars,
                    alert.Position,
                    idConfirmed: confirmed,
                    playerWasMasked: alert.PlayerWasMasked,
                    hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                    hasVehicleTrace: _lastCrimeHadVehicle,
                    recordedByCctv: true);

                _investigation.StartOrUpdateInvestigation(alert.Position, stars);
            }
        }

        private void EnsureHeatSeededForPursuit(Ped playerPed)
        {
            int stars = Math.Max(1, Game.Player.WantedLevel);
            _lastConfirmedSightingPos = playerPed.Position;
            _lastCopSightingMs = Game.GameTime;

            bool masked = PlayerProfileTracker.IsPlayerMasked(playerPed);
            if (!masked)
            {
                _profileTracker.RecordKnownAppearance(playerPed, includeVehicle: true);
            }
            else
            {
                _profileTracker.FlagCurrentVehicleHot(playerPed);
            }

            ActivateHeatAndFlushDamage(
                stars,
                playerPed.Position,
                idConfirmed: !masked,
                playerWasMasked: masked,
                hasBodiesOrCasings: _lastCrimeHadBodiesOrCasings,
                hasVehicleTrace: playerPed.IsInVehicle(),
                recordedByCctv: false);
        }

        private void ActivateHeatAndFlushDamage(
            int stars,
            Vector3 crimeScenePos,
            bool idConfirmed,
            bool playerWasMasked,
            bool hasBodiesOrCasings,
            bool hasVehicleTrace,
            bool recordedByCctv,
            int witnessCount = 0)
        {
            _heatManager.ActivateOrEscalateHeat(
                stars,
                crimeScenePos,
                idConfirmed,
                playerWasMasked,
                hasBodiesOrCasings,
                hasVehicleTrace,
                recordedByCctv,
                witnessCount);

            if (_pendingDamageHeatBuffer > 0f)
            {
                _heatManager.AddHeatTime(_pendingDamageHeatBuffer);
                _pendingDamageHeatBuffer = 0f;
            }
        }

        private void AddOrBufferHeatTime(float seconds)
        {
            if (seconds <= 0f) return;

            if (_heatManager.State.IsActive)
            {
                _heatManager.AddHeatTime(seconds);
            }
            else
            {
                _pendingDamageHeatBuffer = Math.Min(_config.MaxHeatDurationSeconds, _pendingDamageHeatBuffer + seconds);
            }
        }

        private float GetBonusHeatForCrime(CrimeEvent crime)
        {
            switch (crime.Type)
            {
                case CrimeType.Explosion:
                    return _config.HeatAddExplosionSeconds;
                case CrimeType.Gunfire:
                    return _config.HeatAddGunfireSeconds;
                case CrimeType.Carjacking:
                case CrimeType.MeleeAssault:
                case CrimeType.Brandishing:
                case CrimeType.RecklessCollision:
                    return _config.HeatAddMinorCrimeSeconds;
                default:
                    return 0f;
            }
        }

        private void RecordCrimeTraceMetadata(CrimeEvent crime, Ped playerPed, int nowMs)
        {
            _lastSignificantCrime = crime;
            _lastSignificantCrimeMs = nowMs;
            _lastCrimeWasMasked = PlayerProfileTracker.IsPlayerMasked(playerPed);

            if (crime.Type == CrimeType.Gunfire ||
                crime.Type == CrimeType.Homicide ||
                crime.Type == CrimeType.Explosion ||
                crime.Type == CrimeType.MassViolence)
            {
                _lastCrimeHadBodiesOrCasings = true;
            }

            if (playerPed.IsInVehicle())
            {
                _lastCrimeHadVehicle = true;
                _profileTracker.FlagCurrentVehicleHot(playerPed);
            }
        }

        private void EscalateToPursuit(int stars, Vector3 wantedCenter, bool confirmId, Ped playerPed)
        {
            ClearWitnessAndInvestigationOnly();
            _lastConfirmedSightingPos = wantedCenter;
            _lastCopSightingMs = Game.GameTime;
            if (confirmId)
            {
                _heatManager.ConfirmIdentification(_profileTracker, playerPed);
            }
            else
            {
                _profileTracker.FlagCurrentVehicleHot(playerPed);
            }
            _wantedSuppressor.AuthorizePursuit(stars, wantedCenter);
        }

        private void ClearWitnessAndInvestigationOnly()
        {
            _pendingCrime = null;
            _witnessCall.Cleanup();
            _investigation.Cleanup();
            _hudRenderer.Cleanup();
        }

        private void ResetActiveIncidentsOnly()
        {
            _pendingCrime = null;
            _crimeDetector.Reset();
            _witnessCall.Cleanup();
            _investigation.Cleanup();
            _surveillance.Reset();
            _hudRenderer.Cleanup();
        }

        private void ResetAllHeatAndIncidents()
        {
            ResetActiveIncidentsOnly();
            _heatManager.ClearAll();
            _profileTracker.ClearAll();
            _scanCache.Clear();
            _wantedSuppressor.ResetPeakStats();
            _lastSignificantCrime = null;
            _lastCrimeHadBodiesOrCasings = false;
            _lastCrimeHadVehicle = false;
            _lastConfirmedSightingPos = Vector3.Zero;
            _lastCopSightingMs = 0;
            _pendingDamageHeatBuffer = 0f;
            _lastCrimeActivityMs = 0;
            _lastCrimeActivitySeverity = 0;
        }

        private static void DisableCharacterSwitchingThisFrame()
        {
            Game.DisableControlThisFrame(Control.CharacterWheel);
            Game.DisableControlThisFrame(Control.SelectCharacterMichael);
            Game.DisableControlThisFrame(Control.SelectCharacterFranklin);
            Game.DisableControlThisFrame(Control.SelectCharacterTrevor);
            Game.DisableControlThisFrame(Control.SelectCharacterMultiplayer);
        }

        private bool ShouldPauseForMissionOrCutscene()
        {
            if (Game.IsCutsceneActive || Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS))
            {
                return true;
            }

            if (_config.PauseDuringMissions && (Game.IsMissionActive || Function.Call<bool>(Hash.GET_MISSION_FLAG)))
            {
                return true;
            }

            return false;
        }

        private void UpdateSuppressedNoiseMultiplier(Ped playerPed)
        {
            bool silenced = Function.Call<bool>(Hash.IS_PED_CURRENT_WEAPON_SILENCED, playerPed.Handle);
            if (silenced)
            {
                Function.Call(Hash.SET_PLAYER_NOISE_MULTIPLIER, Game.Player.Handle, 0.0f);
                Function.Call(Hash.SET_PLAYER_SNEAKING_NOISE_MULTIPLIER, Game.Player.Handle, 0.0f);
                _noiseDampened = true;
            }
            else if (_noiseDampened)
            {
                RestorePlayerNoiseMultiplier();
            }
        }

        private void RestorePlayerNoiseMultiplier()
        {
            if (!_noiseDampened)
            {
                return;
            }

            Function.Call(Hash.SET_PLAYER_NOISE_MULTIPLIER, Game.Player.Handle, 1.0f);
            Function.Call(Hash.SET_PLAYER_SNEAKING_NOISE_MULTIPLIER, Game.Player.Handle, 1.0f);
            _noiseDampened = false;
        }

        private void SafeCleanupOnError()
        {
            try
            {
                ResetAllHeatAndIncidents();
                if (!Game.IsLoading)
                {
                    RestorePlayerNoiseMultiplier();
                    _wantedSuppressor.RestoreVanilla();
                }
            }
            catch
            {
                // Ignore secondary cleanup errors
            }
        }

        private void OnAborted(object sender, EventArgs e)
        {
            try
            {
                _witnessCall.Cleanup();
                _investigation.Cleanup();
                _heatManager.ClearAll();
                _profileTracker.ClearAll();
                _surveillance.Reset();
                _hudRenderer.Cleanup();
                _witnessScanner.ClearHistory();
                _scanCache.Clear();
                if (!Game.IsLoading)
                {
                    RestorePlayerNoiseMultiplier();
                    _wantedSuppressor.RestoreVanilla();
                }
            }
            catch (Exception ex)
            {
                LogError("OnAborted exception", ex);
            }
        }

        private static string ResolveLogPath(string scriptFilename)
        {
            if (!string.IsNullOrWhiteSpace(scriptFilename))
            {
                return Path.ChangeExtension(scriptFilename, ".log");
            }

            return Path.Combine("scripts", "GTAVI_DynamicDispatch.log");
        }

        private void LogMessage(string message)
        {
            try
            {
                File.AppendAllText(_logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Never crash on logging
            }
        }

        private void LogError(string context, Exception ex)
        {
            LogMessage($"ERROR: {context}: {ex}");
        }
    }
}
