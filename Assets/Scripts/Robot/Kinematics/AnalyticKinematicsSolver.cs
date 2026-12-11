using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Kinematics
{
    /// <summary>
    /// Analytic six-axis kinematics for the ABB spherical-wrist family (IRB 1200/2600).
    /// Pure, stateless per call; all math is double precision and engine independent.
    /// </summary>
    public sealed class AnalyticKinematicsSolver : IKinematicsSolver
    {
        private const int MaxSolutions = 8;
        private const double SolutionDedupeTolerance = 1e-6;

        private readonly IRobotModel _model;
        private readonly KinematicsGeometry _geometry;
        private readonly KinematicsOptions _options;
        private readonly IInverseSolutionSelector _selector;
        private readonly ILogSink _log;

        private readonly JointDescriptor[] _joints;
        private readonly Pose[] _originPoses;
        private readonly Double3[] _axes;
        private readonly Pose _flange;
        private readonly Pose _flangeInverse;
        private readonly Pose _tool;
        private readonly Pose _toolInverse;
        private readonly double _characteristicLength;

        /// <summary>Constructs a solver from validated geometry.</summary>
        public AnalyticKinematicsSolver(
            IRobotModel model,
            KinematicsGeometry geometry,
            KinematicsOptions options,
            IInverseSolutionSelector selector,
            ILogSink log = null)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _geometry = geometry;
            _options = options;
            _selector = selector ?? throw new ArgumentNullException(nameof(selector));
            _log = log;

            _joints = new JointDescriptor[6];
            _originPoses = new Pose[6];
            _axes = new Double3[6];
            for (int i = 0; i < 6; i++)
            {
                _joints[i] = model.Joints[i];
                _originPoses[i] = new Pose(_joints[i].Origin, _joints[i].OriginRotation);
                _axes[i] = _joints[i].Axis.Normalized();
            }

            _flange = model.Flange;
            _flangeInverse = _flange.Inverse();
            _tool = model.Tool.FlangeToTcp;
            _toolInverse = _tool.Inverse();
            _characteristicLength = model.KinematicsProfile.CharacteristicLengthM > 0d
                ? model.KinematicsProfile.CharacteristicLengthM
                : geometry.CharacteristicLength;
        }

        /// <inheritdoc/>
        public Pose Forward(JointVector joints, out Pose[] linkPoses)
        {
            var buffer = new Pose[6];
            Pose flange = ForwardCore(joints, buffer);
            linkPoses = buffer;
            return flange;
        }

        /// <inheritdoc/>
        public Pose Forward(JointVector joints, Pose[] linkPosesBuffer)
        {
            if (linkPosesBuffer == null || linkPosesBuffer.Length < 6)
            {
                throw new ArgumentException("Link pose buffer must hold at least six poses.", nameof(linkPosesBuffer));
            }
            return ForwardCore(joints, linkPosesBuffer);
        }

        /// <inheritdoc/>
        public Pose ForwardTcp(JointVector joints) => ForwardCore(joints, null).Multiply(_tool);

        /// <inheritdoc/>
        public Result<InverseSolutionSet> Inverse(Pose tcpPose, JointVector currentJoints)
        {
            if (!tcpPose.IsFinite)
            {
                return Result<InverseSolutionSet>.Fail(ErrorCodes.M2Numerical,
                    "Input pose contains NaN or infinity.");
            }

            QuaternionD rotation = tcpPose.Rotation;
            double norm = rotation.Norm;
            if (!(norm > 0d) || double.IsNaN(norm) || double.IsInfinity(norm))
            {
                return Result<InverseSolutionSet>.Fail(ErrorCodes.M2Numerical,
                    "Input quaternion has an invalid norm.");
            }
            if (Math.Abs(norm - 1d) > 1e-9)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M2QuaternionNotUnit,
                    $"Input quaternion norm {norm:R} != 1; normalized before solving.");
                rotation = rotation.Normalized();
            }

            var tcp = new Pose(tcpPose.Position, rotation);
            Pose flangePose = tcp.Multiply(_toolInverse);
            if (!flangePose.IsFinite)
            {
                return Result<InverseSolutionSet>.Fail(ErrorCodes.M2Numerical,
                    "Flange pose contains NaN or infinity.");
            }

            Double3 wristCenter = ComputeWristCenter(flangePose);
            double x = wristCenter.X;
            double y = wristCenter.Y;
            double z = wristCenter.Z;
            double radial = Math.Sqrt(x * x + y * y);
            double planarY = z - _geometry.D1;
            Matrix3 relative = (flangePose.Rotation * _flangeInverse.Rotation).ToMatrix3();

            var buffer = new JointVector[MaxSolutions];
            int solutionCount = 0;

            if (radial < _options.ShoulderSingularityEpsilonM)
            {
                // Shoulder singular: q1 is not unique; keep the current value.
                double q1 = currentJoints.J1;
                double planarX = radial - _geometry.A1;
                AddPlanarBranches(buffer, ref solutionCount, q1, planarX, planarY, relative, currentJoints);
            }
            else
            {
                double baseAngle = Math.Atan2(y, x);
                AddPlanarBranches(buffer, ref solutionCount, baseAngle,
                    radial - _geometry.A1, planarY, relative, currentJoints);
                AddPlanarBranches(buffer, ref solutionCount, baseAngle + Math.PI,
                    -radial - _geometry.A1, planarY, relative, currentJoints);
            }

            if (solutionCount == 0)
            {
                return Result<InverseSolutionSet>.Fail(ErrorCodes.M2Unreachable,
                    "Target pose is outside the robot workspace.");
            }

            for (int i = 0; i < solutionCount; i++)
            {
                buffer[i] = NormalizeSolution(buffer[i], currentJoints);
            }

            solutionCount = SortAndDedupe(buffer, solutionCount);
            var solutions = new ArraySegment<JointVector>(buffer, 0, solutionCount);

            int selected = _selector is NearestJointDistanceSelector nearest
                ? nearest.Select(buffer, solutionCount, currentJoints, _joints)
                : _selector.Select(solutions, currentJoints, _model);
            if (selected < 0)
            {
                return Result<InverseSolutionSet>.Fail(ErrorCodes.M2NoValidBranch,
                    "All analytic branches are outside joint limits or singular.");
            }

            return Result<InverseSolutionSet>.Ok(new InverseSolutionSet(solutions, selected));
        }

        /// <inheritdoc/>
        public Jacobian ComputeJacobian(JointVector joints)
        {
            // Single chain walk: record joint axes/origins, then form columns once the TCP is known.
            Pose current = Pose.Identity;
            Double3 axis0 = default, axis1 = default, axis2 = default;
            Double3 axis3 = default, axis4 = default, axis5 = default;
            Double3 origin0 = default, origin1 = default, origin2 = default;
            Double3 origin3 = default, origin4 = default, origin5 = default;

            for (int i = 0; i < 6; i++)
            {
                Pose preRotation = current.Multiply(_originPoses[i]);
                Double3 axis = preRotation.Rotation.Rotate(_axes[i]);
                Double3 origin = preRotation.Position;

                switch (i)
                {
                    case 0: axis0 = axis; origin0 = origin; break;
                    case 1: axis1 = axis; origin1 = origin; break;
                    case 2: axis2 = axis; origin2 = origin; break;
                    case 3: axis3 = axis; origin3 = origin; break;
                    case 4: axis4 = axis; origin4 = origin; break;
                    case 5: axis5 = axis; origin5 = origin; break;
                }

                current = new Pose(
                    origin,
                    preRotation.Rotation * QuaternionD.FromUnitAxisAngle(_axes[i], joints[i]));
            }

            Double3 tcpPosition = current.Multiply(_flange).Multiply(_tool).Position;
            return new Jacobian(
                new JacobianColumn(Double3.Cross(axis0, tcpPosition - origin0), axis0),
                new JacobianColumn(Double3.Cross(axis1, tcpPosition - origin1), axis1),
                new JacobianColumn(Double3.Cross(axis2, tcpPosition - origin2), axis2),
                new JacobianColumn(Double3.Cross(axis3, tcpPosition - origin3), axis3),
                new JacobianColumn(Double3.Cross(axis4, tcpPosition - origin4), axis4),
                new JacobianColumn(Double3.Cross(axis5, tcpPosition - origin5), axis5));
        }

        /// <inheritdoc/>
        public double Manipulability(JointVector joints)
        {
            Jacobian jacobian = ComputeJacobian(joints);
            return ComputeManipulability(jacobian, out _);
        }

        /// <inheritdoc/>
        public SingularityReport EvaluateSingularity(JointVector joints)
        {
            Jacobian jacobian = ComputeJacobian(joints);
            double manipulability = ComputeManipulability(jacobian, out double conditionNumber);

            Double3 wristCenter = ComputeWristCenter(ForwardCore(joints, null));
            double radial = Math.Sqrt(wristCenter.X * wristCenter.X + wristCenter.Y * wristCenter.Y);

            double wristRatio = Math.Abs(Math.Sin(joints.J5)) / _options.WristSingularityEpsilonRad;
            double shoulderRatio = radial / _options.ShoulderSingularityEpsilonM;

            double elbow = AngleMath.Normalize(joints.J3 + _geometry.Theta0);
            double elbowDistance = Math.Min(Math.Abs(elbow), Math.PI - Math.Abs(elbow));
            double elbowRatio = elbowDistance / _options.ElbowSingularityEpsilonRad;

            double margin = Math.Min(wristRatio, Math.Min(shoulderRatio, elbowRatio));

            SingularityKind kind = SingularityKind.None;
            double worstRatio = double.PositiveInfinity;
            if (wristRatio < worstRatio) { worstRatio = wristRatio; kind = SingularityKind.Wrist; }
            if (shoulderRatio < worstRatio) { worstRatio = shoulderRatio; kind = SingularityKind.Shoulder; }
            if (elbowRatio < worstRatio) { kind = SingularityKind.Elbow; }

            bool geometricSingular = wristRatio < 1d || shoulderRatio < 1d || elbowRatio < 1d;
            if (!geometricSingular) kind = SingularityKind.None;

            KinematicsProfile profile = _model.KinematicsProfile;
            bool calibrated = profile.IsCalibrated && profile.ManipulabilityWarning > 0d;
            if (calibrated)
            {
                margin = Math.Min(margin, manipulability / profile.ManipulabilityWarning);
            }

            bool isSingular = geometricSingular ||
                              (calibrated && manipulability < profile.ManipulabilityFault);
            bool isNearSingular = !isSingular && calibrated && manipulability < profile.ManipulabilityWarning;

            return new SingularityReport(
                isNearSingular, isSingular, kind, conditionNumber, manipulability, margin);
        }

        /// <inheritdoc/>
        public LimitReport CheckLimits(JointVector joints)
        {
            for (int i = 0; i < 6; i++)
            {
                JointDescriptor joint = _joints[i];
                if (joints[i] < joint.MinAngle - Tolerances.JointLimit)
                {
                    return LimitReport.Violation(i, joints[i] - joint.MinAngle);
                }
                if (joints[i] > joint.MaxAngle + Tolerances.JointLimit)
                {
                    return LimitReport.Violation(i, joints[i] - joint.MaxAngle);
                }
            }
            return LimitReport.Within;
        }

        private Pose ForwardCore(JointVector joints, Pose[] buffer)
        {
            Pose transform = Pose.Identity;
            for (int i = 0; i < 6; i++)
            {
                transform = transform.Multiply(_originPoses[i]);
                // Joint rotation has zero translation: compose rotation only.
                QuaternionD jointRotation = QuaternionD.FromUnitAxisAngle(_axes[i], joints[i]);
                transform = new Pose(transform.Position, transform.Rotation * jointRotation);
                if (buffer != null) buffer[i] = transform;
            }
            return transform.Multiply(_flange);
        }

        private Double3 ComputeWristCenter(Pose flangePose)
        {
            // p_w = p_F - R_F * R_flange^-1 * (flangePosition + d6 * ex)
            Double3 local = _flange.Position + Double3.UnitX * _geometry.D6;
            Double3 rotated = _flangeInverse.Rotation.Rotate(local);
            return flangePose.Position - flangePose.Rotation.Rotate(rotated);
        }

        private void AddPlanarBranches(
            JointVector[] buffer,
            ref int count,
            double q1,
            double planarX,
            double planarY,
            Matrix3 relative,
            JointVector current)
        {
            double numerator = planarX * planarX + planarY * planarY
                               - _geometry.A2 * _geometry.A2 - _geometry.L3 * _geometry.L3;
            double denominator = 2d * _geometry.A2 * _geometry.L3;
            double cosine = numerator / denominator;
            if (cosine < -1d - 1e-12 || cosine > 1d + 1e-12) return;

            double deltaMagnitude = Math.Acos(AngleMath.ClampUnit(cosine));
            AddElbowBranch(buffer, ref count, q1, planarX, planarY, deltaMagnitude, relative, current);
            AddElbowBranch(buffer, ref count, q1, planarX, planarY, -deltaMagnitude, relative, current);
        }

        private void AddElbowBranch(
            JointVector[] buffer,
            ref int count,
            double q1,
            double planarX,
            double planarY,
            double delta,
            Matrix3 relative,
            JointVector current)
        {
            double q2 = Math.Atan2(planarX, planarY)
                        - Math.Atan2(_geometry.L3 * Math.Sin(delta),
                            _geometry.A2 + _geometry.L3 * Math.Cos(delta));
            double q3 = delta - _geometry.Theta0;

            AddWristBranches(buffer, ref count, q1, q2, q3, relative, current);
        }

        private void AddWristBranches(
            JointVector[] buffer,
            ref int count,
            double q1,
            double q2,
            double q3,
            Matrix3 relative,
            JointVector current)
        {
            double c1 = Math.Cos(q1);
            double s1 = Math.Sin(q1);
            double c23 = Math.Cos(q2 + q3);
            double s23 = Math.Sin(q2 + q3);

            // R03 = Rz(q1) * Ry(q2+q3); M = R03^T * relative, evaluated only at needed entries.
            double r00 = c1 * c23, r01 = -s1, r02 = c1 * s23;
            double r10 = s1 * c23, r11 = c1, r12 = s1 * s23;
            double r20 = -s23, r21 = 0d, r22 = c23;

            double m00 = r00 * relative[0, 0] + r10 * relative[1, 0] + r20 * relative[2, 0];
            double m01 = r00 * relative[0, 1] + r10 * relative[1, 1] + r20 * relative[2, 1];
            double m02 = r00 * relative[0, 2] + r10 * relative[1, 2] + r20 * relative[2, 2];
            double m10 = r01 * relative[0, 0] + r11 * relative[1, 0] + r21 * relative[2, 0];
            double m20 = r02 * relative[0, 0] + r12 * relative[1, 0] + r22 * relative[2, 0];
            double m11 = r01 * relative[0, 1] + r11 * relative[1, 1] + r21 * relative[2, 1];
            double m21 = r02 * relative[0, 1] + r12 * relative[1, 1] + r22 * relative[2, 1];

            double sinB = Math.Sqrt(m01 * m01 + m02 * m02);
            if (sinB < _options.WristSingularityEpsilonRad)
            {
                double q6 = current.J6;
                double q4 = Math.Atan2(m21, m11) - q6;
                AddSolution(buffer, ref count, q1, q2, q3, q4, 0d, q6);
                return;
            }

            double b = Math.Atan2(sinB, m00);
            double q4Base = Math.Atan2(m10 / sinB, -m20 / sinB);
            double q6Base = Math.Atan2(m01 / sinB, m02 / sinB);

            AddSolution(buffer, ref count, q1, q2, q3, q4Base, b, q6Base);
            AddSolution(buffer, ref count, q1, q2, q3, q4Base + Math.PI, -b, q6Base + Math.PI);
        }

        private static void AddSolution(
            JointVector[] buffer,
            ref int count,
            double q1, double q2, double q3, double q4, double q5, double q6)
        {
            if (count >= buffer.Length) return;
            if (double.IsNaN(q1) || double.IsInfinity(q1) ||
                double.IsNaN(q2) || double.IsInfinity(q2) ||
                double.IsNaN(q3) || double.IsInfinity(q3) ||
                double.IsNaN(q4) || double.IsInfinity(q4) ||
                double.IsNaN(q5) || double.IsInfinity(q5) ||
                double.IsNaN(q6) || double.IsInfinity(q6))
            {
                return;
            }
            buffer[count++] = new JointVector(q1, q2, q3, q4, q5, q6);
        }

        private JointVector NormalizeSolution(JointVector solution, JointVector current)
        {
            return new JointVector(
                Representative(solution.J1, current.J1, _joints[0]),
                Representative(solution.J2, current.J2, _joints[1]),
                Representative(solution.J3, current.J3, _joints[2]),
                Representative(solution.J4, current.J4, _joints[3]),
                Representative(solution.J5, current.J5, _joints[4]),
                Representative(solution.J6, current.J6, _joints[5]));
        }

        private static double Representative(double angle, double current, JointDescriptor joint)
        {
            return AngleMath.TryNearestLimitRepresentative(
                angle, current, joint.MinAngle, joint.MaxAngle, out double representative)
                ? representative
                : AngleMath.Normalize(angle);
        }

        private static int SortAndDedupe(JointVector[] buffer, int count)
        {
            for (int i = 1; i < count; i++)
            {
                JointVector key = buffer[i];
                int j = i - 1;
                while (j >= 0 && CompareLexicographic(buffer[j], key) > 0)
                {
                    buffer[j + 1] = buffer[j];
                    j--;
                }
                buffer[j + 1] = key;
            }

            int write = 0;
            for (int read = 0; read < count; read++)
            {
                if (write == 0 ||
                    buffer[write - 1].MaxAbsDifference(buffer[read]) >= SolutionDedupeTolerance)
                {
                    buffer[write++] = buffer[read];
                }
            }
            return write;
        }

        private static int CompareLexicographic(JointVector a, JointVector b)
        {
            for (int i = 0; i < JointVector.Count; i++)
            {
                int comparison = a[i].CompareTo(b[i]);
                if (comparison != 0) return comparison;
            }
            return 0;
        }

        private double ComputeManipulability(Jacobian jacobian, out double conditionNumber)
        {
            double length = _characteristicLength;
            Span<double> matrix = stackalloc double[36];
            for (int row = 0; row < 6; row++)
            {
                for (int col = 0; col < 6; col++)
                {
                    double sum = 0d;
                    for (int k = 0; k < 6; k++)
                    {
                        double left = jacobian[k, col];
                        double right = jacobian[k, row];
                        if (k < 3)
                        {
                            left /= length;
                            right /= length;
                        }
                        sum += left * right;
                    }
                    matrix[row * 6 + col] = sum;
                }
            }

            Span<double> eigenvalues = stackalloc double[6];
            SymmetricEigen6.Decompose(matrix, eigenvalues);

            double maximum = Math.Max(eigenvalues[0], Tolerances.EigenvalueFloor);
            double minimum = Math.Max(eigenvalues[5], Tolerances.EigenvalueFloor);
            double kappa = Math.Sqrt(maximum / minimum);
            conditionNumber = double.IsNaN(kappa) || kappa > Tolerances.ConditionNumberMaximum
                ? Tolerances.ConditionNumberMaximum
                : kappa;

            double logSum = 0d;
            for (int i = 0; i < 6; i++)
            {
                double eigenvalue = eigenvalues[i];
                if (eigenvalue <= Tolerances.EigenvalueFloor) return 0d;
                logSum += Math.Log(eigenvalue);
            }
            return Math.Exp(0.5d * logSum);
        }
    }
}
