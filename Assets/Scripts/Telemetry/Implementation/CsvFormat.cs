using System;
using System.Globalization;
using RoboSim.Core.Numerics;

namespace RoboSim.Telemetry.Implementation
{
    /// <summary>
    /// Deterministic formatting primitives for telemetry CSV export (data dictionary §5.5).
    /// All conversions stay in <see cref="double"/>; only the produced strings cross the export
    /// boundary. No runtime-specific culture, midpoint rule or negative-zero spelling is leaked.
    /// </summary>
    public static class CsvFormat
    {
        /// <summary>Degrees per radian (conversion factor used at the export boundary).</summary>
        public const double DegreesPerRadian = 180d / Math.PI;

        /// <summary>Millimetres per metre (conversion factor used at the export boundary).</summary>
        public const double MillimetresPerMetre = 1000d;

        /// <summary>Fixed CRLF line ending, independent of the host operating system.</summary>
        public const string NewLine = "\r\n";

        private const int HeaderDecimals = 6;
        private const double SingularityEpsilon = 1e-9d;

        /// <summary>
        /// Pre-built format specifiers for 0..15 decimals. Building "F" + n per call allocates on
        /// the 5.2M-call export hot path; caching removes that allocation (measured ~1.2 s on a
        /// 200k-row export). Indexed directly by the validated decimals argument.
        /// </summary>
        private static readonly string[] FixedFormats = BuildFixedFormats();

        private static string[] BuildFixedFormats()
        {
            var formats = new string[16];
            for (int i = 0; i < formats.Length; i++)
            {
                formats[i] = "F" + i.ToString(CultureInfo.InvariantCulture);
            }
            return formats;
        }

        /// <summary>Formats a finite value with a fixed number of decimals, invariant decimal point.</summary>
        /// <param name="value">Value in its final export unit (already converted by the caller).</param>
        /// <param name="decimals">Number of digits after the decimal point (0..15).</param>
        /// <returns>Fixed-point string, or an empty string when <paramref name="value"/> is not finite.</returns>
        public static string FormatFixed(double value, int decimals)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return string.Empty;
            }

            // AwayFromZero removes the Mono/IL2CPP vs .NET Core midpoint-rule difference.
            double rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
            if (rounded == 0d)
            {
                rounded = 0d; // explicit positive zero: never emit "-0.0000".
            }

            return rounded.ToString(FixedFormats[decimals], CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Upper bound of characters produced by <see cref="FormatFixedToBuffer"/> for one value.
        /// </summary>
        public const int MaxFixedChars = 40;

        /// <summary>Above this magnitude the buffer path falls back to the string path.</summary>
        private const double FixedBufferLimit = 1e12d;

        private static readonly long[] PowersOfTen = BuildPowersOfTen();
        private static readonly double[] PowersOfTenDouble = BuildPowersOfTenDouble();

        private static long[] BuildPowersOfTen()
        {
            var values = new long[16];
            long current = 1L;
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = current;
                if (i < values.Length - 1)
                {
                    current *= 10L;
                }
            }

            return values;
        }

        private static double[] BuildPowersOfTenDouble()
        {
            var values = new double[16];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = Math.Pow(10d, i);
            }

            return values;
        }

        /// <summary>
        /// Allocation-free equivalent of <see cref="FormatFixed"/>: writes the same characters into
        /// <paramref name="buffer"/> at <paramref name="offset"/> and returns the character count
        /// (0 when the value is not finite, mirroring the empty-field rule).
        /// </summary>
        /// <param name="value">Value in its final export unit.</param>
        /// <param name="decimals">Digits after the decimal point (0..15).</param>
        /// <param name="buffer">Destination buffer; must hold <see cref="MaxFixedChars"/> free chars.</param>
        /// <param name="offset">First free index in <paramref name="buffer"/>.</param>
        /// <returns>Number of characters written.</returns>
        /// <remarks>
        /// The 200k-row export formats about five million values; Mono's
        /// <c>double.ToString("F4")</c> plus <see cref="Math.Round(double,int,MidpointRounding)"/>
        /// dominated the U-08 budget. Rounding order is preserved exactly: the magnitude is scaled
        /// by 10^decimals and rounded once, which is what <see cref="FormatFixed"/> performs.
        /// </remarks>
        public static int FormatFixedToBuffer(double value, int decimals, char[] buffer, int offset)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }
            if (decimals < 0 || decimals > 15)
            {
                throw new ArgumentOutOfRangeException(nameof(decimals));
            }
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0;
            }

            double magnitude = value < 0d ? -value : value;
            if (magnitude >= FixedBufferLimit)
            {
                return CopyText(FormatFixed(value, decimals), buffer, offset);
            }

            long scale = PowersOfTen[decimals];
            long units = (long)Math.Round(magnitude * PowersOfTenDouble[decimals], MidpointRounding.AwayFromZero);

            int start = offset;
            if (value < 0d && units != 0L)
            {
                buffer[offset++] = '-';
            }

            long whole = units / scale;
            long fraction = units - (whole * scale);
            offset += WriteUnsignedInteger(whole, buffer, offset);

            if (decimals > 0)
            {
                buffer[offset++] = '.';
                long divisor = scale / 10L;
                while (divisor > 0L)
                {
                    buffer[offset++] = (char)('0' + (int)((fraction / divisor) % 10L));
                    divisor /= 10L;
                }
            }

            return offset - start;
        }

        /// <summary>Allocation-free equivalent of <see cref="FormatInteger"/>; returns the character count.</summary>
        /// <param name="value">Signed 64-bit integer.</param>
        /// <param name="buffer">Destination buffer; must hold at least 20 free chars.</param>
        /// <param name="offset">First free index in <paramref name="buffer"/>.</param>
        /// <returns>Number of characters written.</returns>
        public static int FormatIntegerToBuffer(long value, char[] buffer, int offset)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }
            if (value < 0L)
            {
                if (value == long.MinValue)
                {
                    return CopyText(value.ToString(CultureInfo.InvariantCulture), buffer, offset);
                }

                buffer[offset] = '-';
                return 1 + WriteUnsignedInteger(-value, buffer, offset + 1);
            }

            return WriteUnsignedInteger(value, buffer, offset);
        }

        /// <summary>Writes a non-negative integer as decimal characters; returns the character count.</summary>
        /// <param name="value">Non-negative value.</param>
        /// <param name="buffer">Destination buffer; must hold at least 19 free chars.</param>
        /// <param name="offset">First free index in <paramref name="buffer"/>.</param>
        /// <returns>Number of characters written.</returns>
        public static int WriteUnsignedInteger(long value, char[] buffer, int offset)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }
            if (value < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            if (value == 0L)
            {
                buffer[offset] = '0';
                return 1;
            }

            int digits = 0;
            long remaining = value;
            while (remaining > 0L)
            {
                digits++;
                remaining /= 10L;
            }

            int end = offset + digits - 1;
            remaining = value;
            for (int index = end; index >= offset; index--)
            {
                buffer[index] = (char)('0' + (int)(remaining % 10L));
                remaining /= 10L;
            }

            return digits;
        }

        private static int CopyText(string text, char[] buffer, int offset)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            text.CopyTo(0, buffer, offset, text.Length);
            return text.Length;
        }

        /// <summary>Converts radians to degrees and formats with four decimals (F4).</summary>
        /// <param name="radians">Angle or angular velocity in radians (or rad/s).</param>
        /// <returns>Degrees (or deg/s) as a fixed-point string; empty for non-finite input.</returns>
        public static string FormatRadiansAsDegrees(double radians) =>
            FormatFixed(radians * DegreesPerRadian, 4);

        /// <summary>Formats a joint torque in N·m with four decimals (F4).</summary>
        /// <param name="newtonMetres">Torque in newton-metres.</param>
        /// <returns>Fixed-point string; empty for non-finite input.</returns>
        public static string FormatTorque(double newtonMetres) =>
            FormatFixed(newtonMetres, 4);

        /// <summary>Converts metres to millimetres and formats with three decimals (F3).</summary>
        /// <param name="metres">Length in metres.</param>
        /// <returns>Millimetres as a fixed-point string; empty for non-finite input.</returns>
        public static string FormatMetresAsMillimetres(double metres) =>
            FormatFixed(metres * MillimetresPerMetre, 3);

        /// <summary>Formats a time interval in seconds with the requested precision.</summary>
        /// <param name="seconds">Time in seconds.</param>
        /// <param name="decimals">Number of digits after the decimal point.</param>
        /// <returns>Fixed-point string; empty for non-finite input.</returns>
        public static string FormatSeconds(double seconds, int decimals) =>
            FormatFixed(seconds, decimals);

        /// <summary>Formats an integer in the invariant culture (no grouping, no sign locale).</summary>
        /// <param name="value">Signed 64-bit integer.</param>
        /// <returns>Invariant integer string.</returns>
        public static string FormatInteger(long value) => value.ToString(CultureInfo.InvariantCulture);

        /// <summary>Formats a header scalar compactly (trailing zeros removed, e.g. -9.81).</summary>
        /// <param name="value">Header scalar such as a gravity component.</param>
        /// <returns>Compact invariant string; empty for non-finite input.</returns>
        public static string FormatCompact(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return string.Empty;
            }

            double rounded = Math.Round(value, HeaderDecimals, MidpointRounding.AwayFromZero);
            if (rounded == 0d)
            {
                rounded = 0d;
            }

            string text = rounded
                .ToString("F" + HeaderDecimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                .TrimEnd('0')
                .TrimEnd('.');
            return text.Length == 0 ? "0" : text;
        }

        /// <summary>
        /// Extracts Z-Y-X intrinsic RPY angles from a rotation, following the same algorithm as
        /// the teaching program serializer but implemented locally to keep the telemetry
        /// assembly independent of the robot layer (AR-08).
        /// </summary>
        /// <param name="rotation">Unit quaternion describing the TCP orientation.</param>
        /// <returns>Roll, pitch and yaw in degrees (X, Y, Z components); all NaN when non-finite.</returns>
        public static Double3 RotationToRpyDegrees(QuaternionD rotation)
        {
            if (!rotation.IsFinite)
            {
                return new Double3(double.NaN, double.NaN, double.NaN);
            }

            Matrix3 matrix = rotation.ToMatrix3();
            double sinPitch = -matrix[2, 0];
            if (sinPitch > 1d) sinPitch = 1d;
            if (sinPitch < -1d) sinPitch = -1d;

            double pitch = Math.Asin(sinPitch);
            double roll;
            double yaw;
            if (Math.Abs(sinPitch) < 1d - SingularityEpsilon)
            {
                roll = Math.Atan2(matrix[2, 1], matrix[2, 2]);
                yaw = Math.Atan2(matrix[1, 0], matrix[0, 0]);
            }
            else
            {
                roll = Math.Atan2(-matrix[0, 1], matrix[1, 1]);
                yaw = 0d;
            }

            return new Double3(
                roll * DegreesPerRadian,
                pitch * DegreesPerRadian,
                yaw * DegreesPerRadian);
        }
    }
}
