using System;
using System.Collections.Generic;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Telemetry.Abstractions;

namespace RoboSim.Telemetry.Implementation
{
    /// <summary>
    /// Recording channel that appends samples to a bounded, chunked buffer. When the buffer reaches
    /// capacity the session stops and <see cref="BufferFull"/> is raised exactly once (AR-12).
    /// </summary>
    public sealed class TelemetryRecorder : ITelemetryRecorder
    {
        private const string BufferFullMessage = "Telemetry buffer full; recording stopped.";

        private readonly TelemetryBuffer _buffer;
        private readonly IReadOnlyList<TelemetrySample> _bufferView;
        private readonly ILogSink _log;
        private long _sampleCount;
        private TelemetrySample? _latest;
        private bool _isRecording;
        private bool _bufferFullRaised;

        /// <summary>Creates a recorder with an optional log sink.</summary>
        /// <param name="log">Optional sink used to report ERR-M8-002; may be null.</param>
        public TelemetryRecorder(ILogSink log = null)
        {
            _log = log;
            // One chunk keeps construction cheap; Start() pre-allocates the configured capacity.
            _buffer = new TelemetryBuffer(TelemetryBuffer.ChunkSize);
            _bufferView = _buffer.AsReadOnly();
        }

        /// <summary>Robot identifier of the active recording session.</summary>
        public int RobotId { get; private set; }

        /// <summary>
        /// Effective sampling divisor of the active session (P-09). Single source of truth
        /// shared with TelemetryStepSink and the CSV export header.
        /// </summary>
        public int SampleEveryNSteps { get; private set; } = 4;

        /// <summary>Starts a new session, clearing any buffered samples from a previous one.</summary>
        /// <param name="robotId">Robot identifier.</param>
        /// <param name="options">Recording configuration.</param>
        public void Start(int robotId, TelemetryOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (options.MaxSamples <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxSamples must be positive.");
            }

            RobotId = robotId;
            SampleEveryNSteps = options.SampleEveryNSteps;
            _buffer.Reset(options.MaxSamples);
            _sampleCount = 0L;
            _latest = null;
            _bufferFullRaised = false;
            _isRecording = true;
        }

        /// <summary>Stops the session but keeps buffered samples available for export.</summary>
        public void Stop() => _isRecording = false;

        /// <summary>Clears all buffered samples and resets the count, latest sample and full flag.</summary>
        public void Clear()
        {
            _buffer.Clear();
            _sampleCount = 0L;
            _latest = null;
            _bufferFullRaised = false;
        }

        /// <summary>Appends one sample. Hot path: no managed allocation.</summary>
        /// <param name="sample">Sample to append.</param>
        public void Record(in TelemetrySample sample)
        {
            if (!_isRecording)
            {
                return;
            }

            if (_buffer.Add(in sample))
            {
                _sampleCount++;
                _latest = sample;
                return;
            }

            // Capacity reached: stop and warn once, never drop silently.
            _isRecording = false;
            if (_bufferFullRaised)
            {
                return;
            }

            _bufferFullRaised = true;
            BufferFull?.Invoke();
            _log?.Log(LogSeverity.Warning, ErrorCodes.M8BufferFull, BufferFullMessage);
        }

        /// <summary>Whether recording is currently active.</summary>
        public bool IsRecording => _isRecording;

        /// <summary>Total number of samples accepted by the recorder.</summary>
        public long SampleCount => _sampleCount;

        /// <summary>Most recently accepted sample, or null when none exists.</summary>
        public TelemetrySample? Latest => _latest;

        /// <summary>Cached read-only view over the buffered samples.</summary>
        public IReadOnlyList<TelemetrySample> Buffer => _bufferView;

        /// <summary>Raised exactly once when the buffer reaches its capacity.</summary>
        public event Action BufferFull;
    }
}
