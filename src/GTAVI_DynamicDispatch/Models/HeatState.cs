using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;

namespace GTAVI_DynamicDispatch.Models
{
    public enum IdentificationStatus
    {
        Unknown = 0,   // Outlined stars: searching without active matching traces
        Confirmed = 1  // Active traces recorded on suspect
    }

    [Flags]
    public enum PoliceEvidenceFlags
    {
        None = 0,
        Face = 1 << 0,
        Haircut = 1 << 1,
        Outfit = 1 << 2,
        Mask = 1 << 3,
        Vehicle = 1 << 4
    }

    public sealed class HeatZone
    {
        public Vector3 Center { get; set; }
        public float Radius { get; set; }
        public int Stars { get; set; }
        public Blip ZoneBlip { get; set; }
        public Blip CenterBlip { get; set; }

        public void DeleteBlips()
        {
            if (ZoneBlip != null)
            {
                if (ZoneBlip.Exists()) ZoneBlip.Delete();
                ZoneBlip = null;
            }

            if (CenterBlip != null)
            {
                if (CenterBlip.Exists()) CenterBlip.Delete();
                CenterBlip = null;
            }
        }
    }

    public sealed class HeatState
    {
        public bool IsActive { get; set; }
        public int HeatStars { get; set; }
        public bool IsMapWideLockdown => IsActive && HeatStars >= 5;
        public IdentificationStatus IdStatus { get; set; } = IdentificationStatus.Unknown;
        public PoliceEvidenceFlags ActiveMatchingTraces { get; set; } = PoliceEvidenceFlags.None;
        public int ActiveMatchingTraceCount { get; set; }
        public bool HasVisualTraceMatch => (ActiveMatchingTraces & (PoliceEvidenceFlags.Face | PoliceEvidenceFlags.Haircut | PoliceEvidenceFlags.Outfit | PoliceEvidenceFlags.Mask)) != 0;
        public bool PlayerExposedInPublic { get; set; }

        public float RemainingSeconds { get; set; }
        public float InitialDurationSeconds { get; set; }
        public bool IsCoolingPausedByCrowd { get; set; }
        public bool IsDisguisedDecayBoost { get; set; }
        public bool CopsNearbyOrSurrounding { get; set; }
        public bool PlayerInsideAnyZone { get; set; }

        public List<HeatZone> Zones { get; } = new List<HeatZone>();
        public List<CrimeSceneRecord> CrimeScenes { get; } = new List<CrimeSceneRecord>();

        public void Reset()
        {
            IsActive = false;
            HeatStars = 0;
            IdStatus = IdentificationStatus.Unknown;
            ActiveMatchingTraces = PoliceEvidenceFlags.None;
            ActiveMatchingTraceCount = 0;
            PlayerExposedInPublic = false;
            RemainingSeconds = 0f;
            InitialDurationSeconds = 0f;
            IsCoolingPausedByCrowd = false;
            IsDisguisedDecayBoost = false;
            CopsNearbyOrSurrounding = false;
            PlayerInsideAnyZone = false;

            for (int i = 0; i < Zones.Count; i++)
            {
                Zones[i].DeleteBlips();
            }
            Zones.Clear();
            CrimeScenes.Clear();
        }
    }
}
