using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Telemetry.Abstractions;

namespace RoboSim.Telemetry.Implementation
{
    /// <summary>
    /// Deterministic CSV serializer (data dictionary §5). Produces UTF-8 with BOM, CRLF line
    /// endings and exactly 30 invariant columns for every row, regardless of host culture.
    /// </summary>
    public sealed class CsvExporter : ICsvExporter
    {
        /// <summary>StreamWriter buffer size in bytes (64 KiB, M08 §5.5).</summary>
        private const int BufferSize = 65536;

        /// <summary>Fixed column order; never reordered (data dictionary §5.1).</summary>
        private const string ColumnHeader =
            "time_s,frame_index,robot_id," +
            "joint_1_deg,joint_2_deg,joint_3_deg,joint_4_deg,joint_5_deg,joint_6_deg," +
            "joint_vel_1_deg_s,joint_vel_2_deg_s,joint_vel_3_deg_s,joint_vel_4_deg_s,joint_vel_5_deg_s,joint_vel_6_deg_s," +
            "joint_torque_1_nm,joint_torque_2_nm,joint_torque_3_nm,joint_torque_4_nm,joint_torque_5_nm,joint_torque_6_nm," +
            "tcp_x_mm,tcp_y_mm,tcp_z_mm,tcp_rx_deg,tcp_ry_deg,tcp_rz_deg," +
            "cycle_time_s,cycle_id,flags";

        /// <inheritdoc/>
        public Result<string> Export(
            IReadOnlyList<TelemetrySample> samples,
            ExportMetadata metadata,
            TelemetryOptions options,
            string directory,
            string fileNamePrefix)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (samples == null)
            {
                return Result<string>.Fail(ErrorCodes.M8ExportFailed, "Telemetry samples are null.");
            }
            if (string.IsNullOrWhiteSpace(directory))
            {
                return Result<string>.Fail(ErrorCodes.M8ExportFailed, "Export directory is empty.");
            }
            if (options == null)
            {
                options = new TelemetryOptions();
            }

            try
            {
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string prefix = string.IsNullOrEmpty(fileNamePrefix) ? "telemetry" : fileNamePrefix;
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
                string fileName = UniqueName(directory, prefix + "_" + stamp);
                string path = Path.Combine(directory, fileName);

                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true), BufferSize))
                {
                    WriteDocument(writer, samples, metadata, options);
                }

                return Result<string>.Ok(path);
            }
            catch (Exception exception)
            {
                return Result<string>.Fail(ErrorCodes.M8ExportFailed, exception.Message);
            }
#else
            return Result<string>.Fail(ErrorCodes.M8ExportFailed, "Use ExportToBytes on WebGL.");
#endif
        }

        /// <summary>
        /// Serializes the same document into a byte buffer for WebGL / page Blob download.
        /// No filesystem access is performed on any platform (AR-13).
        /// </summary>
        /// <param name="samples">Samples to serialize, in deterministic order.</param>
        /// <param name="metadata">Reproduction metadata written into the three comment lines.</param>
        /// <param name="options">Column enable flags and header switch.</param>
        /// <returns>UTF-8 encoded bytes including the BOM.</returns>
        public byte[] ExportToBytes(
            IReadOnlyList<TelemetrySample> samples,
            ExportMetadata metadata,
            TelemetryOptions options)
        {
            if (samples == null)
            {
                return Array.Empty<byte>();
            }
            if (options == null)
            {
                options = new TelemetryOptions();
            }

            using (var stream = new MemoryStream())
            {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true), BufferSize, true))
                {
                    WriteDocument(writer, samples, metadata, options);
                }
                return stream.ToArray();
            }
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        /// <summary>Returns a non-existing file name; a collision appends an ascending counter.</summary>
        private static string UniqueName(string directory, string baseName)
        {
            string candidate = baseName + ".csv";
            int suffix = 1;
            while (File.Exists(Path.Combine(directory, candidate)))
            {
                candidate = baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture) + ".csv";
                suffix++;
            }
            return candidate;
        }
#endif

        /// <summary>Writes the optional comment lines, the column header and every data row.</summary>
        private static void WriteDocument(
            TextWriter writer,
            IReadOnlyList<TelemetrySample> samples,
            ExportMetadata metadata,
            TelemetryOptions options)
        {
            if (options.IncludeHeaderComment)
            {
                WriteHeaderComment(writer, metadata);
            }

            if (options.IncludeHeader)
            {
                writer.Write(ColumnHeader);
                writer.Write(CsvFormat.NewLine);
            }

            for (int index = 0; index < samples.Count; index++)
            {
                WriteRow(writer, samples[index], options);
            }
        }

        /// <summary>Writes the three '#' reproduction lines from data dictionary §5.4.</summary>
        private static void WriteHeaderComment(TextWriter writer, ExportMetadata metadata)
        {
            writer.Write("# robot_model=");
            writer.Write(metadata.RobotModelId ?? string.Empty);
            writer.Write(CsvFormat.NewLine);

            writer.Write("# steps_per_second=");
            writer.Write(CsvFormat.FormatInteger(metadata.StepsPerSecond));
            writer.Write(" sample_every=");
            writer.Write(CsvFormat.FormatInteger(metadata.SampleEveryNSteps));
            writer.Write(" sim_version=");
            writer.Write(metadata.SimVersion ?? string.Empty);
            writer.Write(" degraded=");
            writer.Write(string.IsNullOrEmpty(metadata.Degraded) ? "none" : metadata.Degraded);
            writer.Write(CsvFormat.NewLine);

            writer.Write("# friction_enabled=");
            writer.Write(metadata.FrictionEnabled ? "true" : "false");
            writer.Write(" gravity=");
            writer.Write(CsvFormat.FormatCompact(metadata.Gravity.X));
            writer.Write(',');
            writer.Write(CsvFormat.FormatCompact(metadata.Gravity.Y));
            writer.Write(',');
            writer.Write(CsvFormat.FormatCompact(metadata.Gravity.Z));
            writer.Write(CsvFormat.NewLine);
        }

        /// <summary>Writes exactly 30 comma-separated fields followed by CRLF.</summary>
        private static void WriteRow(TextWriter writer, TelemetrySample sample, TelemetryOptions options)
        {
            int column = 0;

            WriteField(writer, ref column, CsvFormat.FormatSeconds(sample.SimulationTime, 6));
            WriteField(writer, ref column, CsvFormat.FormatInteger(sample.FrameIndex));
            WriteField(writer, ref column, CsvFormat.FormatInteger(sample.RobotId));

            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                WriteField(writer, ref column, CsvFormat.FormatRadiansAsDegrees(sample.Joints[joint]));
            }
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                WriteField(writer, ref column, CsvFormat.FormatRadiansAsDegrees(sample.JointVelocities[joint]));
            }
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                WriteField(writer, ref column,
                    options.RecordTorque ? CsvFormat.FormatTorque(sample.JointTorques[joint]) : string.Empty);
            }

            Double3 rpy = options.RecordTcpPose
                ? CsvFormat.RotationToRpyDegrees(sample.TcpPose.Rotation)
                : default;
            for (int axis = 0; axis < 3; axis++)
            {
                WriteField(writer, ref column,
                    options.RecordTcpPose
                        ? CsvFormat.FormatMetresAsMillimetres(sample.TcpPose.Position[axis])
                        : string.Empty);
            }
            for (int axis = 0; axis < 3; axis++)
            {
                WriteField(writer, ref column,
                    options.RecordTcpPose ? CsvFormat.FormatFixed(rpy[axis], 4) : string.Empty);
            }

            WriteField(writer, ref column,
                options.RecordCycleTime ? CsvFormat.FormatSeconds(sample.CycleTime, 4) : string.Empty);
            WriteField(writer, ref column, CsvFormat.FormatInteger(sample.CycleId));
            WriteField(writer, ref column, CsvFormat.FormatInteger((int)sample.Flags));

            writer.Write(CsvFormat.NewLine);
        }

        /// <summary>Writes one field with a leading comma for every column except the first.</summary>
        private static void WriteField(TextWriter writer, ref int column, string value)
        {
            if (column > 0)
            {
                writer.Write(',');
            }
            writer.Write(value);
            column++;
        }
    }
}
