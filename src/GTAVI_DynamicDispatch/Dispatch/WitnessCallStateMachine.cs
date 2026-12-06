using System;
using GTA;
using GTA.Math;
using GTA.Native;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Detection;
using GTAVI_DynamicDispatch.Models;

namespace GTAVI_DynamicDispatch.Dispatch
{
    public enum WitnessCallState
    {
        Idle = 0,
        Reacting = 1,
        Dialing = 2
    }

    public enum WitnessUpdateOutcome
    {
        None = 0,
        Completed = 1,
        Interrupted = 2,
        Intimidated = 3
    }

    public readonly struct WitnessUpdateResult
    {
        public WitnessUpdateOutcome Outcome { get; }
        public Vector3 LastKnownPosition { get; }
        public int SeverityStars { get; }
        public bool OnSceneWithLiveLos { get; }
        public bool IsLoudCrime { get; }
        public bool WitnessSawUnmaskedPlayer { get; }

        public WitnessUpdateResult(WitnessUpdateOutcome outcome, Vector3 lastKnownPos, int severityStars, bool onSceneWithLiveLos, bool isLoudCrime, bool witnessSawUnmaskedPlayer)
        {
            Outcome = outcome;
            LastKnownPosition = lastKnownPos;
            SeverityStars = severityStars;
            OnSceneWithLiveLos = onSceneWithLiveLos;
            IsLoudCrime = isLoudCrime;
            WitnessSawUnmaskedPlayer = witnessSawUnmaskedPlayer;
        }

        public static WitnessUpdateResult None => new WitnessUpdateResult(WitnessUpdateOutcome.None, Vector3.Zero, 0, false, false, false);
    }

    public sealed class WitnessCallStateMachine
    {
        private const string PrimaryAnimDict = "cellphone@";
        private const string PrimaryAnimName = "cellphone_call_listen_base";
        private const string InCarAnimDict = "cellphone@in_car@ds";
        private const string InCarAnimName = "cellphone_call_listen_base";
        private const string FallbackAnimDict = "amb@world_human_stand_mobile@male@text@base";
        private const string FallbackAnimName = "base";

        private readonly ModConfig _config;
        private readonly Random _rng = new Random();

        public WitnessCallState State { get; private set; } = WitnessCallState.Idle;
        public Ped ActiveWitness { get; private set; }
        public int CrimeSeverity { get; private set; }
        public bool IsLoudCrime { get; private set; }
        public bool WitnessSawUnmaskedPlayer { get; private set; }
        public Vector3 LastKnownPlayerPos { get; private set; }
        public bool WitnessHasCurrentLos { get; private set; }
        public float CallElapsedSeconds { get; private set; }
        public float CallDurationSeconds => _config.CallDurationSeconds;
        public float IntimidateProgress { get; private set; }
        public int HandoffCooldownUntilMs { get; private set; }

        public float CallProgressNormalized
        {
            get
            {
                if (_config.CallDurationSeconds <= 0.01f) return 1f;
                float p = CallElapsedSeconds / _config.CallDurationSeconds;
                return p < 0f ? 0f : (p > 1f ? 1f : p);
            }
        }

        public bool IsActive => State != WitnessCallState.Idle;
        public bool IsInHandoffCooldown => Game.GameTime < HandoffCooldownUntilMs;

        private Prop _phoneProp;
        private float _reactElapsedSeconds;
        private float _reactTargetSeconds;
        private float _animRetryTimer;
        private bool _phoneAttached;
        private bool _animStarted;
        private bool _coverFallbackIssued;
        private bool _isInCover;
        private bool _isRunningWhileDialing;
        private float _runningMoveRate = 0.85f;
        private bool _isVehicleCaller;
        private Vehicle _callerVehicle;
        private float _lastCallerVehSpeed;
        private int _lastCallerVehHealth;

        public WitnessCallStateMachine(ModConfig config)
        {
            _config = config;
        }

        public void StartCall(Ped witness, CrimeEvent crime, Ped playerPed)
        {
            Cleanup();

            if (witness == null || !witness.Exists() || crime == null || playerPed == null || !playerPed.Exists())
            {
                return;
            }

            ActiveWitness = witness;
            CrimeSeverity = crime.SeverityStars;
            IsLoudCrime = crime.IsLoud;
            WitnessSawUnmaskedPlayer = !PlayerProfileTracker.IsPlayerMasked(playerPed);
            LastKnownPlayerPos = playerPed.Position;
            WitnessHasCurrentLos = true;
            CallElapsedSeconds = 0f;
            IntimidateProgress = 0f;
            _reactElapsedSeconds = 0f;
            _animRetryTimer = 0f;
            _phoneAttached = false;
            _animStarted = false;
            _coverFallbackIssued = false;
            _isInCover = false;
            _isRunningWhileDialing = false;
            _runningMoveRate = crime.IsViolent
                ? _config.RunningCallerMoveRate
                : Math.Max(0.65f, _config.RunningCallerMoveRate - 0.08f);

            _isVehicleCaller = witness.IsInVehicle() && witness.CurrentVehicle != null && witness.CurrentVehicle.Exists();
            _callerVehicle = _isVehicleCaller ? witness.CurrentVehicle : null;
            _lastCallerVehSpeed = _isVehicleCaller ? _callerVehicle.Speed : 0f;
            _lastCallerVehHealth = _isVehicleCaller ? _callerVehicle.Health : 0;

            Function.Call(Hash.CLEAR_ENTITY_LAST_DAMAGE_ENTITY, ActiveWitness.Handle);
            ActiveWitness.IsPersistent = true;
            ActiveWitness.BlockPermanentEvents = true;

            // Pre-request assets non-blockingly
            RequestPhoneAssets();

            if (_isVehicleCaller)
            {
                // Keep vehicle occupant inside their car driving smoothly while dialing 911
                ActiveWitness.AlwaysKeepTask = false;
                EnterDialingPhase(playerPed);
            }
            else
            {
                ActiveWitness.AlwaysKeepTask = true;
                ActiveWitness.Task.ClearAll();

                // Natural mix: some violent-crime witnesses duck into nearby cover, while most start dialing on the run immediately
                if (crime.IsViolent && _config.ViolentStepBackSeconds > 0.05f && _rng.NextDouble() < 0.45)
                {
                    State = WitnessCallState.Reacting;
                    _reactTargetSeconds = Math.Min(_config.ViolentStepBackSeconds, 2.2f);

                    Function.Call(Hash.SET_PED_CAN_COWER_IN_COVER, ActiveWitness.Handle, true);
                    Function.Call(
                        Hash.TASK_SEEK_COVER_FROM_PED,
                        ActiveWitness.Handle,
                        playerPed.Handle,
                        (int)(_reactTargetSeconds * 1000f) + 1500,
                        false);
                }
                else
                {
                    EnterDialingPhase(playerPed);
                }
            }

            PlayAudioCue("Highlight_Move", "DLC_HEIST_PLANNING_BOARD_SOUNDS");
        }

        public void UpgradeCrime(CrimeEvent crime)
        {
            if (crime == null || !IsActive)
            {
                return;
            }

            if (crime.SeverityStars > CrimeSeverity)
            {
                CrimeSeverity = crime.SeverityStars;
            }
        }

        public WitnessUpdateResult Update(float dt, Ped playerPed, WitnessScanner scanner)
        {
            if (!IsActive)
            {
                return WitnessUpdateResult.None;
            }

            if (ActiveWitness == null || !ActiveWitness.Exists() || playerPed == null || !playerPed.Exists())
            {
                Cleanup();
                return WitnessUpdateResult.None;
            }

            // Physical interruption check (death, ragdoll, stun, injury, direct hit, or vehicle ram/damage)
            bool damagedByPlayer = Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, ActiveWitness.Handle, playerPed.Handle, true);
            bool vehicleInterrupted = false;
            if (_isVehicleCaller)
            {
                if (_callerVehicle == null || !_callerVehicle.Exists() || _callerVehicle.IsDead || !ActiveWitness.IsInVehicle())
                {
                    vehicleInterrupted = true;
                }
                else
                {
                    bool vehDamagedByPlayer = Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, _callerVehicle.Handle, playerPed.Handle, true);
                    Vehicle playerVeh = playerPed.IsInVehicle() ? playerPed.CurrentVehicle : playerPed.LastVehicle;
                    bool vehDamagedByPlayerVeh = playerVeh != null && playerVeh.Exists() &&
                        Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, _callerVehicle.Handle, playerVeh.Handle, true);

                    float vehSpeed = _callerVehicle.Speed;
                    int vehHealth = _callerVehicle.Health;
                    bool hardRam = (_lastCallerVehSpeed - vehSpeed >= 8.0f) &&
                                   playerVeh != null && playerVeh.Exists() &&
                                   playerVeh.Position.DistanceToSquared(_callerVehicle.Position) <= 10.0f * 10.0f;
                    bool heavyDamage = vehHealth < _lastCallerVehHealth - 40;

                    _lastCallerVehSpeed = vehSpeed;
                    _lastCallerVehHealth = vehHealth;

                    if (vehDamagedByPlayer || vehDamagedByPlayerVeh || hardRam || heavyDamage)
                    {
                        vehicleInterrupted = true;
                        Function.Call(Hash.CLEAR_ENTITY_LAST_DAMAGE_ENTITY, _callerVehicle.Handle);
                    }
                }
            }

            if (ActiveWitness.IsDead || ActiveWitness.IsInjured || ActiveWitness.IsRagdoll || ActiveWitness.IsBeingStunned || damagedByPlayer || vehicleInterrupted)
            {
                if (damagedByPlayer)
                {
                    Function.Call(Hash.CLEAR_ENTITY_LAST_DAMAGE_ENTITY, ActiveWitness.Handle);
                }

                bool wasLoud = IsLoudCrime;
                bool sawUnmasked = WitnessSawUnmaskedPlayer;
                scanner.MarkWitnessSilenced(ActiveWitness, _config.IntimidatedCooldownSeconds);
                DropPhoneAndReleasePed(fleeFrom: null);
                HandoffCooldownUntilMs = Game.GameTime + (int)(_config.HandoffCooldownSeconds * 1000f);
                PlayAudioCue("CANCEL", "HUD_FRONTEND_DEFAULT_SOUNDSET");
                return new WitnessUpdateResult(WitnessUpdateOutcome.Interrupted, LastKnownPlayerPos, CrimeSeverity, false, wasLoud, sawUnmasked);
            }

            // Update LOS and freeze LastKnownPlayerPos if player breaks line-of-sight
            WitnessHasCurrentLos = WitnessScanner.HasClearLos(ActiveWitness, playerPed);
            if (WitnessHasCurrentLos)
            {
                LastKnownPlayerPos = playerPed.Position;
                if (!PlayerProfileTracker.IsPlayerMasked(playerPed))
                {
                    WitnessSawUnmaskedPlayer = true;
                }
            }

            // Check player intimidation (aiming a weapon at the witness within range)
            if (IsPlayerIntimidatingWitness(playerPed))
            {
                IntimidateProgress += dt / Math.Max(0.1f, _config.IntimidateHoldSeconds);
                if (IntimidateProgress >= 1.0f)
                {
                    IntimidateProgress = 1.0f;
                    bool wasLoud = IsLoudCrime;
                    bool sawUnmasked = WitnessSawUnmaskedPlayer;
                    scanner.MarkWitnessSilenced(ActiveWitness, _config.IntimidatedCooldownSeconds);
                    DropPhoneAndReleasePed(fleeFrom: playerPed);
                    HandoffCooldownUntilMs = Game.GameTime + (int)(_config.HandoffCooldownSeconds * 1000f);
                    PlayAudioCue("CANCEL", "HUD_FRONTEND_DEFAULT_SOUNDSET");
                    return new WitnessUpdateResult(WitnessUpdateOutcome.Intimidated, LastKnownPlayerPos, CrimeSeverity, false, wasLoud, sawUnmasked);
                }
            }
            else if (IntimidateProgress > 0f)
            {
                IntimidateProgress = Math.Max(0f, IntimidateProgress - dt * 1.5f);
            }

            if (State == WitnessCallState.Reacting)
            {
                _reactElapsedSeconds += dt;
                _isInCover = Function.Call<bool>(Hash.IS_PED_IN_COVER, ActiveWitness.Handle, false);

                if (!_isInCover && !_coverFallbackIssued && _reactElapsedSeconds >= 0.7f && ActiveWitness.Velocity.LengthSquared() < 0.25f)
                {
                    Vector3 away = ActiveWitness.Position - playerPed.Position;
                    if (away.LengthSquared() < 0.01f)
                    {
                        away = -ActiveWitness.ForwardVector;
                    }
                    else
                    {
                        away.Normalize();
                    }

                    Vector3 probe = ActiveWitness.Position + away * 12.0f;
                    var outSafePos = new OutputArgument();
                    bool foundSafe = Function.Call<bool>(
                        Hash.GET_SAFE_COORD_FOR_PED,
                        probe.X,
                        probe.Y,
                        probe.Z,
                        true,
                        outSafePos,
                        16);

                    Vector3 escapeTarget = foundSafe ? outSafePos.GetResult<Vector3>() : probe;
                    ActiveWitness.Task.RunTo(escapeTarget, false, 3500);
                    _coverFallbackIssued = true;
                }

                bool tuckedOutOfSight = _reactElapsedSeconds >= 1.0f && !WitnessHasCurrentLos;
                if (_isInCover || tuckedOutOfSight || _reactElapsedSeconds >= _reactTargetSeconds)
                {
                    EnterDialingPhase(playerPed);
                }
                return WitnessUpdateResult.None;
            }

            // State == Dialing
            if (_isRunningWhileDialing && !ActiveWitness.IsDead)
            {
                float moveRate = IntimidateProgress > 0.05f ? 0.35f : _runningMoveRate;
                Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, ActiveWitness.Handle, moveRate);
            }

            EnsurePhoneAttached();
            EnsureDialingAnimation(dt);

            CallElapsedSeconds += dt;
            if (CallElapsedSeconds >= _config.CallDurationSeconds)
            {
                Vector3 reportedPos = LastKnownPlayerPos;
                int severity = CrimeSeverity;
                bool wasLoud = IsLoudCrime;
                bool sawUnmasked = WitnessSawUnmaskedPlayer;
                bool onScene = WitnessHasCurrentLos &&
                               ActiveWitness.Position.DistanceTo(playerPed.Position) <= _config.OnSceneInstantPursuitRadius;

                FinishCallAndReleasePed(playerPed);
                PlayAudioCue("CONFIRM_BEEP", "HUD_MINI_GAME_SOUNDSET");
                return new WitnessUpdateResult(WitnessUpdateOutcome.Completed, reportedPos, severity, onScene, wasLoud, sawUnmasked);
            }

            return WitnessUpdateResult.None;
        }

        public void Cleanup()
        {
            DeletePhoneProp();

            if (ActiveWitness != null && ActiveWitness.Exists())
            {
                ActiveWitness.BlockPermanentEvents = false;
                ActiveWitness.AlwaysKeepTask = false;
                if (!ActiveWitness.IsDead)
                {
                    Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, ActiveWitness.Handle, 1.0f);
                    ActiveWitness.Task.ClearSecondary();
                }
                ActiveWitness.MarkAsNoLongerNeeded();
            }

            ActiveWitness = null;
            State = WitnessCallState.Idle;
            CrimeSeverity = 0;
            IsLoudCrime = false;
            CallElapsedSeconds = 0f;
            IntimidateProgress = 0f;
            _reactElapsedSeconds = 0f;
            _phoneAttached = false;
            _animStarted = false;
            _coverFallbackIssued = false;
            _isInCover = false;
            _isRunningWhileDialing = false;
            _isVehicleCaller = false;
            _callerVehicle = null;
        }

        private void EnterDialingPhase(Ped playerPed)
        {
            State = WitnessCallState.Dialing;
            if (ActiveWitness != null && ActiveWitness.Exists() && !ActiveWitness.IsDead)
            {
                if (_isVehicleCaller)
                {
                    // Vehicle occupant keeps driving while dialing on phone
                    _isRunningWhileDialing = false;
                }
                else
                {
                    _isInCover = Function.Call<bool>(Hash.IS_PED_IN_COVER, ActiveWitness.Handle, false);
                    if (_isInCover)
                    {
                        _isRunningWhileDialing = false;
                        // Stay crouched behind cover while dialing 911
                        Function.Call(Hash.TASK_STAY_IN_COVER, ActiveWitness.Handle);
                    }
                    else if (playerPed != null && playerPed.Exists())
                    {
                        _isRunningWhileDialing = true;
                        // Smart flee navigates streets & obstacles while upper-body phone animation plays
                        Function.Call(Hash.TASK_SMART_FLEE_PED, ActiveWitness.Handle, playerPed.Handle, 140.0f, -1, false, false);
                        Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, ActiveWitness.Handle, _runningMoveRate);
                    }
                    else
                    {
                        _isRunningWhileDialing = false;
                        ActiveWitness.Task.ClearAll();
                    }
                }
            }
            EnsurePhoneAttached();
            EnsureDialingAnimation(0.5f);
        }

        private bool IsPlayerIntimidatingWitness(Ped playerPed)
        {
            if (ActiveWitness == null || !ActiveWitness.Exists() || playerPed.IsInVehicle())
            {
                return false;
            }

            if (_isVehicleCaller && (_callerVehicle == null || !_callerVehicle.Exists() || _callerVehicle.Speed >= 4.0f))
            {
                // Cannot intimidate a fast-moving driver on foot
                return false;
            }

            Weapon weapon = playerPed.Weapons.Current;
            if (weapon == null || weapon.Hash == WeaponHash.Unarmed || weapon.Hash == WeaponHash.Parachute)
            {
                return false;
            }

            if (ActiveWitness.Position.DistanceToSquared(playerPed.Position) > _config.IntimidateDistance * _config.IntimidateDistance)
            {
                return false;
            }

            return Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, ActiveWitness.Handle);
        }

        private void RequestPhoneAssets()
        {
            Model primaryPhone = new Model("prop_npc_phone");
            if (primaryPhone.IsValid)
            {
                primaryPhone.Request();
            }

            if (_isVehicleCaller)
            {
                Function.Call(Hash.REQUEST_ANIM_DICT, InCarAnimDict);
            }
            Function.Call(Hash.REQUEST_ANIM_DICT, PrimaryAnimDict);
            Function.Call(Hash.REQUEST_ANIM_DICT, FallbackAnimDict);
        }

        private void EnsurePhoneAttached()
        {
            if (_phoneAttached || ActiveWitness == null || !ActiveWitness.Exists() || ActiveWitness.IsDead)
            {
                return;
            }

            Model phoneModel = new Model("prop_npc_phone");
            if (!phoneModel.IsLoaded)
            {
                phoneModel.Request();
                if (!phoneModel.IsLoaded)
                {
                    Model altModel = new Model("prop_phone_ing");
                    if (altModel.IsValid && !altModel.IsLoaded)
                    {
                        altModel.Request();
                    }
                    if (altModel.IsLoaded)
                    {
                        phoneModel = altModel;
                    }
                    else
                    {
                        return;
                    }
                }
            }

            _phoneProp = World.CreateProp(phoneModel, ActiveWitness.Position, false, false);
            phoneModel.MarkAsNoLongerNeeded();

            if (_phoneProp == null || !_phoneProp.Exists())
            {
                return;
            }

            int boneIndex = Function.Call<int>(Hash.GET_PED_BONE_INDEX, ActiveWitness.Handle, (int)Bone.PHRightHand);
            Function.Call(
                Hash.ATTACH_ENTITY_TO_ENTITY,
                _phoneProp.Handle,
                ActiveWitness.Handle,
                boneIndex,
                0.0f, 0.0f, 0.0f,
                0.0f, 0.0f, 0.0f,
                true, true, false, false, 2, true);

            _phoneAttached = true;
        }

        private void EnsureDialingAnimation(float dt)
        {
            if (ActiveWitness == null || !ActiveWitness.Exists() || ActiveWitness.IsDead)
            {
                return;
            }

            _animRetryTimer -= dt;
            if (_animStarted && _animRetryTimer > 0f)
            {
                return;
            }
            _animRetryTimer = 0.25f;

            string dict = _isVehicleCaller ? InCarAnimDict : PrimaryAnimDict;
            string anim = _isVehicleCaller ? InCarAnimName : PrimaryAnimName;
            if (!Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, dict))
            {
                Function.Call(Hash.REQUEST_ANIM_DICT, dict);
                if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, PrimaryAnimDict))
                {
                    dict = PrimaryAnimDict;
                    anim = PrimaryAnimName;
                }
                else if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, FallbackAnimDict))
                {
                    dict = FallbackAnimDict;
                    anim = FallbackAnimName;
                }
                else
                {
                    Function.Call(Hash.REQUEST_ANIM_DICT, PrimaryAnimDict);
                    Function.Call(Hash.REQUEST_ANIM_DICT, FallbackAnimDict);
                    return;
                }
            }

            bool playing = Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, ActiveWitness.Handle, dict, anim, 3);
            if (!playing)
            {
                ActiveWitness.Task.PlayAnimation(
                    dict,
                    anim,
                    4.0f,
                    -4.0f,
                    -1,
                    AnimationFlags.Loop | AnimationFlags.UpperBodyOnly | AnimationFlags.Secondary,
                    0.0f);
                _animStarted = true;
            }
        }

        private void DropPhoneAndReleasePed(Ped fleeFrom)
        {
            if (_phoneProp != null && _phoneProp.Exists())
            {
                _phoneProp.Detach();
                _phoneProp.MarkAsNoLongerNeeded();
                _phoneProp = null;
            }

            if (ActiveWitness != null && ActiveWitness.Exists())
            {
                ActiveWitness.BlockPermanentEvents = false;
                ActiveWitness.AlwaysKeepTask = false;

                if (!ActiveWitness.IsDead)
                {
                    Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, ActiveWitness.Handle, 1.0f);
                    if (_isVehicleCaller && ActiveWitness.IsInVehicle())
                    {
                        ActiveWitness.Task.ClearSecondary();
                    }
                    else
                    {
                        ActiveWitness.Task.ClearAll();
                        if (fleeFrom != null && fleeFrom.Exists())
                        {
                            using (var seq = new TaskSequence())
                            {
                                seq.AddTask.HandsUp(2500);
                                seq.AddTask.ReactAndFlee(fleeFrom);
                                seq.Close();
                                ActiveWitness.Task.PerformSequence(seq);
                            }
                        }
                    }
                }
                ActiveWitness.MarkAsNoLongerNeeded();
            }

            ActiveWitness = null;
            State = WitnessCallState.Idle;
            CrimeSeverity = 0;
            IsLoudCrime = false;
            CallElapsedSeconds = 0f;
            IntimidateProgress = 0f;
            _phoneAttached = false;
            _animStarted = false;
            _isRunningWhileDialing = false;
            _isVehicleCaller = false;
            _callerVehicle = null;
        }

        private void FinishCallAndReleasePed(Ped playerPed)
        {
            DeletePhoneProp();

            if (ActiveWitness != null && ActiveWitness.Exists())
            {
                ActiveWitness.BlockPermanentEvents = false;
                ActiveWitness.AlwaysKeepTask = false;

                if (!ActiveWitness.IsDead)
                {
                    Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, ActiveWitness.Handle, 1.0f);
                    if (_isVehicleCaller && ActiveWitness.IsInVehicle())
                    {
                        ActiveWitness.Task.ClearSecondary();
                    }
                    else
                    {
                        ActiveWitness.Task.ClearAll();
                        if (playerPed != null && playerPed.Exists())
                        {
                            ActiveWitness.Task.FleeFrom(playerPed, 15000);
                        }
                        else
                        {
                            ActiveWitness.Task.WanderAround();
                        }
                    }
                }
                ActiveWitness.MarkAsNoLongerNeeded();
            }

            ActiveWitness = null;
            State = WitnessCallState.Idle;
            CrimeSeverity = 0;
            IsLoudCrime = false;
            CallElapsedSeconds = 0f;
            IntimidateProgress = 0f;
            _phoneAttached = false;
            _animStarted = false;
            _isRunningWhileDialing = false;
            _isVehicleCaller = false;
            _callerVehicle = null;
        }

        private void DeletePhoneProp()
        {
            if (_phoneProp != null)
            {
                if (_phoneProp.Exists())
                {
                    _phoneProp.Detach();
                    _phoneProp.Delete();
                }
                _phoneProp = null;
            }
        }

        private void PlayAudioCue(string soundName, string soundSet)
        {
            if (!_config.EnableAudioCues)
            {
                return;
            }

            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, soundName, soundSet, true);
        }
    }
}
