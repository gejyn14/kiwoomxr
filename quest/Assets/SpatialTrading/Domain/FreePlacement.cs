using System;

namespace SpatialTrading.Domain
{
    /// <summary>
    /// Pose math for panels placed freely in the room. Horizontal = x and z; y is vertical and ignored.
    /// Yaw follows the Unity convention: 0 deg = +z, 90 deg = +x.
    /// </summary>
    public static class FreePlacement
    {
        public const float MinDistance = 0.40f;
        public const float MaxDistance = 3.0f;
        public const float HandPlaneWithin = 0.775f;
        public const float MaxTiltDeg = 60f;
        public const float SpinMetersPerTurn = 0.5f;
        const float Eps = 1e-3f;

        /// <summary>Pulls (x, z) to a horizontal distance within [MinDistance, MaxDistance] of the head.</summary>
        public static (float x, float z) ClampDistance(float headX, float headZ, float x, float z, float fallbackYawDeg)
        {
            float dx = x - headX, dz = z - headZ;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d < Eps)
            {
                float rad = fallbackYawDeg * MathF.PI / 180f;
                return (headX + MathF.Sin(rad) * MinDistance, headZ + MathF.Cos(rad) * MinDistance);
            }
            float target = MathF.Max(MinDistance, MathF.Min(MaxDistance, d));
            if (target == d) return (x, z);
            float k = target / d;
            return (headX + dx * k, headZ + dz * k);
        }

        /// <summary>Yaw that points a panel's front (+z) from the head toward the panel, in (-180, 180].</summary>
        public static float FacingYawDeg(float headX, float headZ, float x, float z, float fallbackYawDeg)
        {
            float dx = x - headX, dz = z - headZ;
            if (MathF.Sqrt(dx * dx + dz * dz) < Eps) return fallbackYawDeg;
            return MathF.Atan2(dx, dz) * 180f / MathF.PI;
        }

        public static Plane PlaneFor(float headX, float headZ, float x, float z)
        {
            float dx = x - headX, dz = z - headZ;
            return MathF.Sqrt(dx * dx + dz * dz) < HandPlaneWithin ? Plane.Hand : Plane.Eye;
        }

        /// <summary>Pitch (Unity Euler x, + = leaning forward) that turns a panel's face toward the head, clamped to +-MaxTiltDeg.</summary>
        public static float TiltDeg(float headY, float panelY, float horizontalDistance)
        {
            float deg = MathF.Atan2(headY - panelY, horizontalDistance) * 180f / MathF.PI;
            return MathF.Max(-MaxTiltDeg, MathF.Min(MaxTiltDeg, deg));
        }

        /// <summary>Yaw change for a drag of the spin handle along the panel's right axis.</summary>
        public static float SpinDeg(float dragMeters) => dragMeters / SpinMetersPerTurn * 360f;
    }
}
