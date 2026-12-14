using System;
using System.Globalization;
using NUnit.Framework;
using RoboSim.Telemetry.Implementation;

namespace RoboSim.Tests.EditMode.Telemetry
{
    /// <summary>
    /// U-08 parity: the allocation-free buffer writer must reproduce the string-based formatter
    /// character for character. Without this pin, the faster export path could silently change the
    /// CSV bytes that the determinism gate compares.
    /// </summary>
    public sealed class CsvFormatParityTests
    {
        private static readonly int[] Decimals = { 0, 1, 3, 4, 6 };

        [Test]
        public void FormatFixedToBuffer_MatchesFormatFixed_OnBoundaryValues()
        {
            double[] values =
            {
                0d, -0d, 1e-9d, -1e-9d, 0.00005d, -0.00005d, 2.675d, -2.675d, 1.00005d,
                1234.56785d, -1234.56785d, 1e11d, -1e11d, 0.1d, 0.15d, 0.25d, 99999.99995d,
            };

            foreach (double value in values)
            {
                foreach (int decimals in Decimals)
                {
                    AssertParity(value, decimals);
                }
            }
        }

        [Test]
        public void FormatFixedToBuffer_MatchesFormatFixed_OnSampledGrid()
        {
            for (int step = -200000; step <= 200000; step += 7)
            {
                double value = step * 1e-3d;
                AssertParity(value, 4);
                AssertParity(value * CsvFormat.DegreesPerRadian, 4);
                AssertParity(value * CsvFormat.MillimetresPerMetre, 3);
            }
        }

        [Test]
        public void FormatFixedToBuffer_MatchesFormatFixed_OnRandomSamples()
        {
            var random = new Random(20261214);
            for (int index = 0; index < 100000; index++)
            {
                double value = (random.NextDouble() - 0.5d) * 2000d;
                AssertParity(value, 3);
                AssertParity(value, 4);
                AssertParity(value, 6);
            }
        }

        [Test]
        public void FormatFixedToBuffer_NonFinite_WritesNothing()
        {
            var buffer = new char[CsvFormat.MaxFixedChars];
            Assert.That(CsvFormat.FormatFixedToBuffer(double.NaN, 4, buffer, 0), Is.EqualTo(0));
            Assert.That(CsvFormat.FormatFixedToBuffer(double.PositiveInfinity, 4, buffer, 0), Is.EqualTo(0));
            Assert.That(CsvFormat.FormatFixedToBuffer(double.NegativeInfinity, 6, buffer, 0), Is.EqualTo(0));
        }

        [Test]
        public void FormatIntegerToBuffer_MatchesFormatInteger()
        {
            long[] values =
            {
                0L, 1L, -1L, 240L, -240L, 200000L, 123456789012345L, long.MaxValue, long.MinValue,
            };
            var buffer = new char[32];
            foreach (long value in values)
            {
                int length = CsvFormat.FormatIntegerToBuffer(value, buffer, 0);
                Assert.That(new string(buffer, 0, length), Is.EqualTo(CsvFormat.FormatInteger(value)),
                    "value=" + value.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static void AssertParity(double value, int decimals)
        {
            var buffer = new char[CsvFormat.MaxFixedChars];
            int length = CsvFormat.FormatFixedToBuffer(value, decimals, buffer, 0);
            string expected = CsvFormat.FormatFixed(value, decimals);

            Assert.That(new string(buffer, 0, length), Is.EqualTo(expected),
                "value=" + value.ToString("R", CultureInfo.InvariantCulture) + " decimals=" + decimals);
        }
    }
}
