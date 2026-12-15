using UnityEngine;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Entry configuration of the runtime (Q14): model config key, robot id, initial scenario id
    /// and the persistent content scene key. Stored as a ScriptableObject so the boot scene
    /// carries a single serialized reference; business data (robot / scenario JSON) stays in
    /// StreamingAssets and is read asynchronously by the data managers.
    /// </summary>
    [CreateAssetMenu(menuName = "RoboSim/Boot Config", fileName = "BootConfig")]
    public sealed class BootConfig : ScriptableObject
    {
        [SerializeField]
        [Tooltip("Model JSON path relative to StreamingAssets, e.g. Robots/IRB1200/irb1200_5_90.json.")]
        private string _modelConfigKey = "Robots/IRB1200/irb1200_5_90.json";

        [SerializeField]
        [Tooltip("Robot instance id; must be positive (ERR-M9-001).")]
        private int _robotId = 1;

        [SerializeField]
        [Tooltip("Initial scenario id (PickAndPlace / Welding / Palletizing); empty runs the clock only.")]
        private string _initialScenarioId = string.Empty;

        [SerializeField]
        [Tooltip("Persistent content scene name loaded additively by Setup (must be in the build settings).")]
        private string _contentSceneKey = "1_MainContent";

        [SerializeField]
        [Tooltip("Starts the simulation clock once the content scene is ready.")]
        private bool _startClockOnReady = true;

        /// <summary>Model JSON key relative to StreamingAssets.</summary>
        public string ModelConfigKey => _modelConfigKey;

        /// <summary>Robot instance id.</summary>
        public int RobotId => _robotId;

        /// <summary>Initial scenario id; empty when no scenario runs.</summary>
        public string InitialScenarioId => _initialScenarioId;

        /// <summary>Persistent content scene name.</summary>
        public string ContentSceneKey => _contentSceneKey;

        /// <summary>True when the simulation clock should start after boot.</summary>
        public bool StartClockOnReady => _startClockOnReady;

        /// <summary>Sets the configuration values programmatically (asset builder / tests).</summary>
        public void Configure(
            string modelConfigKey,
            int robotId,
            string initialScenarioId,
            string contentSceneKey,
            bool startClockOnReady = true)
        {
            _modelConfigKey = modelConfigKey ?? string.Empty;
            _robotId = robotId;
            _initialScenarioId = initialScenarioId ?? string.Empty;
            _contentSceneKey = contentSceneKey ?? string.Empty;
            _startClockOnReady = startClockOnReady;
        }
    }
}
