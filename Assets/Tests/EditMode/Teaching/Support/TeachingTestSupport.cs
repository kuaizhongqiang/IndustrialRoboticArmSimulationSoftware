using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Teaching.Support
{
    /// <summary>Shared helpers and collision doubles for M06 teaching tests.</summary>
    public static class TeachingTestSupport
    {
        /// <summary>Non-singular home configuration used by the teaching tests.</summary>
        public static readonly JointVector Home = new JointVector(0d, 0.30d, 0.60d, 0d, 0.80d, 0d);

        /// <summary>Creates a synthetic robot instance with optional collision world.</summary>
        public static RobotInstance CreateInstance(
            ICollisionWorld collisionWorld = null,
            JointVector? initialJoints = null,
            ISimulationEventBus events = null,
            TeachingOptions options = null)
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver kinematics = KinematicsTestSupport.CreateSolver(model);
            return new RobotInstance(
                1,
                model,
                kinematics,
                new MotionPlanner(model),
                new InverseDynamicsSolver(model),
                collisionWorld,
                events ?? new SimulationEventBus(),
                NullLogSink.Instance,
                options ?? new TeachingOptions { VelocityProfile = VelocityProfileKind.Trapezoid },
                initialJoints ?? Home);
        }

        /// <summary>Builds a waypoint whose TCP pose is derived by forward kinematics.</summary>
        public static Waypoint WaypointFor(IKinematicsSolver kinematics, string id, JointVector joints) =>
            new Waypoint(id, id, joints, kinematics.ForwardTcp(joints), true);

        /// <summary>Scripted collision world used to inject contacts without Unity physics.</summary>
        public sealed class ScriptedCollisionWorld : ICollisionWorld
        {
            /// <summary>Optional predicate applied to the queried link poses.</summary>
            public Func<IReadOnlyList<CorePose>, CollisionQueryResult> Query { get; set; }

            /// <inheritdoc/>
            public void RegisterSceneObject(SceneObjectDescriptor descriptor) { }

            /// <inheritdoc/>
            public void UnregisterSceneObject(string objectId) { }

            /// <inheritdoc/>
            public IReadOnlyList<SceneObjectDescriptor> SceneObjects { get; } = Array.Empty<SceneObjectDescriptor>();

            /// <inheritdoc/>
            public long Revision => 0L;

            /// <inheritdoc/>
            public Result<bool> RegisterRobot(int robotId, IReadOnlyList<RobotColliderDescriptor> linkColliders) =>
                Result<bool>.Ok(true);

            /// <inheritdoc/>
            public void UnregisterRobot(int robotId) { }

            /// <inheritdoc/>
            public CollisionQueryResult QueryRobot(int robotId, IReadOnlyList<CorePose> linkPoses) =>
                Query?.Invoke(linkPoses) ?? CollisionQueryResult.Empty;

            /// <inheritdoc/>
            public CollisionQueryResult QuerySelfCollision(int robotId, IReadOnlyList<CorePose> linkPoses) =>
                CollisionQueryResult.Empty;

            /// <inheritdoc/>
            public void QueryRobotAndSelf(
                int robotId,
                IReadOnlyList<CorePose> linkPoses,
                out CollisionQueryResult scene,
                out CollisionQueryResult self)
            {
                scene = QueryRobot(robotId, linkPoses);
                self = CollisionQueryResult.Empty;
            }

            /// <inheritdoc/>
            public void SetLayerMatrix(CollisionLayerMatrix matrix) { }
        }

        /// <summary>Builds a contact result for the scripted world.</summary>
        public static CollisionQueryResult Contact(double penetration = 0.01d) =>
            new CollisionQueryResult(
                true,
                new[]
                {
                    new ContactInfo(
                        1,
                        "link3",
                        "table_01",
                        new Double3(0.4d, 0d, 0.3d),
                        Double3.UnitZ,
                        penetration)
                },
                penetration);
    }
}
