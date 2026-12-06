using System;
using GTA;
using GTA.Math;
using GTA.Native;

namespace GTAVI_DynamicDispatch.Dispatch
{
    public enum WantedSuppressionState
    {
        Uninitialized = 0,
        Suppressed = 1,
        AuthorizedPursuit = 2,
        MissionPaused = 3
    }

    public enum PursuitTransition
    {
        None = 0,
        EscalatedUnexpected = 1,
        EscapedToHeat = 2,
        ClearedByDeathOrArrest = 3,
        ClearedByTrainer = 4,
        EscalatedByTrainer = 5,
        TrainerLoweredStars = 6
    }

    public sealed class WantedSuppressor
    {
        public WantedSuppressionState State { get; private set; } = WantedSuppressionState.Uninitialized;
        public int PeakPursuitStars { get; private set; }
        public Vector3 LastPursuitPosition { get; private set; }

        private bool _hasModifiedVanillaFlags;
        private bool _remoteDispatchSuppressed;
        private int _lastPursuitWantedLevel;
        private float _flashingDurationSeconds;

        public PursuitTransition Update(
            float dt,
            bool pauseForMission,
            bool trainerCompatEnabled,
            Ped playerPed,
            Func<bool> hasDirectPoliceWitness,
            Func<int, bool> isTrainerStarOverride)
        {
            int playerHandle = Game.Player.Handle;

            if (pauseForMission)
            {
                if (_hasModifiedVanillaFlags)
                {
                    RestoreVanillaInternal(playerHandle);
                    _hasModifiedVanillaFlags = false;
                }
                _remoteDispatchSuppressed = false;
                _lastPursuitWantedLevel = 0;
                _flashingDurationSeconds = 0f;
                State = WantedSuppressionState.MissionPaused;
                return PursuitTransition.None;
            }

            if (State == WantedSuppressionState.Uninitialized || State == WantedSuppressionState.MissionPaused)
            {
                if (Game.Player.WantedLevel > 0)
                {
                    State = WantedSuppressionState.AuthorizedPursuit;
                    _lastPursuitWantedLevel = Game.Player.WantedLevel;
                    _flashingDurationSeconds = 0f;
                    PeakPursuitStars = Math.Max(PeakPursuitStars, Game.Player.WantedLevel);
                    if (playerPed != null && playerPed.Exists())
                    {
                        LastPursuitPosition = playerPed.Position;
                    }
                }
                else
                {
                    State = WantedSuppressionState.Suppressed;
                    _lastPursuitWantedLevel = 0;
                    _flashingDurationSeconds = 0f;
                }
                _remoteDispatchSuppressed = false;
            }

            if (State == WantedSuppressionState.AuthorizedPursuit)
            {
                int currentWanted = Game.Player.WantedLevel;
                if (currentWanted <= 0)
                {
                    bool arrested = Function.Call<bool>(Hash.IS_PLAYER_BEING_ARRESTED, playerHandle, true);
                    bool dead = playerPed == null || !playerPed.Exists() || playerPed.IsDead;

                    _remoteDispatchSuppressed = false;
                    State = WantedSuppressionState.Suppressed;
                    ApplySuppressionNatives(playerHandle);

                    bool wasNaturalEvasion = _flashingDurationSeconds >= 4.0f;
                    _lastPursuitWantedLevel = 0;
                    _flashingDurationSeconds = 0f;

                    if (dead || arrested)
                    {
                        PeakPursuitStars = 0;
                        return PursuitTransition.ClearedByDeathOrArrest;
                    }

                    if (trainerCompatEnabled && !wasNaturalEvasion)
                    {
                        PeakPursuitStars = 0;
                        return PursuitTransition.ClearedByTrainer;
                    }

                    return PursuitTransition.EscapedToHeat;
                }

                // Track vanilla flashing duration to tell genuine evasion apart from trainer Clear Wanted
                bool isVanillaFlashing = Function.Call<bool>(Hash.ARE_PLAYER_FLASHING_STARS_ABOUT_TO_DROP, playerHandle);
                if (isVanillaFlashing)
                {
                    _flashingDurationSeconds += dt;
                }
                else
                {
                    _flashingDurationSeconds = 0f;
                }

                // Detect trainer lowering stars while still wanted (vanilla never drops stars one-by-one)
                PursuitTransition result = PursuitTransition.None;
                if (trainerCompatEnabled && _lastPursuitWantedLevel > 0 && currentWanted < _lastPursuitWantedLevel)
                {
                    PeakPursuitStars = currentWanted;
                    result = PursuitTransition.TrainerLoweredStars;
                }
                else if (currentWanted > PeakPursuitStars)
                {
                    PeakPursuitStars = currentWanted;
                }
                _lastPursuitWantedLevel = currentWanted;

                if (_remoteDispatchSuppressed)
                {
                    // Keep vanilla cops from spawning near a distant/teleported player while stars decay
                    Function.Call(Hash.SET_DISPATCH_COPS_FOR_PLAYER, playerHandle, false);
                    Function.Call(Hash.SET_PLAYER_WANTED_CENTRE_POSITION, playerHandle, LastPursuitPosition.X, LastPursuitPosition.Y, LastPursuitPosition.Z);
                    _hasModifiedVanillaFlags = true;
                }
                else
                {
                    if (playerPed != null && playerPed.Exists())
                    {
                        LastPursuitPosition = playerPed.Position;
                    }

                    if (_hasModifiedVanillaFlags)
                    {
                        RestoreVanillaInternal(playerHandle);
                        _hasModifiedVanillaFlags = false;
                    }
                }
                return result;
            }

            // State == Suppressed
            ApplySuppressionNatives(playerHandle);

            int wantedNow = Game.Player.WantedLevel;
            if (wantedNow > 0)
            {
                if (hasDirectPoliceWitness != null && hasDirectPoliceWitness())
                {
                    EnterAuthorizedPursuit(playerHandle, wantedNow, playerPed);
                    return PursuitTransition.EscalatedUnexpected;
                }

                if (trainerCompatEnabled && isTrainerStarOverride != null && isTrainerStarOverride(wantedNow))
                {
                    EnterAuthorizedPursuit(playerHandle, wantedNow, playerPed);
                    return PursuitTransition.EscalatedByTrainer;
                }

                ClearWantedImmediately(playerHandle);
            }

            return PursuitTransition.None;
        }

        public void AuthorizePursuit(int stars, Vector3 wantedCenter)
        {
            int playerHandle = Game.Player.Handle;
            int maxAllowed = Function.Call<int>(Hash.GET_MAX_WANTED_LEVEL);
            if (maxAllowed <= 0)
            {
                return;
            }

            int targetStars = Math.Max(1, Math.Min(maxAllowed, Math.Min(5, stars)));
            int finalStars = Math.Max(Game.Player.WantedLevel, targetStars);

            RestoreVanillaInternal(playerHandle);
            _hasModifiedVanillaFlags = false;
            _remoteDispatchSuppressed = false;
            State = WantedSuppressionState.AuthorizedPursuit;
            _lastPursuitWantedLevel = finalStars;
            _flashingDurationSeconds = 0f;
            PeakPursuitStars = Math.Max(PeakPursuitStars, finalStars);
            LastPursuitPosition = wantedCenter;

            Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, playerHandle, finalStars, false);
            Function.Call(Hash.SET_PLAYER_WANTED_LEVEL_NOW, playerHandle, false);
            Function.Call(Hash.SET_PLAYER_WANTED_CENTRE_POSITION, playerHandle, wantedCenter.X, wantedCenter.Y, wantedCenter.Z);
        }

        public void SuppressRemotePursuitDispatch(Vector3 pinnedLastKnownPos)
        {
            if (State != WantedSuppressionState.AuthorizedPursuit || Game.Player.WantedLevel <= 0)
            {
                return;
            }

            int playerHandle = Game.Player.Handle;
            _remoteDispatchSuppressed = true;
            LastPursuitPosition = pinnedLastKnownPos;
            Function.Call(Hash.SET_DISPATCH_COPS_FOR_PLAYER, playerHandle, false);
            Function.Call(Hash.SET_PLAYER_WANTED_CENTRE_POSITION, playerHandle, pinnedLastKnownPos.X, pinnedLastKnownPos.Y, pinnedLastKnownPos.Z);
            _hasModifiedVanillaFlags = true;
        }

        public void ResumePursuitDispatch(Vector3 livePos)
        {
            if (State != WantedSuppressionState.AuthorizedPursuit || Game.Player.WantedLevel <= 0)
            {
                return;
            }

            int playerHandle = Game.Player.Handle;
            _remoteDispatchSuppressed = false;
            LastPursuitPosition = livePos;
            RestoreVanillaInternal(playerHandle);
            _hasModifiedVanillaFlags = false;
            Function.Call(Hash.SET_PLAYER_WANTED_CENTRE_POSITION, playerHandle, livePos.X, livePos.Y, livePos.Z);
        }

        public void UpdateWantedCentre(Vector3 wantedCenter)
        {
            if (State != WantedSuppressionState.AuthorizedPursuit || Game.Player.WantedLevel <= 0)
            {
                return;
            }

            _remoteDispatchSuppressed = false;
            LastPursuitPosition = wantedCenter;
            RestoreVanillaInternal(Game.Player.Handle);
            _hasModifiedVanillaFlags = false;
            Function.Call(Hash.SET_PLAYER_WANTED_CENTRE_POSITION, Game.Player.Handle, wantedCenter.X, wantedCenter.Y, wantedCenter.Z);
        }

        public void ResetPeakStats()
        {
            PeakPursuitStars = 0;
            LastPursuitPosition = Vector3.Zero;
            _lastPursuitWantedLevel = 0;
            _flashingDurationSeconds = 0f;
        }

        public void ForceClearWanted()
        {
            int playerHandle = Game.Player.Handle;
            ClearWantedImmediately(playerHandle);
            ResetPeakStats();
            _remoteDispatchSuppressed = false;
            State = WantedSuppressionState.Suppressed;
            ApplySuppressionNatives(playerHandle);
        }

        public void RestoreVanilla()
        {
            if (_hasModifiedVanillaFlags)
            {
                RestoreVanillaInternal(Game.Player.Handle);
                _hasModifiedVanillaFlags = false;
            }
            _remoteDispatchSuppressed = false;
            _lastPursuitWantedLevel = 0;
            _flashingDurationSeconds = 0f;
            State = WantedSuppressionState.MissionPaused;
        }

        private void EnterAuthorizedPursuit(int playerHandle, int wantedStars, Ped playerPed)
        {
            State = WantedSuppressionState.AuthorizedPursuit;
            _lastPursuitWantedLevel = wantedStars;
            _flashingDurationSeconds = 0f;
            PeakPursuitStars = Math.Max(1, wantedStars);
            if (playerPed != null && playerPed.Exists())
            {
                LastPursuitPosition = playerPed.Position;
            }
            RestoreVanillaInternal(playerHandle);
            _hasModifiedVanillaFlags = false;
        }

        private void ApplySuppressionNatives(int playerHandle)
        {
            Function.Call(Hash.SET_DISPATCH_COPS_FOR_PLAYER, playerHandle, false);
            Function.Call(Hash.SET_WANTED_LEVEL_MULTIPLIER, 0.0f);
            _hasModifiedVanillaFlags = true;
        }

        private static void RestoreVanillaInternal(int playerHandle)
        {
            Function.Call(Hash.SET_DISPATCH_COPS_FOR_PLAYER, playerHandle, true);
            Function.Call(Hash.SET_WANTED_LEVEL_MULTIPLIER, 1.0f);
        }

        private static void ClearWantedImmediately(int playerHandle)
        {
            Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, playerHandle, 0, false);
            Function.Call(Hash.SET_PLAYER_WANTED_LEVEL_NOW, playerHandle, false);
        }
    }
}
