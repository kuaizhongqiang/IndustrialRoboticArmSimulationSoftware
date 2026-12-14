using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Kinematics
{
    /// <summary>Creates kinematics solvers for supported robot models.</summary>
    public static class KinematicsFactory
    {
        /// <summary>
        /// Builds an analytic solver after validating that the model matches the supported
        /// spherical-wrist layout. Returns a failed result for unsupported geometry.
        /// </summary>
        public static Result<IKinematicsSolver> Create(
            IRobotModel model,
            KinematicsOptions? options = null,
            IInverseSolutionSelector selector = null,
            ILogSink log = null)
        {
            Result<KinematicsGeometry> geometry = KinematicsGeometry.FromModel(model);
            if (!geometry.IsSuccess)
            {
                return Result<IKinematicsSolver>.Fail(geometry.ErrorCode, geometry.Message);
            }

            var solver = new AnalyticKinematicsSolver(
                model,
                geometry.Value,
                options ?? KinematicsOptions.Default,
                selector ?? new NearestJointDistanceSelector(),
                log);
            return Result<IKinematicsSolver>.Ok(solver);
        }
    }
}
