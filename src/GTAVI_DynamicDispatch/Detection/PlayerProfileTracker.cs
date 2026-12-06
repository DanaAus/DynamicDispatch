using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GTAVI_DynamicDispatch.Models;

namespace GTAVI_DynamicDispatch.Detection
{
    public readonly struct AppearanceSnapshot
    {
        public int MaskDrawable { get; }
        public int MaskTexture { get; }
        public int HairDrawable { get; }
        public int TorsoDrawable { get; }
        public int LegsDrawable { get; }
        public int LegsTexture { get; }
        public int UndershirtDrawable { get; }
        public int TopsDrawable { get; }
        public int TopsTexture { get; }
        public int HatProp { get; }
        public int GlassesProp { get; }

        public bool IsWearingMask => MaskDrawable > 0;

        public AppearanceSnapshot(
            int maskDrawable,
            int maskTexture,
            int hairDrawable,
            int torsoDrawable,
            int legsDrawable,
            int legsTexture,
            int undershirtDrawable,
            int topsDrawable,
            int topsTexture,
            int hatProp,
            int glassesProp)
        {
            MaskDrawable = maskDrawable;
            MaskTexture = maskTexture;
            HairDrawable = hairDrawable;
            TorsoDrawable = torsoDrawable;
            LegsDrawable = legsDrawable;
            LegsTexture = legsTexture;
            UndershirtDrawable = undershirtDrawable;
            TopsDrawable = topsDrawable;
            TopsTexture = topsTexture;
            HatProp = hatProp;
            GlassesProp = glassesProp;
        }
    }

    public sealed class HotVehicleRecord
    {
        public int VehicleHandle { get; }
        public int ModelHash { get; }
        public string PlateText { get; }
        public VehicleColor PrimaryColor { get; }
        public VehicleColor SecondaryColor { get; }
        public bool IsCustomPrimary { get; }
        public bool IsCustomSecondary { get; }
        public int CustomPrimaryArgb { get; }
        public int CustomSecondaryArgb { get; }
        public int FlaggedAtMs { get; set; }

        public HotVehicleRecord(Vehicle vehicle)
        {
            VehicleHandle = vehicle.Handle;
            ModelHash = vehicle.Model.Hash;
            PlateText = (vehicle.Mods.LicensePlate ?? string.Empty).Trim().ToUpperInvariant();
            PrimaryColor = vehicle.Mods.PrimaryColor;
            SecondaryColor = vehicle.Mods.SecondaryColor;
            IsCustomPrimary = vehicle.Mods.IsPrimaryColorCustom;
            IsCustomSecondary = vehicle.Mods.IsSecondaryColorCustom;
            CustomPrimaryArgb = IsCustomPrimary ? vehicle.Mods.CustomPrimaryColor.ToArgb() : 0;
            CustomSecondaryArgb = IsCustomSecondary ? vehicle.Mods.CustomSecondaryColor.ToArgb() : 0;
            FlaggedAtMs = Game.GameTime;
        }

        public bool MatchesPlateAndModel(Vehicle veh)
        {
            if (veh == null || !veh.Exists()) return false;
            if (veh.Model.Hash != ModelHash) return false;
            string currentPlate = (veh.Mods.LicensePlate ?? string.Empty).Trim().ToUpperInvariant();
            return string.Equals(PlateText, currentPlate, StringComparison.Ordinal) &&
                   (veh.Handle == VehicleHandle || !string.IsNullOrEmpty(PlateText));
        }

        public bool HasBeenRepainted(Vehicle veh)
        {
            if (veh == null || !veh.Exists()) return false;
            if (veh.Mods.PrimaryColor != PrimaryColor) return true;
            if (veh.Mods.SecondaryColor != SecondaryColor) return true;
            if (veh.Mods.IsPrimaryColorCustom != IsCustomPrimary) return true;
            if (veh.Mods.IsSecondaryColorCustom != IsCustomSecondary) return true;
            if (IsCustomPrimary && veh.Mods.CustomPrimaryColor.ToArgb() != CustomPrimaryArgb) return true;
            if (IsCustomSecondary && veh.Mods.CustomSecondaryColor.ToArgb() != CustomSecondaryArgb) return true;
            return false;
        }
    }

    public sealed class PlayerProfileTracker
    {
        private readonly List<HotVehicleRecord> _hotVehicles = new List<HotVehicleRecord>();

        private bool _hasRecordedFace;
        private bool _hasRecordedHair;
        private int _recordedHairDrawable;

        private bool _hasRecordedOutfit;
        private int _recordedTopsDrawable;
        private int _recordedTopsTexture;
        private int _recordedTorsoDrawable;
        private int _recordedLegsDrawable;
        private int _recordedLegsTexture;
        private int _recordedUndershirtDrawable;

        private bool _hasRecordedMask;
        private int _recordedMaskDrawable;

        public bool HasKnownAppearance => _hasRecordedFace || _hasRecordedHair || _hasRecordedOutfit || _hasRecordedMask;
        public bool HasAnyHotVehicle => _hotVehicles.Count > 0;

        public static AppearanceSnapshot CaptureAppearance(Ped ped)
        {
            if (ped == null || !ped.Exists())
            {
                return default;
            }

            int h = ped.Handle;
            return new AppearanceSnapshot(
                maskDrawable: Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, h, 1),
                maskTexture: Function.Call<int>(Hash.GET_PED_TEXTURE_VARIATION, h, 1),
                hairDrawable: Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, h, 2),
                torsoDrawable: Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, h, 3),
                legsDrawable: Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, h, 4),
                legsTexture: Function.Call<int>(Hash.GET_PED_TEXTURE_VARIATION, h, 4),
                undershirtDrawable: Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, h, 8),
                topsDrawable: Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, h, 11),
                topsTexture: Function.Call<int>(Hash.GET_PED_TEXTURE_VARIATION, h, 11),
                hatProp: Function.Call<int>(Hash.GET_PED_PROP_INDEX, h, 0),
                glassesProp: Function.Call<int>(Hash.GET_PED_PROP_INDEX, h, 1));
        }

        public static bool IsPlayerMasked(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            return Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, ped.Handle, 1) > 0;
        }

        public void RecordKnownAppearance(Ped playerPed, bool includeVehicle = false)
        {
            if (playerPed == null || !playerPed.Exists()) return;

            AppearanceSnapshot cur = CaptureAppearance(playerPed);

            _hasRecordedOutfit = true;
            _recordedTopsDrawable = cur.TopsDrawable;
            _recordedTopsTexture = cur.TopsTexture;
            _recordedTorsoDrawable = cur.TorsoDrawable;
            _recordedLegsDrawable = cur.LegsDrawable;
            _recordedLegsTexture = cur.LegsTexture;
            _recordedUndershirtDrawable = cur.UndershirtDrawable;

            if (cur.IsWearingMask)
            {
                _hasRecordedMask = true;
                _recordedMaskDrawable = cur.MaskDrawable;
            }
            else
            {
                _hasRecordedFace = true;
                _hasRecordedHair = true;
                _recordedHairDrawable = cur.HairDrawable;
            }

            if (includeVehicle)
            {
                FlagCurrentVehicleHot(playerPed);
            }
        }

        public PoliceEvidenceFlags EvaluateActiveMatchingTraces(Ped playerPed, out bool inHotVehicle)
        {
            inHotVehicle = IsCurrentVehicleHot(playerPed, out _);
            if (playerPed == null || !playerPed.Exists())
            {
                return PoliceEvidenceFlags.None;
            }

            AppearanceSnapshot cur = CaptureAppearance(playerPed);
            PoliceEvidenceFlags active = PoliceEvidenceFlags.None;

            // 1. Face (putting on a mask hides face while keeping Face recorded if unmasked later)
            if (_hasRecordedFace && !cur.IsWearingMask)
            {
                active |= PoliceEvidenceFlags.Face;
            }

            // 2. Haircut (changing haircut clears Haircut trace permanently; wearing a mask conceals hair)
            if (_hasRecordedHair)
            {
                if (cur.HairDrawable != _recordedHairDrawable)
                {
                    _hasRecordedHair = false;
                }
                else if (!cur.IsWearingMask)
                {
                    active |= PoliceEvidenceFlags.Haircut;
                }
            }

            // 3. Outfit (changing clothes clears Outfit trace only; Face & Haircut stay!)
            if (_hasRecordedOutfit)
            {
                bool outfitSame =
                    cur.TopsDrawable == _recordedTopsDrawable &&
                    cur.TopsTexture == _recordedTopsTexture &&
                    cur.TorsoDrawable == _recordedTorsoDrawable &&
                    cur.LegsDrawable == _recordedLegsDrawable &&
                    cur.LegsTexture == _recordedLegsTexture &&
                    cur.UndershirtDrawable == _recordedUndershirtDrawable;

                if (!outfitSame)
                {
                    _hasRecordedOutfit = false;
                }
                else
                {
                    active |= PoliceEvidenceFlags.Outfit;
                }
            }

            // 4. Mask (taking off or swapping mask clears Mask trace permanently)
            if (_hasRecordedMask)
            {
                if (!cur.IsWearingMask || cur.MaskDrawable != _recordedMaskDrawable)
                {
                    _hasRecordedMask = false;
                }
                else
                {
                    active |= PoliceEvidenceFlags.Mask;
                }
            }

            // 5. Hot Vehicle (switching vehicles or repainting clears Vehicle trace)
            if (inHotVehicle)
            {
                active |= PoliceEvidenceFlags.Vehicle;
            }

            return active;
        }

        public static int CountFlags(PoliceEvidenceFlags flags)
        {
            int count = 0;
            if ((flags & PoliceEvidenceFlags.Face) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Haircut) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Outfit) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Mask) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Vehicle) != 0) count++;
            return count;
        }

        public static int CountVisualFlags(PoliceEvidenceFlags flags)
        {
            int count = 0;
            if ((flags & PoliceEvidenceFlags.Face) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Haircut) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Outfit) != 0) count++;
            if ((flags & PoliceEvidenceFlags.Mask) != 0) count++;
            return count;
        }

        public bool FlagCurrentVehicleHot(Ped playerPed)
        {
            if (playerPed == null || !playerPed.Exists() || !playerPed.IsInVehicle())
            {
                return false;
            }

            Vehicle veh = playerPed.CurrentVehicle;
            if (veh == null || !veh.Exists())
            {
                return false;
            }

            for (int i = 0; i < _hotVehicles.Count; i++)
            {
                if (_hotVehicles[i].MatchesPlateAndModel(veh))
                {
                    if (_hotVehicles[i].HasBeenRepainted(veh))
                    {
                        _hotVehicles[i] = new HotVehicleRecord(veh);
                    }
                    else
                    {
                        _hotVehicles[i].FlaggedAtMs = Game.GameTime;
                    }
                    return true;
                }
            }

            if (_hotVehicles.Count >= 12)
            {
                _hotVehicles.RemoveAt(0);
            }
            _hotVehicles.Add(new HotVehicleRecord(veh));
            return true;
        }

        public bool IsCurrentVehicleHot(Ped playerPed, out HotVehicleRecord matchedRecord)
        {
            matchedRecord = null;
            if (playerPed == null || !playerPed.Exists() || !playerPed.IsInVehicle())
            {
                return false;
            }

            Vehicle veh = playerPed.CurrentVehicle;
            if (veh == null || !veh.Exists())
            {
                return false;
            }

            for (int i = _hotVehicles.Count - 1; i >= 0; i--)
            {
                HotVehicleRecord record = _hotVehicles[i];
                if (!record.MatchesPlateAndModel(veh))
                {
                    continue;
                }

                // Repainting at LS Customs clears the hot vehicle match!
                if (record.HasBeenRepainted(veh))
                {
                    _hotVehicles.RemoveAt(i);
                    return false;
                }

                matchedRecord = record;
                return true;
            }

            return false;
        }

        public void ClearAll()
        {
            _hasRecordedFace = false;
            _hasRecordedHair = false;
            _recordedHairDrawable = 0;
            _hasRecordedOutfit = false;
            _recordedTopsDrawable = 0;
            _recordedTopsTexture = 0;
            _recordedTorsoDrawable = 0;
            _recordedLegsDrawable = 0;
            _recordedLegsTexture = 0;
            _recordedUndershirtDrawable = 0;
            _hasRecordedMask = false;
            _recordedMaskDrawable = 0;
            _hotVehicles.Clear();
        }
    }
}
