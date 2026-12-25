using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;

namespace RoboSim.App.Scenarios.ProgramReplay
{
    /// <summary>
    /// Generic program replay scenario (stage D / #99): runs any <c>.roboprogram</c> through the
    /// same ProgramPlayer/SafetyGuard/dynamics/telemetry pipeline without any work-cell objects.
    /// Used by the headless CLI <c>sim run --model ... --program ...</c> mode; metrics come from the
    /// real player events (one cycle per completed loop).
    /// </summary>
    public sealed class ProgramReplayScenario : ScenarioBase
    {
        /// <summary>Scenario id recognized by <see cref="ScenarioFactory"/>.</summary>
        public const string Id = "ProgramReplay";

        /// <summary>Constructs the replay scenario from configuration.</summary>
        /// <param name="config">Configuration carrying model/program paths and robot id.</param>
        public ProgramReplayScenario(ScenarioConfig config) : base(config)
        {
        }

        /// <inheritdoc/>
        protected override void OnInitialize()
        {
            Context.Events?.Subscribe<ProgramLoopCompletedEvent>(OnLoopCompleted);
        }

        /// <inheritdoc/>
        protected override void OnAfterAdvance(double deltaTime)
        {
            Instance.ComputeDynamics();
            TrackTorque();
        }

        private void OnLoopCompleted(ProgramLoopCompletedEvent loop)
        {
            if (loop.RobotId != RobotId)
            {
                return;
            }
            CompleteCycle();
        }
    }
}
