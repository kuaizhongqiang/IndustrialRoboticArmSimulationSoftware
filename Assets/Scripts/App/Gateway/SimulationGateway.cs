using System;
using RoboSim.App.Bootstrap;
using RoboSim.App.Camera;
using RoboSim.Bridge;
using RoboSim.Robot.Instance.Abstractions;

namespace RoboSim.App.Gateway
{
    /// <summary>
    /// W8 gateway layer between the bridge (L2) and the simulation (L3). It wires the
    /// <see cref="SimulationBridgeAdapter"/> onto the persistent <see cref="BridgeBehaviour"/>
    /// obtained by explicit prefab reference (never <c>GameObject.Find</c>), installs the
    /// <c>robot.limits</c> provider, publishes boot facts and exposes the throttled snapshot
    /// pump driven by the simulation manager's single frame entry. Instance events only; no
    /// static events or singletons (AR-07).
    /// </summary>
    public sealed class SimulationGateway : IDisposable
    {
        private readonly BridgeBehaviour _bridge;
        private readonly SimulationBridgeAdapter _adapter;
        private readonly int _robotId;
        private bool _disposed;
        private bool _wired;

        /// <summary>Adapter owned by this gateway (exposed for structured tests).</summary>
        public SimulationBridgeAdapter Adapter => _adapter;

        /// <summary>Creates the gateway and injects its explicit dependencies.</summary>
        /// <param name="bridge">Persistent bridge behaviour on the Manager root.</param>
        /// <param name="host">Simulation host.</param>
        /// <param name="robot">Created robot instance.</param>
        /// <param name="camera">Camera service receiving orbit intents, or null.</param>
        /// <param name="scenarioRequester">Callback requesting an asynchronous scenario switch.</param>
        /// <param name="nowSeconds">Optional monotonic clock for snapshot throttling (tests).</param>
        public SimulationGateway(
            BridgeBehaviour bridge,
            SimulationHost host,
            IRobotInstance robot,
            ICameraOrbitTarget camera,
            Action<string> scenarioRequester,
            Func<double> nowSeconds = null)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (robot == null) throw new ArgumentNullException(nameof(robot));
            _robotId = robot.RobotId;
            _bridge.SetRobotId(_robotId);
            _bridge.SetRobotLimitsProvider(id =>
                id == _robotId && robot.Model != null ? RobotLimitsFactory.FromModel(id, robot.Model) : (RobotLimitsPayload?)null);
            _adapter = new SimulationBridgeAdapter(
                host, _bridge.Hub, _bridge.Emitter, robot, scenarioRequester, nowSeconds, camera);
        }

        /// <summary>Registers all command handlers and event subscriptions. Idempotent.</summary>
        public void Wire()
        {
            if (_wired || _disposed)
            {
                return;
            }

            _adapter.Wire();
            _wired = true;
        }

        /// <summary>Emits <c>boot.ready</c> followed by <c>robot.limits</c>.</summary>
        public void PublishBootReady()
        {
            if (_disposed)
            {
                return;
            }

            _adapter.PublishBootReady();
            _bridge.PublishRobotLimits();
        }

        /// <summary>Emits <c>scenario.loaded</c> followed by <c>robot.limits</c> (contract note).</summary>
        /// <param name="scenarioId">Loaded scenario id or empty.</param>
        /// <param name="robotId">Robot id.</param>
        public void PublishScenarioLoaded(string scenarioId, int robotId)
        {
            if (_disposed)
            {
                return;
            }

            _adapter.PublishScenarioLoaded(scenarioId, robotId);
            _bridge.PublishRobotLimits();
        }

        /// <summary>Emits the throttled state snapshot (≥ 50 ms cadence); called once per frame after Tick.</summary>
        public void Pump()
        {
            if (!_disposed)
            {
                _adapter.Pump();
            }
        }

        /// <summary>Releases bridge subscriptions.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _adapter.Dispose();
            _bridge.SetRobotLimitsProvider(null);
        }
    }
}
