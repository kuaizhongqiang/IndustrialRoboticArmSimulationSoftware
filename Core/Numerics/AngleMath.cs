using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>Deterministic angle helpers shared by inverse kinematics and limits.</summary>
    public static class AngleMath
    {
        /// <summary>Two pi.</summary>
        public const double TwoPi = 2d * Math.PI;

        /// <summary>Normalizes an angle to (-pi, pi].</summary>
        public static double Normalize(double angle)
        {
            double wrapped = angle - TwoPi * Math.Floor((angle + Math.PI) / TwoPi);
            // Map -pi to +pi so the interval is (-pi, pi].
            return wrapped <= -Math.PI ? Math.PI : wrapped;
        }

        /// <summary>Wraps an angle into [min, max] when a 2*pi representative exists.</summary>
        public static double NormalizeToRange(double angle, double min, double max)
        {
            double wrapped = angle - TwoPi * Math.Floor((angle - min) / TwoPi);
            while (wrapped > max && wrapped - TwoPi >= min)
            {
                wrapped -= TwoPi;
            }
            return wrapped;
        }

        /// <summary>
        /// Finds the 2*pi-equivalent of <paramref name="angle"/> that lies in [min,max]
        /// and is closest to <paramref name="current"/>. Ties pick the smaller angle.
        /// Returns false when no representative lies inside the limits.
        /// </summary>
        public static bool TryNearestLimitRepresentative(
            double angle, double current, double min, double max, out double result)
        {
            const double epsilon = 1e-12;
            int kMin = (int)Math.Ceiling((min - angle) / TwoPi - epsilon);
            int kMax = (int)Math.Floor((max - angle) / TwoPi + epsilon);
            if (kMin > kMax)
            {
                result = angle;
                return false;
            }

            bool found = false;
            double best = 0d;
            double bestDistance = double.PositiveInfinity;
            for (int k = kMin; k <= kMax; k++)
            {
                double candidate = angle + TwoPi * k;
                double distance = Math.Abs(candidate - current);
                if (distance < bestDistance - epsilon ||
                    (Math.Abs(distance - bestDistance) <= epsilon && candidate < best))
                {
                    best = candidate;
                    bestDistance = distance;
                    found = true;
                }
            }
            result = found ? best : angle;
            return found;
        }

        /// <summary>Clamps a cosine argument to [-1,1] so acos stays finite.</summary>
        public static double ClampUnit(double value) => value > 1d ? 1d : value < -1d ? -1d : value;
    }
}
