using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Tests.EditMode.Integration.Support;
using RoboSim.Unity;
using RoboSim.World.Collision.Abstractions;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// P-24 / #119: automated performance regression thresholds. Editor Mono numbers are a
    /// regression gate only, not target-platform (IL2CPP/WebGL) evidence. Measures steady-state
    /// windows (mean/P95/P99/max step and frame durations + allocated bytes per step) and a
    /// startup window that includes sliced planning spikes, with a real Unity Physics collision
    /// world vs an empty one and with the friction switch off vs on.
    /// </summary>
    public sealed class PerformanceRegressionTests
    {
        private const double Frame60 = 1d / 60d;
        private const int PlanningWindowFrames = 180; // 720 steps < 1024-sample profiler window
        private const int SteadyWarmupFrames = 360;  // 1440 steps > window, evicts startup samples
        private const int SteadyWindowFrames = 240;    // 960 steps fits entirely in the window
        private const string PickAndPlace = "PickAndPlace";
        private const string Welding = "Welding";
        private const string Palletizing = "Palletizing";

        [Test]
        public void PerformanceRegression_ThreeScenarios_RealCollision_WithinBudget()
        {
            WarmupJit();

            foreach (string scenarioId in new[] { PickAndPlace, Welding, Palletizing })
            {
                string model = GoldenModelFor(scenarioId);
                PerfSample planning = Measure(
                    scenarioId, model, realCollision: true, frictionEnabled: false,
                    warmupFrames: 0, measureFrames: PlanningWindowFrames);
                PerfSample steady = Measure(
                    scenarioId, model, realCollision: true, frictionEnabled: false,
                    warmupFrames: SteadyWarmupFrames, measureFrames: SteadyWindowFrames);

                Report(scenarioId, "real", "off", "planning", planning);
                Report(scenarioId, "real", "off", "steady", steady);

                AssertWithinBudget(scenarioId + "/planning", planning);
                AssertWithinBudget(scenarioId + "/steady", steady);
                Assert.That(steady.AllocBytesPerStep, Is.LessThanOrEqualTo(AllocationBudgetBytesPerStep),
                    scenarioId + ": steady-state step allocation regressed ("
                    + steady.AllocBytesPerStep.ToString("F2", CultureInfo.InvariantCulture) + " bytes/step)");
            }
        }

        [Test]
        public void PerformanceRegression_EmptyVsRealCollision_RecordsSeparateNumbers()
        {
            WarmupJit();

            PerfSample empty = Measure(
                PickAndPlace, IntegrationTestSupport.Irb1200Config, realCollision: false, frictionEnabled: false,
                warmupFrames: SteadyWarmupFrames, measureFrames: SteadyWindowFrames);
            PerfSample real = Measure(
                PickAndPlace, IntegrationTestSupport.Irb1200Config, realCollision: true, frictionEnabled: false,
                warmupFrames: SteadyWarmupFrames, measureFrames: SteadyWindowFrames);

            Report(PickAndPlace, "empty", "off", "steady", empty);
            Report(PickAndPlace, "real", "off", "steady", real);

            AssertWithinBudget("empty", empty);
            AssertWithinBudget("real", real);
        }

        [Test]
        public void PerformanceRegression_FrictionSwitchOnAndOff_WithinBudget()
        {
            WarmupJit();

            PerfSample off = Measure(
                PickAndPlace, IntegrationTestSupport.Irb1200Config, realCollision: true, frictionEnabled: false,
                warmupFrames: SteadyWarmupFrames, measureFrames: SteadyWindowFrames);
            PerfSample on = Measure(
                PickAndPlace, IntegrationTestSupport.Irb1200Config, realCollision: true, frictionEnabled: true,
                warmupFrames: SteadyWarmupFrames, measureFrames: SteadyWindowFrames);

            // AR-10: the model JSONs declare no friction coefficients (FrictionParameters.None); the
            // "on" run therefore measures the enabled friction branch cost without inventing values.
            Report(PickAndPlace, "real", "off", "steady", off);
            Report(PickAndPlace, "real", "on", "steady", on);

            AssertWithinBudget("friction-off", off);
            AssertWithinBudget("friction-on", on);
        }

        /// <summary>Regression threshold for steady-state allocations per fixed step.</summary>
        private const double AllocationBudgetBytesPerStep = 0d;

        private static void WarmupJit()
        {
            // Disposable run so JIT and first-touch costs never land in a measured window.
            Measure(PickAndPlace, IntegrationTestSupport.Irb1200Config, realCollision: false,
                frictionEnabled: false, warmupFrames: 0, measureFrames: 30);
        }

        private static string GoldenModelFor(string scenarioId) =>
            string.Equals(scenarioId, Palletizing, StringComparison.Ordinal)
                ? IntegrationTestSupport.Irb2600Config
                : IntegrationTestSupport.Irb1200Config;

        private static void AssertWithinBudget(string label, PerfSample sample)
        {
            Assert.That(sample.StepMaxMs, Is.LessThanOrEqualTo(4d),
                label + ": AR budget single sub-step <= 4 ms, actual=" + sample.StepMaxMs);
            Assert.That(sample.FrameMaxMs, Is.LessThanOrEqualTo(8d),
                label + ": AR budget single frame <= 8 ms, actual=" + sample.FrameMaxMs);
            Assert.That(sample.StepP95Ms, Is.LessThanOrEqualTo(SimConstants.StepBudgetMs),
                label + ": step P95 design budget <= " + SimConstants.StepBudgetMs + " ms, actual=" + sample.StepP95Ms);
            Assert.That(sample.FrameP95Ms, Is.LessThanOrEqualTo(SimConstants.FrameBudgetMs),
                label + ": frame P95 design budget <= " + SimConstants.FrameBudgetMs + " ms, actual=" + sample.FrameP95Ms);
            Assert.That(sample.StepP99Ms, Is.LessThanOrEqualTo(SimConstants.StepWarningMs),
                label + ": step P99 warning line <= " + SimConstants.StepWarningMs + " ms, actual=" + sample.StepP99Ms);
        }

        private static void Report(string scenarioId, string collision, string friction, string window, PerfSample s)
        {
            TestContext.Out.WriteLine(
                "PERF scenario={0} collision={1} friction={2} window={3} frames={4} steps={5} " +
                "step_mean_ms={6:F4} step_p95_ms={7:F4} step_p99_ms={8:F4} step_max_ms={9:F4} " +
                "frame_mean_ms={10:F4} frame_p95_ms={11:F4} frame_p99_ms={12:F4} frame_max_ms={13:F4} " +
                "step_samples={14} frame_samples={15} alloc_bytes_per_step={16:F2}",
                scenarioId, collision, friction, window, s.Frames, s.Steps,
                s.StepMeanMs, s.StepP95Ms, s.StepP99Ms, s.StepMaxMs,
                s.FrameMeanMs, s.FrameP95Ms, s.FrameP99Ms, s.FrameMaxMs,
                s.StepSamples, s.FrameSamples, s.AllocBytesPerStep);
        }

        private static PerfSample Measure(
            string scenarioId,
            string modelConfig,
            bool realCollision,
            bool frictionEnabled,
            int warmupFrames,
            int measureFrames)
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                var created = new List<GameObject>();
                try
                {
                    if (realCollision)
                    {
                        RegisterCollisionFixture(rig, 1, created);
                    }

                    AddInstance(rig, modelConfig, 1, frictionEnabled);
                    IScenario scenario = IntegrationTestSupport.AttachScenario(rig, scenarioId, 1);
                    var options = new TelemetryOptions { SampleEveryNSteps = 4, MaxSamples = 20000 };
                    rig.Recorder.Start(1, options);
                    scenario.Start();
                    rig.Host.Clock.Start();

                    for (int frame = 0; frame < warmupFrames; frame++)
                    {
                        rig.Host.Tick(Frame60);
                    }

                    long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    long frameBefore = rig.Host.Clock.FrameIndex;
                    for (int frame = 0; frame < measureFrames; frame++)
                    {
                        rig.Host.Tick(Frame60);
                    }
                    long allocAfter = GC.GetAllocatedBytesForCurrentThread();
                    long steps = rig.Host.Clock.FrameIndex - frameBefore;

                    FrameProfiler profiler = rig.Host.Profiler;
                    return new PerfSample
                    {
                        Frames = measureFrames,
                        Steps = steps,
                        StepMeanMs = profiler.StepMeanMs,
                        StepP95Ms = profiler.StepP95Ms,
                        StepP99Ms = profiler.StepP99Ms,
                        StepMaxMs = profiler.StepMaxMs,
                        FrameMeanMs = profiler.FrameMeanMs,
                        FrameP95Ms = profiler.FrameP95Ms,
                        FrameP99Ms = profiler.FrameP99Ms,
                        FrameMaxMs = profiler.FrameMaxMs,
                        StepSamples = profiler.StepSampleCount,
                        FrameSamples = profiler.FrameSampleCount,
                        AllocBytesPerStep = steps > 0 ? (allocAfter - allocBefore) / (double)steps : 0d,
                    };
                }
                finally
                {
                    if (realCollision)
                    {
                        rig.World.UnregisterRobot(1);
                    }
                    for (int index = 0; index < created.Count; index++)
                    {
                        if (created[index] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(created[index]);
                        }
                    }
                }
            }
        }

        private static void AddInstance(
            IntegrationTestSupport.Rig rig, string modelConfig, int robotId, bool frictionEnabled)
        {
            if (!frictionEnabled)
            {
                IntegrationTestSupport.AddInstance(rig, modelConfig, robotId);
                return;
            }

            var log = NullLogSink.Instance;
            Result<IRobotModel> loaded = new RobotModelLoader(log).Load(
                IntegrationTestSupport.ProjectPath(modelConfig));
            Assert.That(loaded.IsSuccess, Is.True, loaded.ErrorCode + ": " + loaded.Message);
            IRobotModel model = loaded.Value;
            Result<IKinematicsSolver> kinematics = KinematicsFactory.Create(model, null, null, log);
            Assert.That(kinematics.IsSuccess, Is.True, kinematics.ErrorCode + ": " + kinematics.Message);

            // Friction coefficients stay at FrictionParameters.None (AR-10: none are declared in
            // the model JSONs); the switch exercises the enabled friction branch in the solver.
            var dynamicsOptions = new DynamicsOptions(
                new Double3(0d, 0d, -SimConstants.Gravity),
                frictionEnabled: true,
                friction: FrictionParameters.None);
            var instance = new RobotInstance(
                robotId,
                model,
                kinematics.Value,
                new MotionPlanner(model, log),
                new InverseDynamicsSolver(model, dynamicsOptions, log),
                rig.World,
                rig.Events,
                log);
            rig.Registry.Register(instance);
        }

        private static void RegisterCollisionFixture(
            IntegrationTestSupport.Rig rig, int robotId, List<GameObject> created)
        {
            var colliders = new Collider[6];
            for (int link = 0; link < 6; link++)
            {
                var go = new GameObject("PerfLink" + (link + 1));
                go.hideFlags = HideFlags.HideAndDontSave;
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(0.1f, 0.1f, 0.1f);
                colliders[link] = box;
                created.Add(go);
            }
            Result<bool> registered = rig.World.RegisterRobot(robotId, colliders);
            Assert.That(registered.IsSuccess, Is.True, registered.ErrorCode + ": " + registered.Message);

            for (int index = 0; index < 8; index++)
            {
                var go = new GameObject("PerfSceneBox" + index);
                go.hideFlags = HideFlags.HideAndDontSave;
                go.transform.position = new Vector3(4f + index * 0.6f, 2.5f, 1f);
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(0.4f, 0.4f, 0.4f);
                created.Add(go);
                CorePose pose = new CorePose(
                    SimulationCoordinateMapper.ToSimulationPosition(go.transform.position),
                    QuaternionD.Identity);
                rig.World.RegisterSceneObject(new SceneObjectDescriptor(
                    "perf_box_" + index.ToString(CultureInfo.InvariantCulture),
                    "perf_box_" + index.ToString(CultureInfo.InvariantCulture),
                    SceneObjectCategory.Table,
                    box,
                    CollisionLayers.Table,
                    pose,
                    isStatic: true,
                    mass: 1d));
            }
        }

        private struct PerfSample
        {
            public int Frames;
            public long Steps;
            public double StepMeanMs;
            public double StepP95Ms;
            public double StepP99Ms;
            public double StepMaxMs;
            public double FrameMeanMs;
            public double FrameP95Ms;
            public double FrameP99Ms;
            public double FrameMaxMs;
            public int StepSamples;
            public int FrameSamples;
            public double AllocBytesPerStep;
        }
    }
}
