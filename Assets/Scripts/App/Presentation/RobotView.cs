using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Unity;
using RoboSim.World.Simulation.Abstractions;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Presentation
{
    /// <summary>
    /// Render-side robot view (P-02 / O-2), relocated to the Presentation layer in W7. In
    /// LateUpdate it interpolates in joint space between
    /// <see cref="ISimulatedBody.PreviousJoints"/> and current joints using
    /// <see cref="ISimulationClock.RenderAlpha"/>, runs one FK, and writes the resulting link poses
    /// to the engine Transforms. One FK per rendered frame regardless of sub-step count; float is
    /// used only at this engine boundary (AR-04).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Robot View")]
    public sealed class RobotView : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Link transforms in base->tool order: base plus six links (seven total).")]
        private Transform[] _links;

        private IRobotInstance _robot;
        private IKinematicsSolver _kinematics;
        private ISimulationClock _clock;
        private readonly CorePose[] _poseBuffer = new CorePose[6];

        /// <summary>Binds this view to a robot instance, its kinematics solver and the simulation clock.</summary>
        /// <param name="robot">Robot instance providing joint state.</param>
        /// <param name="kinematics">Solver used for the single per-frame FK.</param>
        /// <param name="clock">Clock providing RenderAlpha.</param>
        public void Bind(IRobotInstance robot, IKinematicsSolver kinematics, ISimulationClock clock)
        {
            _robot = robot;
            _kinematics = kinematics;
            _clock = clock;
        }

        /// <summary>Assigns the link transforms (base + six links) driven by this view.</summary>
        /// <param name="links">Transforms ordered from base to tool.</param>
        public void SetLinks(Transform[] links) => _links = links;

        private void LateUpdate()
        {
            if (_robot == null || _kinematics == null || _clock == null || _links == null)
            {
                return;
            }

            // When not Running, RenderAlpha may be 0; show the settled current pose instead.
            double alpha = _clock.State == SimulationState.Running ? _clock.RenderAlpha : 1d;
            if (alpha < 0d) alpha = 0d;
            if (alpha > 1d) alpha = 1d;

            JointVector interpolated = JointVector.Lerp(
                ((ISimulatedBody)_robot).PreviousJoints, ((ISimulatedBody)_robot).Joints, alpha);
            _kinematics.Forward(interpolated, _poseBuffer);

            int count = Mathf.Min(_links.Length, _poseBuffer.Length);
            for (int i = 0; i < count; i++)
            {
                Transform link = _links[i];
                if (link == null)
                {
                    continue;
                }
                UnityEngine.Pose unityPose = SimulationCoordinateMapper.ToUnityPose(_poseBuffer[i]);
                link.SetPositionAndRotation(unityPose.position, unityPose.rotation);
            }
        }
    }
}
