using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;

namespace RoboSim.Robot.Motion.Internal
{
    /// <summary>Geometric path parameterized by a normalized arc parameter u in [0, 1].</summary>
    internal interface ICartesianPath
    {
        /// <summary>Pose at normalized arc length <paramref name="u"/>.</summary>
        Pose PoseAt(double u);

        /// <summary>Translational path rate in meters per unit u (m).</summary>
        double LinearRatePerUnit { get; }

        /// <summary>Maximum angular path rate in radians per unit u (rad).</summary>
        double AngularRatePerUnit { get; }
    }

    /// <summary>Straight line with SLERP orientation.</summary>
    internal sealed class LinearPath : ICartesianPath
    {
        private readonly Double3 _position;
        private readonly Double3 _deltaPosition;
        private readonly QuaternionD _startRotation;
        private readonly QuaternionD _endRotation;

        internal LinearPath(Pose from, Pose to)
        {
            _position = from.Position;
            _deltaPosition = to.Position - from.Position;
            _startRotation = from.Rotation;
            _endRotation = to.Rotation;
            LinearRatePerUnit = _deltaPosition.Length;
            AngularRatePerUnit = RotationMath.AngleBetween(from.Rotation, to.Rotation);
        }

        /// <inheritdoc/>
        public double LinearRatePerUnit { get; }

        /// <inheritdoc/>
        public double AngularRatePerUnit { get; }

        /// <inheritdoc/>
        public Pose PoseAt(double u)
        {
            Double3 position = _position + _deltaPosition * u;
            QuaternionD rotation = QuaternionD.Slerp(_startRotation, _endRotation, u);
            return new Pose(position, rotation);
        }
    }

    /// <summary>Circular arc through start, via and end poses (M03 §4.3).</summary>
    internal sealed class CircularPath : ICartesianPath
    {
        private readonly Double3 _center;
        private readonly Double3 _basis1;
        private readonly Double3 _basis2;
        private readonly double _radius;
        private readonly double _startAngle;
        private readonly double _sweep;
        private readonly double _viaFraction;
        private readonly QuaternionD _startRotation;
        private readonly QuaternionD _viaRotation;
        private readonly QuaternionD _endRotation;

        private CircularPath(
            Double3 center,
            Double3 basis1,
            Double3 basis2,
            double radius,
            double startAngle,
            double sweep,
            double viaFraction,
            QuaternionD startRotation,
            QuaternionD viaRotation,
            QuaternionD endRotation)
        {
            _center = center;
            _basis1 = basis1;
            _basis2 = basis2;
            _radius = radius;
            _startAngle = startAngle;
            _sweep = sweep;
            _viaFraction = viaFraction;
            _startRotation = startRotation;
            _viaRotation = viaRotation;
            _endRotation = endRotation;
            LinearRatePerUnit = radius * sweep;

            double firstRate = viaFraction > Tolerances.MotionAngle
                ? RotationMath.AngleBetween(startRotation, viaRotation) / viaFraction
                : 0d;
            double secondRate = (1d - viaFraction) > Tolerances.MotionAngle
                ? RotationMath.AngleBetween(viaRotation, endRotation) / (1d - viaFraction)
                : 0d;
            AngularRatePerUnit = Math.Max(firstRate, secondRate);
        }

        /// <inheritdoc/>
        public double LinearRatePerUnit { get; }

        /// <inheritdoc/>
        public double AngularRatePerUnit { get; }

        /// <summary>
        /// Builds the arc. Returns <see cref="ErrorCodes.M3Collinear"/> when the three points do
        /// not define a circle.
        /// </summary>
        internal static Result<CircularPath> Create(Pose from, Pose via, Pose to)
        {
            if (!from.IsFinite || !via.IsFinite || !to.IsFinite)
            {
                return Result<CircularPath>.Fail(ErrorCodes.M3InvalidParameters,
                    "Circular motion poses must be finite.");
            }

            Double3 origin = from.Position;
            Double3 first = via.Position - origin;
            Double3 second = to.Position - origin;
            Double3 normal = Double3.Cross(first, second);
            double area = normal.Length;
            if (area <= Tolerances.MotionCollinearArea)
            {
                return Result<CircularPath>.Fail(ErrorCodes.M3Collinear,
                    "Circular motion requires three non-collinear points.");
            }

            double firstLength = first.Length;
            if (firstLength <= Tolerances.MotionDistance)
            {
                return Result<CircularPath>.Fail(ErrorCodes.M3Collinear,
                    "Circular motion requires the start and via points to be distinct.");
            }

            Double3 planeNormal = normal / area;
            Double3 basis1 = first / firstLength;
            Double3 basis2 = Double3.Cross(planeNormal, basis1);

            double endX = Double3.Dot(second, basis1);
            double endY = Double3.Dot(second, basis2);
            if (Math.Abs(endY) <= Tolerances.MotionCollinearArea)
            {
                return Result<CircularPath>.Fail(ErrorCodes.M3Collinear,
                    "Circular motion points are collinear within tolerance.");
            }

            double centerX = 0.5 * firstLength;
            double centerY = (endX * endX + endY * endY - firstLength * endX) / (2d * endY);

            Double3 center = origin + basis1 * centerX + basis2 * centerY;
            double radius = Math.Sqrt(centerX * centerX + centerY * centerY);

            Double3 viaRelative = via.Position - center;
            double startAngle = Math.Atan2(-centerY, -centerX);
            double viaAngle = Math.Atan2(
                Double3.Dot(viaRelative, basis2), Double3.Dot(viaRelative, basis1));
            double endAngle = Math.Atan2(endY - centerY, endX - centerX);

            double firstSweep = WrapPositive(viaAngle - startAngle);
            double secondSweep = WrapPositive(endAngle - viaAngle);
            double sweep = firstSweep + secondSweep;
            if (!(sweep > 0d) || sweep > AngleMath.TwoPi + 1e-9)
            {
                return Result<CircularPath>.Fail(ErrorCodes.M3Collinear,
                    "Circular motion points are degenerate.");
            }

            double viaFraction = firstSweep / sweep;
            QuaternionD viaRotation = via.Rotation;
            QuaternionD startRotation = from.Rotation;
            QuaternionD endRotation = to.Rotation;

            // A via point on an endpoint carries no usable orientation information for its
            // segment; keep the orientation continuous by ignoring it.
            if (viaFraction <= Tolerances.MotionAngle)
            {
                viaRotation = startRotation;
            }
            else if (1d - viaFraction <= Tolerances.MotionAngle)
            {
                viaRotation = endRotation;
            }

            return Result<CircularPath>.Ok(new CircularPath(
                center,
                basis1,
                basis2,
                radius,
                startAngle,
                sweep,
                viaFraction,
                startRotation,
                viaRotation,
                endRotation));
        }

        /// <inheritdoc/>
        public Pose PoseAt(double u)
        {
            double angle = _startAngle + _sweep * u;
            Double3 position = _center
                               + _basis1 * (_radius * Math.Cos(angle))
                               + _basis2 * (_radius * Math.Sin(angle));

            QuaternionD rotation;
            if (u <= _viaFraction)
            {
                double fraction = _viaFraction > Tolerances.MotionAngle
                    ? u / _viaFraction
                    : 1d;
                rotation = QuaternionD.Slerp(_startRotation, _viaRotation, fraction);
            }
            else
            {
                double remaining = 1d - _viaFraction;
                double fraction = remaining > Tolerances.MotionAngle
                    ? (u - _viaFraction) / remaining
                    : 1d;
                rotation = QuaternionD.Slerp(_viaRotation, _endRotation, fraction);
            }

            return new Pose(position, rotation);
        }

        private static double WrapPositive(double angle)
        {
            double wrapped = angle - AngleMath.TwoPi * Math.Floor(angle / AngleMath.TwoPi);
            if (wrapped < 0d)
            {
                wrapped += AngleMath.TwoPi;
            }
            return wrapped;
        }
    }

    /// <summary>Rotation helpers shared by motion paths.</summary>
    internal static class RotationMath
    {
        /// <summary>
        /// Shortest-arc angle between two orientations (rad), in [0, pi]. Uses the relative
        /// quaternion so the result is stable near identity (unlike acos of a dot product).
        /// </summary>
        internal static double AngleBetween(QuaternionD a, QuaternionD b)
        {
            QuaternionD delta = a.Conjugate * b;
            if (delta.W < 0d)
            {
                delta = new QuaternionD(-delta.X, -delta.Y, -delta.Z, -delta.W);
            }

            double vectorNorm = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z);
            return 2d * Math.Atan2(vectorNorm, delta.W);
        }
    }
}
