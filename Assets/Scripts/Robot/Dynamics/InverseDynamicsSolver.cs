using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Dynamics
{
    /// <summary>
    /// Recursive Newton-Euler inverse dynamics for the six-axis spherical-wrist family (M04).
    /// The hot path allocates no managed memory; all temporary state lives on the stack.
    /// </summary>
    public sealed class InverseDynamicsSolver : IInverseDynamics
    {
        private const int JointCount = JointVector.Count;
        private const int LinkCount = JointVector.Count;

        private readonly DynamicsOptions _options;
        private readonly bool _ready;

        private readonly double[] _mass;
        private readonly Double3[] _centerOfMass;
        private readonly Matrix3[] _inertia;
        private readonly Double3[] _axis;
        private readonly Double3[] _origin;
        private readonly QuaternionD[] _originRotation;
        private readonly Pose _tcpInLink6;
        private readonly double _ratedPayload;

        /// <summary>Constructs a solver for <paramref name="model"/>.</summary>
        public InverseDynamicsSolver(IRobotModel model, DynamicsOptions options = null, ILogSink log = null)
        {
            _options = options ?? DynamicsOptions.Default;

            _mass = new double[LinkCount];
            _centerOfMass = new Double3[LinkCount];
            _inertia = new Matrix3[LinkCount];
            for (int i = 0; i < LinkCount; i++)
            {
                _inertia[i] = Matrix3.Identity;
            }
            _axis = new Double3[LinkCount];
            _origin = new Double3[LinkCount];
            _originRotation = new QuaternionD[LinkCount];

            _ready = model.Joints.Count >= JointCount && model.Links.Count >= LinkCount + 1;
            if (!_ready)
            {
                return;
            }

            for (int joint = 0; joint < JointCount; joint++)
            {
                JointDescriptor descriptor = model.Joints[joint];
                LinkInertia link = model.Links[joint + 1];

                _mass[joint] = link.Mass;
                _centerOfMass[joint] = link.CenterOfMass;
                _inertia[joint] = link.Inertia;
                _axis[joint] = descriptor.Axis.Normalized();
                _origin[joint] = descriptor.Origin;
                _originRotation[joint] = descriptor.OriginRotation;
            }

            _tcpInLink6 = model.Flange.Multiply(model.Tool.FlangeToTcp);
            _ratedPayload = model.RatedPayload;
        }

        /// <inheritdoc/>
        public IDynamicsOptions Options => _options;

        /// <inheritdoc/>
        public Result<JointVector> Compute(
            JointVector joints,
            JointVector velocities,
            JointVector accelerations,
            PayloadState payload)
        {
            if (!_ready)
            {
                return Result<JointVector>.Fail(ErrorCodes.M4ParamsNotReady,
                    "The robot model does not provide seven links and six joints.");
            }

            if (!IsValidPayload(payload))
            {
                return Result<JointVector>.Fail(ErrorCodes.M4InvalidPayload,
                    "Payload mass and center of mass must be finite and the mass non-negative.");
            }

            Rnea(joints, velocities, accelerations, payload, _options.Gravity, true, out JointVector torque);
            if (!IsFinite(torque))
            {
                return Result<JointVector>.Fail(ErrorCodes.M4Numerical,
                    "Inverse dynamics produced NaN or infinity.");
            }

            return Result<JointVector>.Ok(torque);
        }

        /// <inheritdoc/>
        public JointVector GravityTorque(JointVector joints, PayloadState payload)
        {
            if (!_ready || !IsValidPayload(payload))
            {
                return JointVector.Zero;
            }

            Rnea(joints, JointVector.Zero, JointVector.Zero, payload, _options.Gravity, false,
                out JointVector torque);
            return IsFinite(torque) ? torque : JointVector.Zero;
        }

        /// <inheritdoc/>
        public double[,] MassMatrix(JointVector joints, PayloadState payload)
        {
            var matrix = new double[JointCount, JointCount];
            if (!_ready || !IsValidPayload(payload))
            {
                return matrix;
            }

            for (int column = 0; column < JointCount; column++)
            {
                Rnea(joints, JointVector.Zero, UnitAcceleration(column), payload, Double3.Zero, false,
                    out JointVector torque);
                for (int row = 0; row < JointCount; row++)
                {
                    matrix[row, column] = torque[row];
                }
            }

            // Numeric symmetrization keeps M(q) exactly symmetric for downstream checks.
            for (int row = 0; row < JointCount; row++)
            {
                for (int column = row + 1; column < JointCount; column++)
                {
                    double average = 0.5 * (matrix[row, column] + matrix[column, row]);
                    matrix[row, column] = average;
                    matrix[column, row] = average;
                }
            }

            return matrix;
        }

        /// <summary>
        /// Evaluates the payload overload and center-of-mass warnings (FR-M4-05). The instance
        /// layer turns this into an event; <see cref="Compute"/> itself remains stateless.
        /// </summary>
        public OverloadStatus EvaluateOverload(PayloadState payload)
        {
            double distance = PayloadDistanceFromFlange(payload);
            if (!_ready || !payload.IsAttached)
            {
                return new OverloadStatus(false, 0d, _ratedPayload, 0d, distance, false);
            }

            double ratio = _ratedPayload > 0d ? payload.Mass / _ratedPayload : double.PositiveInfinity;
            bool overloaded = _ratedPayload > 0d &&
                              payload.Mass > _ratedPayload * (1d + _options.OverloadTolerance);
            return new OverloadStatus(
                overloaded,
                payload.Mass,
                _ratedPayload,
                ratio,
                distance,
                distance > _options.PayloadCenterOfMassLimitM);
        }

        private void Rnea(
            JointVector joints,
            JointVector velocities,
            JointVector accelerations,
            PayloadState payload,
            Double3 gravity,
            bool applyFriction,
            out JointVector torque)
        {
            Span<Double3> omega = stackalloc Double3[LinkCount + 1];
            Span<Double3> alpha = stackalloc Double3[LinkCount + 1];
            Span<Double3> acceleration = stackalloc Double3[LinkCount + 1];
            Span<Double3> force = stackalloc Double3[LinkCount + 1];
            Span<Double3> moment = stackalloc Double3[LinkCount + 1];
            Span<QuaternionD> rotation = stackalloc QuaternionD[LinkCount + 1];
            Span<double> result = stackalloc double[JointCount];

            omega.Clear();
            alpha.Clear();
            acceleration.Clear();
            force.Clear();
            moment.Clear();

            acceleration[0] = new Double3(-gravity.X, -gravity.Y, -gravity.Z);

            for (int i = 1; i <= LinkCount; i++)
            {
                int joint = i - 1;
                Double3 localAxis = _axis[joint];
                QuaternionD childToParent = _originRotation[joint]
                    * QuaternionD.FromUnitAxisAngle(localAxis, joints[joint]);
                rotation[i] = childToParent;
                QuaternionD parentToChild = childToParent.Conjugate;

                Double3 parentOmega = parentToChild.Rotate(omega[i - 1]);
                Double3 parentAlpha = parentToChild.Rotate(alpha[i - 1]);
                Double3 origin = _origin[joint];

                omega[i] = parentOmega + localAxis * velocities[joint];
                alpha[i] = parentAlpha + localAxis * accelerations[joint]
                           + Double3.Cross(parentOmega, localAxis) * velocities[joint];

                // The origin cross terms are evaluated in the parent frame, then rotated.
                Double3 originAcceleration = Double3.Cross(alpha[i - 1], origin)
                                             + Double3.Cross(omega[i - 1],
                                                 Double3.Cross(omega[i - 1], origin));
                acceleration[i] = parentToChild.Rotate(acceleration[i - 1] + originAcceleration);

                Double3 com = _centerOfMass[joint];
                Double3 comAcceleration = acceleration[i]
                                          + Double3.Cross(alpha[i], com)
                                          + Double3.Cross(omega[i], Double3.Cross(omega[i], com));
                force[i] = comAcceleration * _mass[joint];
                moment[i] = _inertia[joint] * alpha[i]
                            + Double3.Cross(omega[i], _inertia[joint] * omega[i]);
            }

            Double3 nextForce = Double3.Zero;
            Double3 nextMoment = Double3.Zero;
            if (payload.IsAttached && payload.Mass > 0d)
            {
                Double3 payloadCom = _tcpInLink6.Position
                                     + _tcpInLink6.Rotation.Rotate(payload.CenterOfMass);
                Double3 payloadAcceleration = acceleration[LinkCount]
                                              + Double3.Cross(alpha[LinkCount], payloadCom)
                                              + Double3.Cross(omega[LinkCount],
                                                  Double3.Cross(omega[LinkCount], payloadCom));
                nextForce = payloadAcceleration * payload.Mass;
                nextMoment = Double3.Cross(payloadCom, nextForce);
            }

            for (int i = LinkCount; i >= 1; i--)
            {
                int joint = i - 1;
                if (i < LinkCount)
                {
                    Double3 childForce = rotation[i + 1].Rotate(nextForce);
                    Double3 childMoment = rotation[i + 1].Rotate(nextMoment);
                    Double3 childOrigin = _origin[i];

                    Double3 currentForce = childForce + force[i];
                    nextMoment = moment[i] + childMoment
                                 + Double3.Cross(_centerOfMass[joint], force[i])
                                 + Double3.Cross(childOrigin, childForce);
                    nextForce = currentForce;
                }
                else
                {
                    nextForce = force[i] + nextForce;
                    nextMoment = moment[i] + nextMoment
                                 + Double3.Cross(_centerOfMass[joint], force[i]);
                }

                result[joint] = Double3.Dot(nextMoment, _axis[joint]);
            }

            if (applyFriction && _options.FrictionEnabled)
            {
                double[] viscous = _options.Friction.Viscous;
                double[] coulomb = _options.Friction.Coulomb;
                for (int joint = 0; joint < JointCount; joint++)
                {
                    double velocity = velocities[joint];
                    result[joint] += viscous[joint] * velocity
                                     + coulomb[joint] * Math.Tanh(velocity / Tolerances.DynamicsFrictionVelocity);
                }
            }

            torque = new JointVector(
                result[0], result[1], result[2], result[3], result[4], result[5]);
        }

        private double PayloadDistanceFromFlange(PayloadState payload)
        {
            if (!_ready || !payload.IsAttached)
            {
                return 0d;
            }
            Double3 local = _tcpInLink6.Position
                            + _tcpInLink6.Rotation.Rotate(payload.CenterOfMass);
            return local.Length;
        }

        private static bool IsValidPayload(PayloadState payload)
        {
            if (!payload.IsAttached)
            {
                return true;
            }
            return payload.Mass >= 0d && !double.IsNaN(payload.Mass) && !double.IsInfinity(payload.Mass)
                   && payload.CenterOfMass.IsFinite;
        }

        private static bool IsFinite(JointVector torque)
        {
            for (int joint = 0; joint < JointCount; joint++)
            {
                double value = torque[joint];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return false;
                }
            }
            return true;
        }

        private static JointVector UnitAcceleration(int column)
        {
            switch (column)
            {
                case 0: return new JointVector(1d, 0d, 0d, 0d, 0d, 0d);
                case 1: return new JointVector(0d, 1d, 0d, 0d, 0d, 0d);
                case 2: return new JointVector(0d, 0d, 1d, 0d, 0d, 0d);
                case 3: return new JointVector(0d, 0d, 0d, 1d, 0d, 0d);
                case 4: return new JointVector(0d, 0d, 0d, 0d, 1d, 0d);
                case 5: return new JointVector(0d, 0d, 0d, 0d, 0d, 1d);
                default: throw new ArgumentOutOfRangeException(nameof(column));
            }
        }
    }

    /// <summary>Creates inverse-dynamics solvers for loaded robot models.</summary>
    public static class DynamicsFactory
    {
        /// <summary>Builds a solver; fails when the model lacks the required links or joints.</summary>
        public static Result<IInverseDynamics> Create(
            IRobotModel model,
            DynamicsOptions options = null,
            ILogSink log = null)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }
            if (model.Joints.Count < JointVector.Count || model.Links.Count < JointVector.Count + 1)
            {
                return Result<IInverseDynamics>.Fail(ErrorCodes.M4ParamsNotReady,
                    "The robot model must provide six joints and seven links (base + six links).");
            }
            return Result<IInverseDynamics>.Ok(new InverseDynamicsSolver(model, options, log));
        }
    }
}
