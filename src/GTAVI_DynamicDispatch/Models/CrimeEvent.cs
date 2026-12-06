using GTA.Math;

namespace GTAVI_DynamicDispatch.Models
{
    public enum CrimeType
    {
        None = 0,
        RecklessCollision = 1,
        MeleeAssault = 2,
        Brandishing = 3,
        Carjacking = 4,
        Gunfire = 5,
        Homicide = 6,
        Explosion = 7,
        MassViolence = 8
    }

    public sealed class CrimeEvent
    {
        public CrimeType Type { get; }
        public int SeverityStars { get; }
        public float Radius { get; }
        public bool RequiresStrictFov { get; }
        public bool IsViolent { get; }
        public Vector3 Position { get; }
        public int TimestampMs { get; }
        public float? OverrideFovDotThreshold { get; }

        public bool IsLoud => !RequiresStrictFov;

        public CrimeEvent(
            CrimeType type,
            int severityStars,
            float radius,
            bool requiresStrictFov,
            bool isViolent,
            Vector3 position,
            int timestampMs,
            float? overrideFovDotThreshold = null)
        {
            Type = type;
            SeverityStars = severityStars;
            Radius = radius;
            RequiresStrictFov = requiresStrictFov;
            IsViolent = isViolent;
            Position = position;
            TimestampMs = timestampMs;
            OverrideFovDotThreshold = overrideFovDotThreshold;
        }
    }
}
