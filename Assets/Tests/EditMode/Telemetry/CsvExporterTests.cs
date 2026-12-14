using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;

namespace RoboSim.Tests.EditMode.Telemetry
{
    /// <summary>
    /// CSV export acceptance cases U-01/U-02/U-03/U-04/U-08/U-09/U-10 and D-01 (M08 §9).
    /// </summary>
    public sealed class CsvExporterTests
    {
        private const int StepsPerSecond = 240;
        private const int SampleEveryNSteps = 4;
        private const double DeltaTime = 1d / StepsPerSecond;
        private const string ExpectedHeader =
            "time_s,frame_index,robot_id," +
            "joint_1_deg,joint_2_deg,joint_3_deg,joint_4_deg,joint_5_deg,joint_6_deg," +
            "joint_vel_1_deg_s,joint_vel_2_deg_s,joint_vel_3_deg_s,joint_vel_4_deg_s,joint_vel_5_deg_s,joint_vel_6_deg_s," +
            "joint_torque_1_nm,joint_torque_2_nm,joint_torque_3_nm,joint_torque_4_nm,joint_torque_5_nm,joint_torque_6_nm," +
            "tcp_x_mm,tcp_y_mm,tcp_z_mm,tcp_rx_deg,tcp_ry_deg,tcp_rz_deg," +
            "cycle_time_s,cycle_id,flags";

        private static readonly ExportMetadata Metadata = new ExportMetadata(
            "ABB_IRB1200_5_09", StepsPerSecond, SampleEveryNSteps, "1.0.0", "none",
            false, new Double3(0d, 0d, -9.81d));

        /// <summary>U-01/U-04: 1000 samples produce a BOM, three comment lines, header and 1000 rows.</summary>
        [Test]
        public void Export_1000Samples_WritesBomHeaderAnd30Columns()
        {
            using (var temp = new TempExport())
            {
                string path = temp.Write(MakeSamples(1000)).Value;
                byte[] bytes = File.ReadAllBytes(path);

                Assert.That(bytes[0], Is.EqualTo(0xEF));
                Assert.That(bytes[1], Is.EqualTo(0xBB));
                Assert.That(bytes[2], Is.EqualTo(0xBF));

                string[] lines = File.ReadAllLines(path);
                Assert.That(lines[0], Is.EqualTo("# robot_model=ABB_IRB1200_5_09"));
                Assert.That(lines[1], Is.EqualTo("# steps_per_second=240 sample_every=4 sim_version=1.0.0 degraded=none"));
                Assert.That(lines[2], Is.EqualTo("# friction_enabled=false gravity=0,0,-9.81"));
                Assert.That(lines[3], Is.EqualTo(ExpectedHeader));
                Assert.That(lines[3].Split(',').Length, Is.EqualTo(30));
                Assert.That(lines.Length - 4, Is.EqualTo(1000));
            }
        }

        /// <summary>D-01: two exports of identical input are byte-identical (content, not file name).</summary>
        [Test]
        public void Export_TwiceSameInput_IsByteIdentical()
        {
            IReadOnlyList<TelemetrySample> samples = MakeSamples(64);
            byte[] first = new CsvExporter().ExportToBytes(samples, Metadata, new TelemetryOptions());
            byte[] second = new CsvExporter().ExportToBytes(samples, Metadata, new TelemetryOptions());

            Assert.That(first, Is.EqualTo(second));
            Assert.That(Sha256(first), Is.EqualTo(Sha256(second)));

            using (var firstFile = new TempExport())
            using (var secondFile = new TempExport())
            {
                string pathA = firstFile.Write(samples).Value;
                string pathB = secondFile.Write(samples).Value;
                Assert.That(File.ReadAllBytes(pathA), Is.EqualTo(File.ReadAllBytes(pathB)));
            }
        }

        /// <summary>U-03: a German host culture still produces '.' as the decimal separator.</summary>
        [Test]
        public void Export_UnderGermanCulture_UsesDotDecimal()
        {
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                using (var temp = new TempExport())
                {
                    string text = File.ReadAllText(temp.Write(MakeSamples(1)).Value);
                    Assert.That(text, Does.Contain("0.016667"));
                    Assert.That(text, Does.Not.Contain("0,016667"));
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        /// <summary>U-09: a value that rounds to zero is never emitted as negative zero.</summary>
        [Test]
        public void Export_NegativeZero_RendersAsZero()
        {
            var sample = new TelemetrySample(
                0.016666666666666666d, 4, 1,
                new JointVector(-1e-12d, 0d, 0d, 0d, 0d, 0d),
                JointVector.Zero, JointVector.Zero, Pose.Identity, 0d, 0, SampleFlags.None);

            using (var temp = new TempExport())
            {
                string text = File.ReadAllText(temp.Write(new[] { sample }).Value);
                Assert.That(text, Does.Not.Contain("-0.0000"));
                Assert.That(text, Does.Not.Contain("-0.000"));
            }
        }

        /// <summary>U-09: NaN/Infinity become empty fields; no scientific notation or NaN literal.</summary>
        [Test]
        public void Export_NonFiniteValues_RenderEmptyFields()
        {
            var sample = new TelemetrySample(
                double.NaN, 4, 1,
                new JointVector(double.PositiveInfinity, 0d, 0d, 0d, 0d, 0d),
                JointVector.Zero,
                new JointVector(double.NaN, 0d, 0d, 0d, 0d, 0d),
                new Pose(new Double3(double.NaN, 0d, 0d), QuaternionD.Identity),
                double.PositiveInfinity, 0, SampleFlags.None);

            using (var temp = new TempExport())
            {
                string text = File.ReadAllText(temp.Write(new[] { sample }).Value);
                Assert.That(text, Does.Not.Contain("NaN"));
                Assert.That(text, Does.Not.Contain("Infinity"));
                Assert.That(text, Does.Not.Contain("E+"));

                string[] fields = text.Split(new[] { "\r\n" }, StringSplitOptions.None)[4].Split(',');
                Assert.That(fields[0], Is.Empty);    // time_s
                Assert.That(fields[3], Is.Empty);    // joint_1_deg
                Assert.That(fields[15], Is.Empty);   // joint_torque_1_nm
                Assert.That(fields[21], Is.Empty);   // tcp_x_mm
                Assert.That(fields[27], Is.Empty);   // cycle_time_s
            }
        }

        /// <summary>U-09: disabled items emit empty strings but keep all 30 columns and no comment lines.</summary>
        [Test]
        public void Export_DisabledColumns_StillEmit30Fields()
        {
            var options = new TelemetryOptions
            {
                RecordTorque = false,
                RecordTcpPose = false,
                RecordCycleTime = false,
                IncludeHeaderComment = false
            };

            using (var temp = new TempExport())
            {
                string path = temp.Write(MakeSamples(1), options).Value;
                string[] lines = File.ReadAllLines(path);
                Assert.That(lines.Length, Is.EqualTo(2));

                string[] fields = lines[1].Split(',');
                Assert.That(fields.Length, Is.EqualTo(30));
                for (int column = 15; column <= 26; column++)
                {
                    Assert.That(fields[column], Is.Empty, "column " + column);
                }
                Assert.That(fields[27], Is.Empty);
                Assert.That(fields[29], Is.EqualTo("1"));
            }
        }

        /// <summary>U-02: frame_index advances by N and time_s by N×Δt (within F6 precision).</summary>
        [Test]
        public void Export_SampleInterval_MatchesFixedStep()
        {
            IReadOnlyList<TelemetrySample> samples = MakeSamples(32);
            using (var temp = new TempExport())
            {
                string[] rows = File.ReadAllLines(temp.Write(samples).Value);
                for (int index = 5; index < rows.Length; index++)
                {
                    string[] previous = rows[index - 1].Split(',');
                    string[] current = rows[index].Split(',');
                    double deltaTime = double.Parse(current[0], CultureInfo.InvariantCulture)
                                       - double.Parse(previous[0], CultureInfo.InvariantCulture);
                    long deltaFrame = long.Parse(current[1], CultureInfo.InvariantCulture)
                                      - long.Parse(previous[1], CultureInfo.InvariantCulture);

                    Assert.That(deltaFrame, Is.EqualTo(SampleEveryNSteps));
                    Assert.That(deltaTime, Is.EqualTo(SampleEveryNSteps * DeltaTime).Within(1e-6));
                }
            }
        }

        /// <summary>U-10: frame_index is strictly increasing and consistent with time_s × 240.</summary>
        [Test]
        public void Export_FrameIndex_TracksSimulatedTime()
        {
            using (var temp = new TempExport())
            {
                string[] rows = File.ReadAllLines(temp.Write(MakeSamples(256)).Value);
                long previousFrame = -1;
                for (int index = 4; index < rows.Length; index++)
                {
                    string[] fields = rows[index].Split(',');
                    double time = double.Parse(fields[0], CultureInfo.InvariantCulture);
                    long frame = long.Parse(fields[1], CultureInfo.InvariantCulture);

                    Assert.That(frame, Is.GreaterThan(previousFrame));
                    Assert.That(Math.Abs(frame - time * StepsPerSecond), Is.LessThan(1e-3));
                    previousFrame = frame;
                }
            }
        }

        /// <summary>U-08: 200 000 rows stream to disk within the performance budget.</summary>
        [Test]
        public void Export_200kRows_StreamsWithinBudget()
        {
            IReadOnlyList<TelemetrySample> samples = MakeSamples(200000);
            using (var temp = new TempExport())
            {
                var stopwatch = Stopwatch.StartNew();
                string path = temp.Write(samples).Value;
                stopwatch.Stop();

                int rows = 0;
                using (var reader = new StreamReader(path, new UTF8Encoding(true)))
                {
                    for (int skip = 0; skip < 4; skip++) reader.ReadLine(); // 3 comments + header
                    while (reader.ReadLine() != null) rows++;
                }

                Assert.That(rows, Is.EqualTo(200000));
                Assert.That(stopwatch.Elapsed.TotalSeconds, Is.LessThan(2.0),
                    "M08 §9.3 requires 200k rows in under 2 s.");
            }
        }

        /// <summary>Unit conversion and Z-Y-X RPY extraction round-trip through the CSV.</summary>
        [Test]
        public void Export_PoseAndJoints_UseExportUnits()
        {
            var pose = new Pose(
                new Double3(0.4d, -0.2d, 0.9d),
                QuaternionD.FromAxisAngle(new Double3(0d, 0d, 1d), Math.PI / 2d));
            var sample = new TelemetrySample(
                0.016666666666666666d, 4, 1,
                new JointVector(0d, -Math.PI / 6d, Math.PI / 3d, 0d, 0d, 0d),
                JointVector.Zero, JointVector.Zero, pose, 0.25d, 7, SampleFlags.TorqueValid);

            using (var temp = new TempExport())
            {
                string[] fields = File.ReadAllLines(temp.Write(new[] { sample }).Value)[4].Split(',');
                Assert.That(fields.Length, Is.EqualTo(30));
                Assert.That(fields[4], Is.EqualTo("-30.0000"));   // J2 rad -> deg
                Assert.That(fields[5], Is.EqualTo("60.0000"));    // J3 rad -> deg
                Assert.That(fields[21], Is.EqualTo("400.000"));   // x m -> mm
                Assert.That(fields[23], Is.EqualTo("900.000"));   // z m -> mm
                Assert.That(fields[24], Is.EqualTo("0.0000"));    // roll
                Assert.That(fields[25], Is.EqualTo("0.0000"));    // pitch
                Assert.That(fields[26], Is.EqualTo("90.0000"));   // yaw
                Assert.That(fields[27], Is.EqualTo("0.2500"));
                Assert.That(fields[28], Is.EqualTo("7"));
                Assert.That(fields[29], Is.EqualTo("1"));         // TorqueValid
            }
        }

        private static IReadOnlyList<TelemetrySample> MakeSamples(int count)
        {
            var samples = new TelemetrySample[count];
            for (int index = 0; index < count; index++)
            {
                long frame = (index + 1) * SampleEveryNSteps;
                samples[index] = new TelemetrySample(
                    frame * DeltaTime, frame, 1,
                    new JointVector(0d, -Math.PI / 6d, Math.PI / 3d, 0d, Math.PI * 2d / 9d, 0d),
                    JointVector.Zero,
                    new JointVector(1.25d, -2.5d, 3.75d, 0d, 0d, 0d),
                    new Pose(new Double3(0.4d, -0.2d, 0.9d), QuaternionD.Identity),
                    0.25d, 7, SampleFlags.TorqueValid);
            }
            return samples;
        }

        private static string Sha256(byte[] bytes)
        {
            using (var algorithm = SHA256.Create())
            {
                var builder = new StringBuilder(64);
                foreach (byte value in algorithm.ComputeHash(bytes))
                {
                    builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                }
                return builder.ToString();
            }
        }

        /// <summary>Temporary export folder removed on disposal.</summary>
        private sealed class TempExport : IDisposable
        {
            /// <summary>Creates an isolated temporary folder under the system temp path.</summary>
            public TempExport()
            {
                Folder = Path.Combine(Path.GetTempPath(), "m8-csv-" + Guid.NewGuid().ToString("N"));
            }

            /// <summary>Absolute path of the isolated folder.</summary>
            public string Folder { get; }

            /// <summary>Exports samples into the isolated folder.</summary>
            public Result<string> Write(
                IReadOnlyList<TelemetrySample> samples,
                TelemetryOptions options = null)
            {
                return new CsvExporter().Export(
                    samples, Metadata, options ?? new TelemetryOptions(), Folder, "telemetry");
            }

            /// <inheritdoc/>
            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup; a locked temp file must not fail the test.
                }
                catch (UnauthorizedAccessException)
                {
                    // Best-effort cleanup.
                }
            }
        }
    }
}
