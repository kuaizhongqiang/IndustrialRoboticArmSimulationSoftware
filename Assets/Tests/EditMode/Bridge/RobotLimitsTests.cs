using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;
using UnityEngine;
using Pose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Bridge
{
    /// <summary>
    /// Issue #87: the <c>robot.limits</c> fact — payload shape (an unconfigured rated torque must leave the key
    /// out, never become <c>0</c>), model → payload conversion (radians in, degrees out) and bridge publication.
    /// </summary>
    public sealed class RobotLimitsTests
    {
        private GameObject _bridgeObject;

        [TearDown]
        public void TearDown()
        {
            if (_bridgeObject != null)
            {
                UnityEngine.Object.DestroyImmediate(_bridgeObject);
                _bridgeObject = null;
            }
        }

        [Test]
        public void FromModel_ConvertsRadiansToDegrees()
        {
            var model = new StubModel(Joint(0, -Math.PI, Math.PI / 2d, null));

            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(5, model);

            Assert.That(payload.RobotId, Is.EqualTo(5));
            Assert.That(payload.Joints, Has.Count.EqualTo(1));
            Assert.That(payload.Joints[0].Index, Is.EqualTo(0));
            Assert.That(payload.Joints[0].MinDeg, Is.EqualTo(-180d).Within(1e-9));
            Assert.That(payload.Joints[0].MaxDeg, Is.EqualTo(90d).Within(1e-9));
        }

        [Test]
        public void FromModel_KeepsUnconfiguredRatedTorqueAsNull()
        {
            var model = new StubModel(Joint(0, -2d, 2d, null), Joint(1, -1d, 1d, 12.5d));

            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(1, model);

            Assert.That(payload.Joints[0].RatedTorqueNm, Is.Null, "AR-10: an unconfigured torque is never guessed");
            Assert.That(payload.Joints[1].RatedTorqueNm, Is.EqualTo(12.5d), "N*m passes through unchanged");
        }

        [Test]
        public void FromModel_KeepsModelOrderWithAscendingIndices()
        {
            var model = new StubModel(Joint(0, -1d, 1d, null), Joint(1, -2d, 2d, null), Joint(2, 0d, 1d, null));

            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(1, model);

            Assert.That(payload.Joints, Has.Count.EqualTo(3));
            for (int index = 0; index < payload.Joints.Count; index++)
            {
                Assert.That(payload.Joints[index].Index, Is.EqualTo(index));
            }
        }

        [Test]
        public void FromModel_RealIrb1200_J1LimitsAreTheMeasuredValuesNotRoundedTo180()
        {
            IRobotModel model = LoadRealModel("IRB1200", "irb1200_5_90.json");

            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(0, model);

            // The config stores the URDF-measured 169.9965778... deg; a converter that round-trips
            // through a coarse constant would land on exactly +/-170 and silently widen the travel.
            Assert.That(payload.Joints[0].MinDeg, Is.EqualTo(-169.99657781531525).Within(1e-9));
            Assert.That(payload.Joints[0].MaxDeg, Is.EqualTo(169.99657781531525).Within(1e-9));
            Assert.That(payload.Joints[0].MinDeg, Is.Not.EqualTo(-170d).Within(1e-6));

            // Asymmetric axes must stay raw: J2 is -99.98 / +130.00, never collapsed to a symmetric envelope.
            Assert.That(payload.Joints[1].MinDeg, Is.EqualTo(-99.98113525032866).Within(1e-9));
            Assert.That(payload.Joints[1].MaxDeg, Is.EqualTo(130.0041237151838).Within(1e-9));
        }

        [Test]
        public void FromModel_RealIrb1200_J1HasNoRatedTorqueAndJ2Carries244Point72()
        {
            IRobotModel model = LoadRealModel("IRB1200", "irb1200_5_90.json");

            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(0, model);

            Assert.That(payload.Joints[0].RatedTorqueNm, Is.Null, "J1 is a vertical axis: the vendor publishes no rating");
            Assert.That(payload.Joints[1].RatedTorqueNm, Is.EqualTo(244.72).Within(1e-9));
            Assert.That(payload.Joints[1].RatedTorqueNm.Value, Is.GreaterThan(0d));
        }

        [Test]
        public void EmitTo_RealIrb1200_J1RowCarriesNoRatedTorqueNmKey()
        {
            IRobotModel model = LoadRealModel("IRB1200", "irb1200_5_90.json");
            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(7, model);

            var transport = new CapturingTransport();
            var emitter = new BridgeEmitter(transport, new BridgeStats(), () => 0d);

            payload.EmitTo(emitter);

            Assert.That(transport.Sent, Has.Count.EqualTo(1));
            string json = transport.Sent[0];
            StringAssert.Contains("\"ratedTorqueNm\":244.72", json);
            StringAssert.DoesNotContain("\"ratedTorqueNm\":null", json);
            StringAssert.DoesNotContain("\"ratedTorqueNm\":0", json);

            // J2..J6 carry a rating, J1 must not: five keys for six axes.
            Assert.That(CountOccurrences(json, "ratedTorqueNm"), Is.EqualTo(5));

            JObject envelope = JObject.Parse(json);
            Assert.That((string)envelope["type"], Is.EqualTo(BridgeProtocol.RobotLimitsType));
            Assert.That((int)envelope["payload"]["robotId"], Is.EqualTo(7));
            var joints = (JArray)envelope["payload"]["joints"];
            Assert.That(joints.Count, Is.EqualTo(6));
            Assert.That(((JObject)joints[0]).ContainsKey("ratedTorqueNm"), Is.False, "the key itself must be absent on J1");
            Assert.That(((JObject)joints[1]).ContainsKey("ratedTorqueNm"), Is.True);
        }

        [Test]
        public void FromModel_RealModelShape_ProducesSixRowsInDegrees()
        {
            var joints = new JointDescriptor[6];
            for (int index = 0; index < joints.Length; index++)
            {
                joints[index] = Joint(index, -170d * Math.PI / 180d, 170d * Math.PI / 180d, null);
            }

            RobotLimitsPayload payload = RobotLimitsFactory.FromModel(0, new StubModel(joints));

            Assert.That(payload.Joints, Has.Count.EqualTo(6));
            for (int index = 0; index < 6; index++)
            {
                Assert.That(payload.Joints[index].MinDeg, Is.EqualTo(-170d).Within(1e-9));
                Assert.That(payload.Joints[index].MaxDeg, Is.EqualTo(170d).Within(1e-9));
                Assert.That(payload.Joints[index].RatedTorqueNm, Is.Null);
            }
        }

        [Test]
        public void EmitTo_OmitsRatedTorqueNmKeyForUnconfiguredJoint()
        {
            var payload = new RobotLimitsPayload(3, new[]
            {
                new JointLimitEntry(0, -170d, 170d, 22.5d),
                new JointLimitEntry(1, -100d, 130d, null),
            });

            var transport = new CapturingTransport();
            var emitter = new BridgeEmitter(transport, new BridgeStats(), () => 0d);

            payload.EmitTo(emitter);

            Assert.That(transport.Sent, Has.Count.EqualTo(1));
            string json = transport.Sent[0];

            StringAssert.Contains("\"type\":\"robot.limits\"", json);
            StringAssert.Contains("\"ratedTorqueNm\":22.5", json);
            StringAssert.DoesNotContain("\"ratedTorqueNm\":null", json, "null must never reach the wire");
            Assert.That(CountOccurrences(json, "ratedTorqueNm"), Is.EqualTo(1), "only the configured axis carries the key");

            JObject envelope = JObject.Parse(json);
            var joints = (JArray)envelope["payload"]["joints"];
            Assert.That(joints, Is.Not.Null);
            Assert.That(joints.Count, Is.EqualTo(2));
            Assert.That(((JObject)joints[0]).ContainsKey("ratedTorqueNm"), Is.True);
            Assert.That(((JObject)joints[1]).ContainsKey("ratedTorqueNm"), Is.False, "the key itself must be absent");
            Assert.That((double)joints[0]["minDeg"], Is.EqualTo(-170d));
            Assert.That((double)joints[1]["maxDeg"], Is.EqualTo(130d));
            Assert.That(envelope["id"], Is.Null, "a fact carries no correlation id");
        }

        [Test]
        public void PublishRobotLimits_WithoutProvider_EmitsNothing()
        {
            BridgeBehaviour bridge = CreateBridge(out CapturingTransport transport);
            bridge.SetRobotId(0);

            bridge.PublishRobotLimits();

            Assert.That(transport.Sent, Is.Empty);
            Assert.That(bridge.Stats.Sent, Is.EqualTo(0));
            Assert.That(bridge.Stats.Unattached, Is.EqualTo(0), "no provider must be a silent no-op, not a failed send");
        }

        [Test]
        public void PublishRobotLimits_WithProvider_EmitsRobotLimitsForCurrentRobot()
        {
            BridgeBehaviour bridge = CreateBridge(out CapturingTransport transport);
            bridge.SetRobotId(4);
            int requestedRobotId = -1;
            bridge.SetRobotLimitsProvider(robotId =>
            {
                requestedRobotId = robotId;
                return new RobotLimitsPayload(robotId, new[]
                {
                    new JointLimitEntry(0, -170d, 170d, 22.5d),
                    new JointLimitEntry(1, -100d, 130d, null),
                });
            });

            bridge.PublishRobotLimits();

            Assert.That(requestedRobotId, Is.EqualTo(4), "the provider receives the current robot id");
            Assert.That(transport.Sent, Has.Count.EqualTo(1));

            JObject envelope = JObject.Parse(transport.Sent[0]);
            Assert.That((string)envelope["type"], Is.EqualTo(BridgeProtocol.RobotLimitsType));
            Assert.That((int)envelope["payload"]["robotId"], Is.EqualTo(4));
            Assert.That((int)envelope["v"], Is.EqualTo(BridgeProtocol.ProtocolVersion));
            Assert.That(((JArray)envelope["payload"]["joints"]).Count, Is.EqualTo(2));
            Assert.That(bridge.Stats.Sent, Is.EqualTo(1));
        }

        [Test]
        public void PublishRobotLimits_ProviderWithoutPayload_EmitsNothing()
        {
            BridgeBehaviour bridge = CreateBridge(out CapturingTransport transport);
            bridge.SetRobotId(1);
            bridge.SetRobotLimitsProvider(_ => null);

            bridge.PublishRobotLimits();

            Assert.That(transport.Sent, Is.Empty);
            Assert.That(bridge.Stats.Sent, Is.EqualTo(0));
        }

        [Test]
        public void PublishRobotLimits_BeforeRobotIdIsKnown_EmitsNothing()
        {
            BridgeBehaviour bridge = CreateBridge(out CapturingTransport transport);
            bool providerCalled = false;
            bridge.SetRobotLimitsProvider(robotId =>
            {
                providerCalled = true;
                return new RobotLimitsPayload(robotId, null);
            });

            Assert.That(bridge.RobotId, Is.EqualTo(-1), "the bridge never invents a robot id");

            bridge.PublishRobotLimits();

            Assert.That(providerCalled, Is.False);
            Assert.That(transport.Sent, Is.Empty);
        }

        /// <summary>Loads a shipped model config; ignores the test when the checkout is not reachable.</summary>
        /// <param name="modelDirectory">Folder under <c>Assets/Robots</c>.</param>
        /// <param name="fileName">Config file name.</param>
        /// <returns>Loaded model.</returns>
        private static IRobotModel LoadRealModel(string modelDirectory, string fileName)
        {
            string path = RealConfig(modelDirectory, fileName);
            if (path == null)
            {
                Assert.Ignore("Real model config not available from test working directory: " + modelDirectory + "/" + fileName);
            }

            Result<IRobotModel> loaded = new RobotModelLoader(new NullLog()).Load(path);
            Assert.That(loaded.IsSuccess, Is.True, loaded.Message);
            return loaded.Value;
        }

        /// <summary>Walks up from the test directory until a shipped <c>Assets/Robots</c> config is found.</summary>
        /// <param name="model">Model folder.</param>
        /// <param name="file">Config file name.</param>
        /// <returns>Absolute path, or null when the checkout is not reachable.</returns>
        private static string RealConfig(string model, string file)
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            for (int depth = 0; depth < 12 && directory != null; depth++)
            {
                string candidate = Path.Combine(directory.FullName, "Assets", "Robots", model, file);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            return null;
        }

        private BridgeBehaviour CreateBridge(out CapturingTransport transport)
        {
            _bridgeObject = new GameObject(BridgeBehaviour.BridgeObjectName);
            var bridge = _bridgeObject.AddComponent<BridgeBehaviour>();
            transport = new CapturingTransport();
            bridge.SetTransport(transport);
            return bridge;
        }

        private static JointDescriptor Joint(int index, double minRad, double maxRad, double? ratedTorque) =>
            new JointDescriptor(
                index,
                "J" + (index + 1),
                Double3.UnitZ,
                Double3.Zero,
                QuaternionD.Identity,
                minRad,
                maxRad,
                2d,
                4d,
                40d,
                (maxRad - minRad) > 2d * Math.PI,
                ratedTorque);

        private static int CountOccurrences(string text, string token)
        {
            int count = 0;
            int cursor = 0;
            while ((cursor = text.IndexOf(token, cursor, StringComparison.Ordinal)) >= 0)
            {
                count++;
                cursor += token.Length;
            }

            return count;
        }

        /// <summary>Discards loader diagnostics; the assertions cover the loaded model instead.</summary>
        private sealed class NullLog : ILogSink
        {
            public void Log(LogSeverity severity, string code, string message)
            {
            }
        }

        private sealed class CapturingTransport : IBridgeTransport
        {
            public readonly List<string> Sent = new List<string>();

            public bool IsAttached => true;

            public void Send(string json) => Sent.Add(json);
        }

        /// <summary>Minimal <see cref="IRobotModel"/> whose joints are supplied per test.</summary>
        private sealed class StubModel : IRobotModel
        {
            private readonly JointDescriptor[] _joints;
            private readonly LinkInertia[] _links = new LinkInertia[7];

            public StubModel(params JointDescriptor[] joints)
            {
                _joints = joints ?? new JointDescriptor[0];
                for (int index = 0; index < _links.Length; index++)
                {
                    _links[index] = new LinkInertia(index, "link" + index, 1d, Double3.Zero, Matrix3.Identity);
                }
            }

            public string ModelId => "STUB";

            public string DisplayName => "Stub model";

            public IReadOnlyList<JointDescriptor> Joints => _joints;

            public IReadOnlyList<LinkInertia> Links => _links;

            public double RatedPayload => 5d;

            public double? TotalMass => 54d;

            public double BaseMass => 0d;

            public Pose Flange => Pose.Identity;

            public IToolFrame Tool => new ToolFrame("Flange", Pose.Identity, 0d, Double3.Zero);

            public KinematicsProfile KinematicsProfile => default;

            public Result<bool> Validate() => Result<bool>.Ok(true);
        }
    }
}
