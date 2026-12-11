using System;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;

namespace RoboSim.Robot.Dynamics
{
    /// <summary>
    /// Concrete dynamics configuration. Values mirror the data dictionary simulation.json
    /// dynamics block; the interface exposes only gravity and friction.
    /// </summary>
    public sealed class DynamicsOptions : IDynamicsOptions
    {
        /// <inheritdoc/>
        public Double3 Gravity { get; }

        /// <inheritdoc/>
        public bool FrictionEnabled { get; }

        /// <inheritdoc/>
        public FrictionParameters Friction { get; }

        /// <summary>True when dynamics computation is enabled at the instance layer.</summary>
        public bool Enabled { get; }

        /// <summary>Relative payload tolerance before an overload warning (0.0 = exact rated).</summary>
        public double OverloadTolerance { get; }

        /// <summary>True when an overload blocks motion; evaluation itself never blocks.</summary>
        public bool OverloadBlocking { get; }

        /// <summary>True when the instance layer keeps the last valid torque on error.</summary>
        public bool PreserveLastValidOnError { get; }

        /// <summary>Payload COM distance from the flange above which a warning is raised (m).</summary>
        public double PayloadCenterOfMassLimitM { get; }

        /// <summary>Constructs dynamics options with explicit values.</summary>
        public DynamicsOptions(
            Double3 gravity,
            bool frictionEnabled = false,
            FrictionParameters? friction = null,
            bool enabled = true,
            double overloadTolerance = 0d,
            bool overloadBlocking = false,
            bool preserveLastValidOnError = true,
            double payloadCenterOfMassLimitM = Tolerances.DynamicsPayloadComLimit)
        {
            if (!gravity.IsFinite)
            {
                throw new ArgumentException("Gravity must be finite.", nameof(gravity));
            }
            if (!(overloadTolerance >= 0d) || double.IsInfinity(overloadTolerance))
            {
                throw new ArgumentOutOfRangeException(nameof(overloadTolerance));
            }
            if (!(payloadCenterOfMassLimitM > 0d) || double.IsInfinity(payloadCenterOfMassLimitM))
            {
                throw new ArgumentOutOfRangeException(nameof(payloadCenterOfMassLimitM));
            }

            FrictionParameters parameters = friction ?? FrictionParameters.None;
            ValidateFriction(parameters);

            Gravity = gravity;
            FrictionEnabled = frictionEnabled;
            Friction = parameters;
            Enabled = enabled;
            OverloadTolerance = overloadTolerance;
            OverloadBlocking = overloadBlocking;
            PreserveLastValidOnError = preserveLastValidOnError;
            PayloadCenterOfMassLimitM = payloadCenterOfMassLimitM;
        }

        /// <summary>Default options: gravity (0, 0, -9.81), friction off, dynamics enabled.</summary>
        public static DynamicsOptions Default => new DynamicsOptions(
            new Double3(0d, 0d, -SimConstants.Gravity));

        private static void ValidateFriction(FrictionParameters parameters)
        {
            if (parameters.Viscous == null || parameters.Coulomb == null ||
                parameters.Viscous.Length != JointVector.Count ||
                parameters.Coulomb.Length != JointVector.Count)
            {
                throw new ArgumentException("Friction arrays must contain six entries.");
            }
        }
    }
}
