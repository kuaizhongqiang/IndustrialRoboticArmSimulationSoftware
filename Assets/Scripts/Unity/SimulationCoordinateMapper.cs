using RoboSim.Core.Numerics;
using CorePose = RoboSim.Core.Numerics.Pose;
using UnityEngine;

namespace RoboSim.Unity
{
    /// <summary>
    /// Converts simulation-core poses (Z-up, right-handed, meters) to Unity transforms (Y-up,
    /// left-handed, meters) and back. This is the only runtime place allowed to perform the axis
    /// mapping; it matches <c>RobotPrefabBuilder.ToUnity</c>: p_u = (x, z, -y), a pure rotation.
    /// All conversions are allocation-free.
    /// </summary>
    public static class SimulationCoordinateMapper
    {
        /// <summary>Converts a core world position to a Unity position.</summary>
        public static Vector3 ToUnityPosition(Double3 position) =>
            new Vector3((float)position.X, (float)position.Z, (float)-position.Y);

        /// <summary>Converts a Unity position to a core world position.</summary>
        public static Double3 ToSimulationPosition(Vector3 position) =>
            new Double3(position.x, -position.z, position.y);

        /// <summary>Converts a core direction (no translation) to a Unity direction.</summary>
        public static Vector3 ToUnityDirection(Double3 direction) =>
            new Vector3((float)direction.X, (float)direction.Z, (float)-direction.Y);

        /// <summary>Converts a Unity direction (no translation) to a core direction.</summary>
        public static Double3 ToSimulationDirection(Vector3 direction) =>
            new Double3(direction.x, -direction.z, direction.y);

        /// <summary>
        /// Converts a core orientation to a Unity rotation. For M = [[1,0,0],[0,0,1],[0,-1,0]]
        /// the change of basis is R_u = M R_c M^T.
        /// </summary>
        public static Quaternion ToUnityRotation(QuaternionD rotation)
        {
            Matrix3 core = rotation.Normalized().ToMatrix3();
            QuaternionD unity = QuaternionD.FromMatrix3(new Matrix3(
                core[0, 0], core[0, 2], -core[0, 1],
                core[2, 0], core[2, 2], -core[2, 1],
                -core[1, 0], -core[1, 2], core[1, 1]));
            return new Quaternion((float)unity.X, (float)unity.Y, (float)unity.Z, (float)unity.W);
        }

        /// <summary>Converts a Unity rotation to a core orientation via R_c = M^T R_u M.</summary>
        public static QuaternionD ToSimulationRotation(Quaternion rotation)
        {
            Matrix3 unity = new QuaternionD(rotation.x, rotation.y, rotation.z, rotation.w)
                .Normalized()
                .ToMatrix3();
            return QuaternionD.FromMatrix3(new Matrix3(
                unity[0, 0], -unity[0, 2], unity[0, 1],
                -unity[2, 0], unity[2, 2], -unity[2, 1],
                unity[1, 0], -unity[1, 2], unity[1, 1]));
        }

        /// <summary>Converts a core pose to a Unity position + rotation.</summary>
        public static UnityEngine.Pose ToUnityPose(CorePose pose) =>
            new UnityEngine.Pose(ToUnityPosition(pose.Position), ToUnityRotation(pose.Rotation));

        /// <summary>Converts a Unity position + rotation to a core pose.</summary>
        public static CorePose ToSimulationPose(UnityEngine.Pose pose) =>
            new CorePose(ToSimulationPosition(pose.position), ToSimulationRotation(pose.rotation));
    }
}
