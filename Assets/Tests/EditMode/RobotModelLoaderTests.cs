using System;
using System.IO;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode
{
    /// <summary>M1 loader tests: valid synthetic config and V-01..V-12 rejection paths.</summary>
    public sealed class RobotModelLoaderTests
    {
        private sealed class NullLog : ILogSink
        {
            public void Log(LogSeverity severity, string code, string message) { }
        }

        private sealed class CapturingLog : ILogSink
        {
            public int Warnings;
            public void Log(LogSeverity severity, string code, string message)
            {
                if (severity == LogSeverity.Warning) Warnings++;
            }
        }

        private static RobotModelLoader Loader() => new RobotModelLoader(new NullLog());

        private static string ValidJson()
        {
            return @"{
  ""schema_version"": ""1.0"",
  ""model_id"": ""TEST_6AXIS"",
  ""display_name"": ""Test 6-axis"",
  ""rated_payload_kg"": 5.0,
  ""total_mass_kg"": 10.0,
  ""base_mass_kg"": 3.0,
  ""joints"": [
" + JointJson(0, 0,0,1) + "," + JointJson(1, 0,1,0) + "," + JointJson(2, 0,1,0) + "," +
              JointJson(3, 1,0,0) + "," + JointJson(4, 0,1,0) + "," + JointJson(5, 1,0,0) + @"
  ],
  ""links"": [
" + LinkJson(0) + "," + LinkJson(1) + "," + LinkJson(2) + "," + LinkJson(3) + "," +
        LinkJson(4) + "," + LinkJson(5) + "," + LinkJson(6) + @"
  ],
  ""tool"": { ""name"": ""Flange"", ""flange_to_tcp_xyz_m"": [0,0,0], ""flange_to_tcp_rpy_deg"": [0,0,0] }
}";
        }

        private static string JointJson(int index, double ax, double ay, double az)
        {
            return $"{{\"index\":{index},\"name\":\"J{index + 1}\",\"type\":\"revolute\"," +
                   $"\"axis\":[{ax},{ay},{az}],\"origin_xyz_m\":[0,0,0.1],\"origin_rpy_deg\":[0,0,0]," +
                   "\"min_deg\":-90,\"max_deg\":90,\"max_velocity_deg_s\":180," +
                   "\"max_acceleration_deg_s2\":720,\"max_jerk_deg_s3\":7200}";
        }

        private static string LinkJson(int index)
        {
            return $"{{\"index\":{index},\"name\":\"link{index}\",\"mass_kg\":1.0," +
                   "\"com_m\":[0,0,0],\"inertia_kgm2\":{\"ixx\":0.01,\"ixy\":0,\"ixz\":0," +
                   "\"iyy\":0.01,\"iyz\":0,\"izz\":0.01}}";
        }

        [Test]
        public void LoadFromJson_ValidConfig_ReturnsModel()
        {
            Result<IRobotModel> r = Loader().LoadFromJson(ValidJson(), string.Empty);
            Assert.That(r.IsSuccess, Is.True, r.Message);
            Assert.That(r.Value.Joints.Count, Is.EqualTo(6));
            Assert.That(r.Value.Links.Count, Is.EqualTo(7));
            Assert.That(r.Value.Joints[0].MaxVelocity, Is.EqualTo(Math.PI));
            Assert.That(r.Value.Validate().IsSuccess, Is.True);
        }

        [Test]
        public void LoadFromJson_NonPositiveDefiniteInertia_Rejected()
        {
            string json = ValidJson().Replace("\"ixx\":0.01", "\"ixx\":-0.01");
            Result<IRobotModel> r = Loader().LoadFromJson(json, string.Empty);
            Assert.That(r.IsSuccess, Is.False);
            Assert.That(r.ErrorCode, Is.EqualTo(ErrorCodes.M1InvalidInertia));
        }

        [Test]
        public void LoadFromJson_MissingAcceleration_Rejected()
        {
            string json = ValidJson().Replace("\"max_acceleration_deg_s2\":720,", string.Empty);
            Result<IRobotModel> r = Loader().LoadFromJson(json, string.Empty);
            Assert.That(r.IsSuccess, Is.False);
            Assert.That(r.ErrorCode, Is.EqualTo(ErrorCodes.M1InvalidJointLimit));
        }

        [Test]
        public void LoadFromJson_WrongSchema_Rejected()
        {
            string json = ValidJson().Replace("\"schema_version\": \"1.0\"", "\"schema_version\": \"2.0\"");
            Result<IRobotModel> r = Loader().LoadFromJson(json, string.Empty);
            Assert.That(r.IsSuccess, Is.False);
            Assert.That(r.ErrorCode, Is.EqualTo(ErrorCodes.M1UnsupportedSchema));
        }

        [Test]
        public void LoadFromJson_MissingJerk_DefaultsWithWarning()
        {
            string json = ValidJson().Replace("\"max_jerk_deg_s3\":7200", "\"max_jerk_deg_s3\":null");
            var log = new CapturingLog();
            Result<IRobotModel> r = new RobotModelLoader(log).LoadFromJson(json, string.Empty);
            Assert.That(r.IsSuccess, Is.True, r.Message);
            Assert.That(log.Warnings, Is.GreaterThan(0));
        }

        private static string RealConfig(string model, string file)
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            for (int depth = 0; depth < 12 && directory != null; depth++)
            {
                string candidate = Path.Combine(directory.FullName, "Assets", "Robots", model, file);
                if (File.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
            return null;
        }

        [Test]
        public void LoadFromJson_RealConfigDirectoryMeshRoot_Succeeds()
        {
            string path = RealConfig("IRB1200", "irb1200_5_90.json");
            if (path == null) Assert.Ignore("Real model config not available from test working directory.");

            string json = File.ReadAllText(path);
            string root = Path.GetDirectoryName(path);
            Result<IRobotModel> r = new RobotModelLoader(new NullLog()).LoadFromJson(json, root);
            Assert.That(r.IsSuccess, Is.True, r.Message);
            Assert.That(r.Value.ModelId, Is.EqualTo("ABB_IRB1200_5_09"));
        }

        [Test]
        public void LoadFromJson_MissingMeshRoot_ReturnsM1MeshMissing()
        {
            string missingRoot = Path.Combine(Path.GetTempPath(), "robosim-no-such-model-root");
            Result<IRobotModel> r = Loader().LoadFromJson(ValidJson(), missingRoot);
            Assert.That(r.IsSuccess, Is.False);
            Assert.That(r.ErrorCode, Is.EqualTo(ErrorCodes.M1MeshMissing));
        }

        [Test]
        public void Load_RealIrb1200_LoadsWithEstimatedAcceleration()
        {
            string path = RealConfig("IRB1200", "irb1200_5_90.json");
            if (path == null) Assert.Ignore("Real model config not available from test working directory.");

            Result<IRobotModel> r = new RobotModelLoader(new NullLog()).Load(path);
            Assert.That(r.IsSuccess, Is.True, r.Message);
            Assert.That(r.Value.ModelId, Is.EqualTo("ABB_IRB1200_5_09"));
            Assert.That(r.Value.Joints[0].MaxVelocity, Is.GreaterThan(0d));
            Assert.That(r.Value.Joints[0].MaxJerk, Is.GreaterThan(0d));
        }

        [Test]
        public void Load_RealIrb2600_LoadsWithEstimatedInertia()
        {
            string path = RealConfig("IRB2600", "irb2600_12_165.json");
            if (path == null) Assert.Ignore("Real model config not available from test working directory.");

            Result<IRobotModel> r = new RobotModelLoader(new NullLog()).Load(path);
            Assert.That(r.IsSuccess, Is.True, r.Message);
            Assert.That(r.Value.ModelId, Is.EqualTo("ABB_IRB2600_12_165"));
            Assert.That(r.Value.Links[6].Mass, Is.GreaterThan(0d));
            Assert.That(r.Value.TotalMass, Is.EqualTo(230d));
        }
    }
}
