using System;
using RoboSim.Core.Numerics;

namespace RoboSim.App.Camera
{
    /// <summary>
    /// Orbit camera limits shared with the Web front end (<c>web/src/config/app.ts</c>
    /// <c>CAMERA_LIMITS</c>: pitch ±89°, distance 0.2–10 m). Kept as presentation constants, not
    /// robot model parameters.
    /// </summary>
    public static class OrbitCameraLimits
    {
        /// <summary>Maximum absolute pitch in radians (89°, avoids gimbal lock per M10 §4).</summary>
        public const double MaxPitchRadians = 89d * Math.PI / 180d;

        /// <summary>Minimum orbit distance in metres.</summary>
        public const double MinDistanceMetres = 0.2d;

        /// <summary>Maximum orbit distance in metres.</summary>
        public const double MaxDistanceMetres = 10d;
    }

    /// <summary>
    /// Orbit camera state in simulation units (AR-11: metres, radians, Z-up right-handed). The Web
    /// page computes the intent and sends <c>camera.set {yaw, pitch, distance, target}</c>; the
    /// engine maps this state onto the Cinemachine virtual camera.
    /// </summary>
    /// <remarks>
    /// Convention (matching the Web default yaw = 45°, pitch = -20°, distance = 2.5 m,
    /// target = (0, 0, 0.8)): <c>pitch</c> is the look-down angle, so negative pitch places the
    /// camera above the target (elevation = -pitch). <c>yaw</c> rotates the camera around the
    /// simulation Z axis; yaw = 0 puts the camera on the +X side of the target.
    /// </remarks>
    public readonly struct OrbitCameraState
    {
        /// <summary>Yaw around the simulation Z axis in radians.</summary>
        public readonly double YawRadians;

        /// <summary>Look-down pitch in radians (negative = camera above the target).</summary>
        public readonly double PitchRadians;

        /// <summary>Distance from target to eye in metres.</summary>
        public readonly double DistanceMetres;

        /// <summary>Look-at target in simulation coordinates (metres, Z-up).</summary>
        public readonly Double3 TargetMetres;

        /// <summary>Creates an orbit state; use <see cref="OrbitCameraModel.TryCreate"/> for validation.</summary>
        /// <param name="yawRadians">Yaw in radians.</param>
        /// <param name="pitchRadians">Look-down pitch in radians.</param>
        /// <param name="distanceMetres">Distance in metres.</param>
        /// <param name="targetMetres">Target in simulation metres.</param>
        public OrbitCameraState(double yawRadians, double pitchRadians, double distanceMetres, Double3 targetMetres)
        {
            YawRadians = yawRadians;
            PitchRadians = pitchRadians;
            DistanceMetres = distanceMetres;
            TargetMetres = targetMetres;
        }
    }

    /// <summary>Pure orbit camera math (no UnityEngine types; double precision, AR-04).</summary>
    public static class OrbitCameraModel
    {
        /// <summary>Default view mirroring <c>CAMERA_DEFAULT</c> (yaw 45°, pitch -20°, distance 2.5 m, target (0,0,0.8)).</summary>
        public static OrbitCameraState Default => new OrbitCameraState(
            45d * Math.PI / 180d,
            -20d * Math.PI / 180d,
            2.5d,
            new Double3(0d, 0d, 0.8d));

        /// <summary>
        /// Validates a camera intent: finite numbers, pitch clamped to ±89° and distance clamped to
        /// 0.2–10 m (same limits the page applies before sending).
        /// </summary>
        /// <param name="yawRadians">Yaw in radians.</param>
        /// <param name="pitchRadians">Look-down pitch in radians.</param>
        /// <param name="distanceMetres">Distance in metres.</param>
        /// <param name="targetMetres">Target in simulation metres (Z-up).</param>
        /// <param name="state">Validated state on success.</param>
        /// <param name="error">Failure detail on failure.</param>
        /// <returns>True when the intent is usable.</returns>
        public static bool TryCreate(double yawRadians, double pitchRadians, double distanceMetres,
            Double3 targetMetres, out OrbitCameraState state, out string error)
        {
            state = default;
            error = string.Empty;
            if (double.IsNaN(yawRadians) || double.IsInfinity(yawRadians) ||
                double.IsNaN(pitchRadians) || double.IsInfinity(pitchRadians) ||
                double.IsNaN(distanceMetres) || double.IsInfinity(distanceMetres) ||
                double.IsNaN(targetMetres.X) || double.IsInfinity(targetMetres.X) ||
                double.IsNaN(targetMetres.Y) || double.IsInfinity(targetMetres.Y) ||
                double.IsNaN(targetMetres.Z) || double.IsInfinity(targetMetres.Z))
            {
                error = "Orbit parameters must be finite numbers.";
                return false;
            }

            double pitch = Math.Max(-OrbitCameraLimits.MaxPitchRadians, Math.Min(OrbitCameraLimits.MaxPitchRadians, pitchRadians));
            double distance = Math.Max(OrbitCameraLimits.MinDistanceMetres, Math.Min(OrbitCameraLimits.MaxDistanceMetres, distanceMetres));
            state = new OrbitCameraState(yawRadians, pitch, distance, targetMetres);
            return true;
        }

        /// <summary>Computes the eye position (simulation coordinates, metres, Z-up) for an orbit state.</summary>
        /// <param name="state">Orbit state.</param>
        /// <returns>Eye position in simulation coordinates.</returns>
        public static Double3 ComputeEyeSimulation(OrbitCameraState state)
        {
            double elevation = -state.PitchRadians;
            double horizontal = state.DistanceMetres * Math.Cos(elevation);
            double offsetX = horizontal * Math.Cos(state.YawRadians);
            double offsetY = horizontal * Math.Sin(state.YawRadians);
            double offsetZ = state.DistanceMetres * Math.Sin(elevation);
            return new Double3(
                state.TargetMetres.X + offsetX,
                state.TargetMetres.Y + offsetY,
                state.TargetMetres.Z + offsetZ);
        }
    }

    /// <summary>Camera intent receiver used by the bridge adapter (implemented by <c>GlobalCameraMgr</c>).</summary>
    public interface ICameraOrbitTarget
    {
        /// <summary>Applies a <c>camera.set</c> orbit intent to the orbit virtual camera.</summary>
        /// <param name="yawRadians">Yaw in radians.</param>
        /// <param name="pitchRadians">Look-down pitch in radians.</param>
        /// <param name="distanceMetres">Distance in metres.</param>
        /// <param name="targetMetres">Target in simulation metres (Z-up).</param>
        /// <returns>True when applied; false when the camera rig is unavailable or the parameters are invalid.</returns>
        bool ApplyOrbit(double yawRadians, double pitchRadians, double distanceMetres, Double3 targetMetres);
    }
}
