using System;
using NUnit.Framework;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.App.Scenarios.Palletizing;
using RoboSim.App.Scenarios.PickAndPlace;
using RoboSim.App.Scenarios.Welding;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance;
using RoboSim.Tests.EditMode.Scenarios.Support;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Scenarios
{
    /// <summary>M07 §7: the three demo scenarios complete their configured cycles.</summary>
    public sealed class ScenarioRunTests
    {
        [Test]
        public void PickAndPlace_TenCycles_ReachesTargetDeterministically()
        {
            ScenarioConfig config = ScenarioTestSupport.LoadScenario("PickAndPlace");
            config.Cycles = 10;
            PickAndPlaceScenario first = RunPickAndPlace(config, out RobotInstance firstInstance,
                out ScenarioTestSupport.RecordingSceneObjects firstScene);

            Assert.That(first.Status, Is.EqualTo(ScenarioStatus.Completed), first.Message);
            Assert.That(first.Metrics.CycleCount, Is.EqualTo(10));
            Assert.That(first.PositionError, Is.LessThanOrEqualTo(1e-6d));
            Assert.That(first.Metrics.LastCycleTime, Is.GreaterThan(0d));

            ScenarioObjectConfig workpiece = FindWorkpiece(config);
            CorePose placed = firstScene.Poses[workpiece.ObjectId];
            Assert.That((placed.Position - workpiece.TargetPose.Value.Position).Length,
                Is.LessThanOrEqualTo(1e-6d));

            ScenarioConfig secondConfig = ScenarioTestSupport.LoadScenario("PickAndPlace");
            secondConfig.Cycles = 10;
            PickAndPlaceScenario second = RunPickAndPlace(secondConfig, out _,
                out _);

            Assert.That(second.Metrics.LastCycleTime, Is.EqualTo(first.Metrics.LastCycleTime));
            Assert.That(second.Metrics.AverageCycleTime, Is.EqualTo(first.Metrics.AverageCycleTime));
            Assert.That(firstInstance.Model.RatedPayload, Is.GreaterThan(2.8d));
        }

        [Test]
        public void Welding_LineArcLine_MeetsPathAndAttitudeTargets()
        {
            ScenarioConfig config = ScenarioTestSupport.LoadScenario("Welding");
            var events = new SimulationEventBus();
            RobotInstance instance = ScenarioTestSupport.CreateInstance(config, events);
            var scene = new ScenarioTestSupport.RecordingSceneObjects();
            var scenario = new WeldingScenario(config);
            scenario.Initialize(ScenarioTestSupport.CreateContext(instance, scene, events));

            scenario.Start();
            bool completed = scenario.RunToCompletion();

            Assert.That(completed, Is.True, scenario.Message);
            Assert.That(scenario.Status, Is.EqualTo(ScenarioStatus.Completed), scenario.Message);
            Assert.That(scenario.TorchWasOn, Is.True);
            Assert.That(scenario.Metrics.PathDeviationMax, Is.LessThanOrEqualTo(5e-5d));
            Assert.That(scenario.AttitudeStepDeltaMax, Is.LessThanOrEqualTo(0.01d));
            Assert.That(scenario.Metrics.CycleCount, Is.EqualTo(1));
            Assert.That(scenario.Metrics.LastCycleTime, Is.GreaterThan(0d));
        }

        [Test]
        public void Palletizing_TwentySevenBoxes_PlacesAllAndRecordsTorque()
        {
            ScenarioConfig config = ScenarioTestSupport.LoadScenario("Palletizing");
            var events = new SimulationEventBus();
            RobotInstance instance = ScenarioTestSupport.CreateInstance(config, events);
            var scene = new ScenarioTestSupport.RecordingSceneObjects();
            var scenario = new PalletizingScenario(config);
            scenario.Initialize(ScenarioTestSupport.CreateContext(instance, scene, events));

            scenario.Start();
            bool completed = scenario.RunToCompletion(maxSteps: 2000000);

            Assert.That(completed, Is.True, scenario.Message);
            Assert.That(scenario.Status, Is.EqualTo(ScenarioStatus.Completed), scenario.Message);
            Assert.That(scenario.BoxCount, Is.EqualTo(27));
            Assert.That(scenario.PlacedCount, Is.EqualTo(27));
            Assert.That(scenario.AllPlaced, Is.True, scenario.Message);
            Assert.That(scenario.Metrics.CycleCount, Is.EqualTo(27));
            Assert.That(scenario.Metrics.TorquePeak, Is.GreaterThan(0d));
            Assert.That(scenario.Overloaded, Is.True, "IRB2600-12 with 13 kg payload must flag overload.");
            Assert.That(scenario.PlacementErrors.Count, Is.EqualTo(27));
            for (int index = 0; index < scenario.PlacementErrors.Count; index++)
            {
                Assert.That(scenario.PlacementErrors[index], Is.LessThanOrEqualTo(1e-3d));
            }
        }

        private static PickAndPlaceScenario RunPickAndPlace(
            ScenarioConfig config,
            out RobotInstance instance,
            out ScenarioTestSupport.RecordingSceneObjects scene)
        {
            var events = new SimulationEventBus();
            instance = ScenarioTestSupport.CreateInstance(config, events);
            scene = new ScenarioTestSupport.RecordingSceneObjects();
            var scenario = new PickAndPlaceScenario(config);
            scenario.Initialize(ScenarioTestSupport.CreateContext(instance, scene, events));
            scenario.Start();
            scenario.RunToCompletion();
            return scenario;
        }

        private static ScenarioObjectConfig FindWorkpiece(ScenarioConfig config)
        {
            for (int index = 0; index < config.Objects.Count; index++)
            {
                if (config.Objects[index].Category == SceneObjectCategory.Workpiece)
                {
                    return config.Objects[index];
                }
            }
            throw new InvalidOperationException("No workpiece configured.");
        }
    }
}
