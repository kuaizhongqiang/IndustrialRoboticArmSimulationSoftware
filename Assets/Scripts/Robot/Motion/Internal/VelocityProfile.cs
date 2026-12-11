using System;
using System.Collections.Generic;
using RoboSim.Robot.Motion.Abstractions;

namespace RoboSim.Robot.Motion.Internal
{
    /// <summary>One constant-jerk segment of a velocity profile.</summary>
    internal readonly struct ProfileSegment
    {
        internal readonly double StartTime;
        internal readonly double StartPosition;
        internal readonly double StartVelocity;
        internal readonly double StartAcceleration;
        internal readonly double Jerk;
        internal readonly double Duration;

        internal ProfileSegment(
            double startTime,
            double startPosition,
            double startVelocity,
            double startAcceleration,
            double jerk,
            double duration)
        {
            StartTime = startTime;
            StartPosition = startPosition;
            StartVelocity = startVelocity;
            StartAcceleration = startAcceleration;
            Jerk = jerk;
            Duration = duration;
        }

        internal double EndTime => StartTime + Duration;

        internal void Evaluate(double localTime, out double position, out double velocity, out double acceleration)
        {
            double t2 = localTime * localTime;
            double t3 = t2 * localTime;
            position = StartPosition
                       + StartVelocity * localTime
                       + 0.5 * StartAcceleration * t2
                       + Jerk * t3 / 6.0;
            velocity = StartVelocity + StartAcceleration * localTime + 0.5 * Jerk * t2;
            acceleration = StartAcceleration + Jerk * localTime;
        }
    }

    /// <summary>
    /// Time-parameterized normalized distance profile. The path parameter is normalized to
    /// [0, 1]; <see cref="Evaluate"/> returns position, velocity and acceleration in those units.
    /// </summary>
    internal sealed class VelocityProfile
    {
        private const double LimitEpsilon = 1e-12;

        private readonly ProfileSegment[] _segments;
        private readonly double _duration;
        private readonly double _distance;

        private VelocityProfile(ProfileSegment[] segments, double duration, double distance)
        {
            _segments = segments;
            _duration = duration;
            _distance = distance;
        }

        /// <summary>Zero-length profile; duration and distance are both zero.</summary>
        internal static VelocityProfile Empty => new VelocityProfile(Array.Empty<ProfileSegment>(), 0d, 0d);

        /// <summary>Total motion duration (s).</summary>
        internal double Duration => _duration;

        /// <summary>Planned distance in normalized path units (normally 1).</summary>
        internal double Distance => _distance;

        /// <summary>
        /// Builds a profile for a normalized distance. <paramref name="jerkFallback"/> is set when
        /// an S-curve request had a non-positive jerk limit and was downgraded to a trapezoid
        /// (M03 §4.4.4).
        /// </summary>
        internal static VelocityProfile Create(
            double distance,
            double maxVelocity,
            double maxAcceleration,
            double maxJerk,
            VelocityProfileKind kind,
            out bool jerkFallback,
            out bool shortDistance)
        {
            jerkFallback = false;
            shortDistance = false;
            if (distance <= 0d)
            {
                return Empty;
            }

            if (!(maxVelocity > 0d) || !(maxAcceleration > 0d) ||
                double.IsNaN(maxVelocity) || double.IsInfinity(maxVelocity) ||
                double.IsNaN(maxAcceleration) || double.IsInfinity(maxAcceleration))
            {
                throw new ArgumentOutOfRangeException(nameof(maxVelocity),
                    "Velocity and acceleration limits must be finite and positive.");
            }

            if (kind == VelocityProfileKind.SCurve && !(maxJerk > 0d))
            {
                kind = VelocityProfileKind.Trapezoid;
                jerkFallback = true;
            }

            if (kind == VelocityProfileKind.SCurve)
            {
                // M03 §4.4.4: below this distance neither ramp reaches a_max.
                shortDistance = distance < 2d * maxAcceleration * maxAcceleration * maxAcceleration
                                           / (maxJerk * maxJerk);
            }

            return kind == VelocityProfileKind.SCurve
                ? CreateSCurve(distance, maxVelocity, maxAcceleration, maxJerk)
                : CreateTrapezoid(distance, maxVelocity, maxAcceleration);
        }

        /// <summary>Evaluates position, velocity and acceleration at <paramref name="time"/> (s).</summary>
        internal void Evaluate(double time, out double position, out double velocity, out double acceleration)
        {
            if (_segments.Length == 0 || time <= 0d)
            {
                position = 0d;
                velocity = 0d;
                acceleration = 0d;
                return;
            }

            if (time >= _duration)
            {
                position = _distance;
                velocity = 0d;
                acceleration = 0d;
                return;
            }

            for (int i = 0; i < _segments.Length; i++)
            {
                ProfileSegment segment = _segments[i];
                if (time < segment.EndTime || i == _segments.Length - 1)
                {
                    segment.Evaluate(time - segment.StartTime, out position, out velocity, out acceleration);
                    return;
                }
            }

            position = _distance;
            velocity = 0d;
            acceleration = 0d;
        }

        private static VelocityProfile CreateTrapezoid(double distance, double maxVelocity, double maxAcceleration)
        {
            double accelerationDistance = maxVelocity * maxVelocity / (2d * maxAcceleration);
            double peakVelocity;
            double accelerationTime;
            double flatTime;

            if (2d * accelerationDistance >= distance)
            {
                peakVelocity = Math.Sqrt(maxAcceleration * distance);
                accelerationTime = peakVelocity / maxAcceleration;
                flatTime = 0d;
            }
            else
            {
                peakVelocity = maxVelocity;
                accelerationTime = maxVelocity / maxAcceleration;
                flatTime = (distance - 2d * accelerationDistance) / maxVelocity;
            }

            var segments = new List<ProfileSegment>(3);
            double time = 0d, position = 0d, velocity = 0d, acceleration = maxAcceleration;
            Append(segments, ref time, ref position, ref velocity, ref acceleration, accelerationTime, 0d);
            acceleration = 0d;
            Append(segments, ref time, ref position, ref velocity, ref acceleration, flatTime, 0d);
            acceleration = -maxAcceleration;
            Append(segments, ref time, ref position, ref velocity, ref acceleration, accelerationTime, 0d);

            return new VelocityProfile(segments.ToArray(), time, distance);
        }

        private static VelocityProfile CreateSCurve(
            double distance, double maxVelocity, double maxAcceleration, double maxJerk)
        {
            double peakVelocity;
            double flatTime;

            double fullDistance = AccelerationDecelerationDistance(maxVelocity, maxAcceleration, maxJerk);
            if (fullDistance <= distance)
            {
                peakVelocity = maxVelocity;
                flatTime = (distance - fullDistance) / peakVelocity;
            }
            else
            {
                peakVelocity = SolvePeakVelocity(distance, maxVelocity, maxAcceleration, maxJerk);
                flatTime = 0d;
            }

            if (peakVelocity <= LimitEpsilon)
            {
                return Empty;
            }

            double jerkTime;
            double constantAccelerationTime;
            if (peakVelocity <= maxAcceleration * maxAcceleration / maxJerk)
            {
                jerkTime = Math.Sqrt(peakVelocity / maxJerk);
                constantAccelerationTime = 0d;
            }
            else
            {
                jerkTime = maxAcceleration / maxJerk;
                constantAccelerationTime = peakVelocity / maxAcceleration - jerkTime;
            }

            var segments = new List<ProfileSegment>(7);
            double time = 0d, position = 0d, velocity = 0d, acceleration = 0d;

            // Acceleration half: jerk up, constant acceleration, jerk down.
            Append(segments, ref time, ref position, ref velocity, ref acceleration, jerkTime, maxJerk);
            Append(segments, ref time, ref position, ref velocity, ref acceleration, constantAccelerationTime, 0d);
            Append(segments, ref time, ref position, ref velocity, ref acceleration, jerkTime, -maxJerk);

            // Optional constant-velocity segment.
            Append(segments, ref time, ref position, ref velocity, ref acceleration, flatTime, 0d);

            // Deceleration half: jerk down, constant deceleration, jerk up.
            Append(segments, ref time, ref position, ref velocity, ref acceleration, jerkTime, -maxJerk);
            Append(segments, ref time, ref position, ref velocity, ref acceleration, constantAccelerationTime, 0d);
            Append(segments, ref time, ref position, ref velocity, ref acceleration, jerkTime, maxJerk);

            return new VelocityProfile(segments.ToArray(), time, distance);
        }

        /// <summary>
        /// Minimum distance needed to accelerate from rest to <paramref name="peak"/> and back to
        /// rest under the given acceleration and jerk limits (M03 §4.4.2).
        /// </summary>
        private static double AccelerationDecelerationDistance(double peak, double maxAcceleration, double maxJerk)
        {
            if (peak <= 0d)
            {
                return 0d;
            }

            double jerkTime;
            double constantAccelerationTime;
            if (peak <= maxAcceleration * maxAcceleration / maxJerk)
            {
                jerkTime = Math.Sqrt(peak / maxJerk);
                constantAccelerationTime = 0d;
            }
            else
            {
                jerkTime = maxAcceleration / maxJerk;
                constantAccelerationTime = peak / maxAcceleration - jerkTime;
            }

            // distance for the acceleration half is peak * accelerationTime / 2; accelerating
            // and decelerating need twice that amount (M03 §4.4.2).
            double accelerationTime = 2d * jerkTime + constantAccelerationTime;
            return peak * accelerationTime;
        }

        private static double SolvePeakVelocity(
            double distance, double maxVelocity, double maxAcceleration, double maxJerk)
        {
            double lower = 0d;
            double upper = maxVelocity;
            for (int i = 0; i < 60; i++)
            {
                double middle = 0.5 * (lower + upper);
                if (AccelerationDecelerationDistance(middle, maxAcceleration, maxJerk) < distance)
                {
                    lower = middle;
                }
                else
                {
                    upper = middle;
                }
            }
            return lower;
        }

        private static void Append(
            List<ProfileSegment> segments,
            ref double time,
            ref double position,
            ref double velocity,
            ref double acceleration,
            double duration,
            double jerk)
        {
            if (duration <= 0d)
            {
                return;
            }

            segments.Add(new ProfileSegment(time, position, velocity, acceleration, jerk, duration));

            double t2 = duration * duration;
            double t3 = t2 * duration;
            position += velocity * duration + 0.5 * acceleration * t2 + jerk * t3 / 6.0;
            velocity += acceleration * duration + 0.5 * jerk * t2;
            acceleration += jerk * duration;
            time += duration;
        }
    }
}
