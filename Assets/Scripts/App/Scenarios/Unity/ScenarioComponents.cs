using UnityEngine;

namespace RoboSim.App.Scenarios.Unity
{
    /// <summary>Marks the robot installation point inside a scenario prefab (M07 §3).</summary>
    public sealed class ScenarioMount : MonoBehaviour
    {
        /// <summary>Robot model id, e.g. ABB_IRB1200_5_09.</summary>
        public string ModelId;
    }

    /// <summary>Scenario prefab metadata used by the loader; contains no movement logic.</summary>
    public sealed class ScenarioRoot : MonoBehaviour
    {
        /// <summary>Scenario id: PickAndPlace / Welding / Palletizing.</summary>
        public string ScenarioId;

        /// <summary>Path to scenario.json relative to the project or an absolute path.</summary>
        public string ScenarioConfigPath;

        /// <summary>Robot model JSON path.</summary>
        public string ModelConfigPath;

        /// <summary>Default program path.</summary>
        public string ProgramPath;
    }
}
