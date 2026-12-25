using System;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.App.Scenarios.Palletizing;
using RoboSim.App.Scenarios.PickAndPlace;
using RoboSim.App.Scenarios.ProgramReplay;
using RoboSim.App.Scenarios.Welding;

namespace RoboSim.App.Scenarios
{
    /// <summary>Creates the scenario implementation matching <see cref="ScenarioConfig.ScenarioId"/>.</summary>
    public static class ScenarioFactory
    {
        /// <summary>Creates a scenario; throws for an unknown id.</summary>
        public static IScenario Create(ScenarioConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            switch (config.ScenarioId)
            {
                case "PickAndPlace":
                case "Pick and Place":
                    return new PickAndPlaceScenario(config);
                case "Welding":
                    return new WeldingScenario(config);
                case "Palletizing":
                    return new PalletizingScenario(config);
                case ProgramReplayScenario.Id:
                    return new ProgramReplayScenario(config);
                default:
                    throw new ArgumentOutOfRangeException(nameof(config),
                        $"Unknown scenario id '{config.ScenarioId}'.");
            }
        }
    }
}
