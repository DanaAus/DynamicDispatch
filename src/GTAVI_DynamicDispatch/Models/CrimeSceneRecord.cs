using System;
using GTA.Math;
using GTAVI_DynamicDispatch.Config;

namespace GTAVI_DynamicDispatch.Models
{
    public sealed class CrimeSceneRecord
    {
        public Vector3 Position { get; }
        public int CreatedAtMs { get; }
        public int SeverityStars { get; set; }
        public bool PlayerWasMasked { get; set; }
        public bool HasBodiesOrCasings { get; set; }
        public bool HasVehicleTrace { get; set; }
        public int WitnessCount { get; set; }
        public bool RecordedByCctv { get; set; }
        public bool ForensicsExamined { get; set; }

        public CrimeSceneRecord(
            Vector3 position,
            int createdAtMs,
            int severityStars,
            bool playerWasMasked,
            bool hasBodiesOrCasings,
            bool hasVehicleTrace,
            int witnessCount,
            bool recordedByCctv)
        {
            Position = position;
            CreatedAtMs = createdAtMs;
            SeverityStars = severityStars;
            PlayerWasMasked = playerWasMasked;
            HasBodiesOrCasings = hasBodiesOrCasings;
            HasVehicleTrace = hasVehicleTrace;
            WitnessCount = witnessCount;
            RecordedByCctv = recordedByCctv;
        }

        /// <summary>
        /// Computes a bounded [0.05..0.95] probability that forensic examination + traces confirm suspect ID.
        /// </summary>
        public float ComputeEvidenceIdChance(ModConfig config)
        {
            float baseChance = config.CrimeSceneForensicIdChance;

            if (PlayerWasMasked)
            {
                baseChance *= 0.35f;
            }
            else
            {
                baseChance += 0.18f;
            }

            if (HasBodiesOrCasings)
            {
                baseChance += 0.15f;
            }

            if (HasVehicleTrace)
            {
                baseChance += 0.22f;
            }

            if (WitnessCount > 0)
            {
                float witnessBoost = Math.Min(0.25f, WitnessCount * 0.10f);
                if (PlayerWasMasked) witnessBoost *= 0.4f;
                baseChance += witnessBoost;
            }

            if (RecordedByCctv)
            {
                baseChance += PlayerWasMasked ? 0.12f : 0.30f;
            }

            if (baseChance < 0.05f) return 0.05f;
            if (baseChance > 0.95f) return 0.95f;
            return baseChance;
        }
    }
}
