using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.World.Collision
{
    /// <summary>
    /// Pure-math CPU collision backend (M05, stage D / #128). Implements the same
    /// <see cref="ICollisionWorld"/> contract and consumes the same
    /// <see cref="CollisionShape"/> descriptors as the Unity Physics backend, so headless
    /// callers (CLI) and the engine classify contacts identically. All math is double precision,
    /// queries allocate nothing in the steady state, contacts are stably sorted by
    /// (link index, object id) and robots are iterated in ascending robotId order (AR-04/AR-09).
    /// </summary>
    public sealed class CpuCollisionWorld : ICollisionWorld, ISceneObjectController
    {
        private readonly struct ContactRecord
        {
            internal readonly int LinkIndex;
            internal readonly string OtherId;
            internal readonly ContactInfo Contact;

            internal ContactRecord(int linkIndex, string otherId, ContactInfo contact)
            {
                LinkIndex = linkIndex;
                OtherId = otherId;
                Contact = contact;
            }
        }

        private sealed class ContactBuffer : IReadOnlyList<ContactInfo>
        {
            private readonly ContactInfo[] _items;

            internal ContactBuffer(int capacity)
            {
                _items = new ContactInfo[capacity];
                Count = 0;
            }

            public int Count { get; internal set; }

            public ContactInfo this[int index] => _items[index];

            internal void Set(int index, ContactInfo contact) => _items[index] = contact;

            public IEnumerator<ContactInfo> GetEnumerator()
            {
                for (int index = 0; index < Count; index++)
                {
                    yield return _items[index];
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private sealed class RobotProxy
        {
            internal readonly int RobotId;
            internal readonly int Slot;
            internal readonly int Layer;
            internal readonly RobotColliderDescriptor[] Colliders;
            internal readonly string[] ObjectIds;
            internal readonly CollisionPrimitives.WorldPrimitive[] Primitives;
            internal readonly CorePose[] AppliedLinkPoses = new CorePose[6];
            internal bool HasAppliedLinkPoses;
            internal readonly ContactRecord[] Records;
            internal readonly ContactBuffer Contacts;
            internal readonly ContactRecord[] SelfRecords;
            internal readonly ContactBuffer SelfContacts;
            internal readonly string[] SelfObjectIds = new string[7];

            internal RobotProxy(
                int robotId,
                int slot,
                int layer,
                IReadOnlyList<RobotColliderDescriptor> descriptors,
                int capacity)
            {
                RobotId = robotId;
                Slot = slot;
                Layer = layer;
                Colliders = new RobotColliderDescriptor[descriptors.Count];
                ObjectIds = new string[descriptors.Count];
                Primitives = new CollisionPrimitives.WorldPrimitive[descriptors.Count];
                for (int index = 0; index < descriptors.Count; index++)
                {
                    RobotColliderDescriptor descriptor = descriptors[index];
                    Colliders[index] = descriptor;
                    ObjectIds[index] = "robot" + robotId + "/" + descriptor.LinkName;
                }
                for (int link = 0; link < 6; link++)
                {
                    AppliedLinkPoses[link] = CorePose.Identity;
                }
                for (int link = 1; link <= 6; link++)
                {
                    SelfObjectIds[link] = "robot" + robotId + "/link" + link;
                }
                Records = new ContactRecord[capacity];
                Contacts = new ContactBuffer(capacity);
                SelfRecords = new ContactRecord[capacity];
                SelfContacts = new ContactBuffer(capacity);
                RebuildPrimitives();
            }

            /// <summary>Applies link poses; returns true when any pose changed.</summary>
            internal bool SetLinkPoses(IReadOnlyList<CorePose> linkPoses)
            {
                bool changed = !HasAppliedLinkPoses;
                for (int link = 1; link <= 6; link++)
                {
                    CorePose target = linkPoses[link - 1];
                    if (!changed && AppliedLinkPoses[link - 1].Equals(target))
                    {
                        continue;
                    }
                    AppliedLinkPoses[link - 1] = target;
                    changed = true;
                }
                HasAppliedLinkPoses = true;
                if (changed)
                {
                    RebuildPrimitives();
                }
                return changed;
            }

            internal void RebuildPrimitives()
            {
                for (int index = 0; index < Colliders.Length; index++)
                {
                    RobotColliderDescriptor descriptor = Colliders[index];
                    CorePose pose = descriptor.LinkIndex == 0
                        ? CorePose.Identity
                        : AppliedLinkPoses[descriptor.LinkIndex - 1];
                    Primitives[index] = new CollisionPrimitives.WorldPrimitive(descriptor.Shape, pose);
                }
            }
        }

        private readonly CollisionWorldOptions _options;
        private readonly ILogSink _log;
        private readonly RobotLayerAllocator _allocator = new RobotLayerAllocator();
        private CollisionLayerMatrix _layerMatrix;
        private readonly Dictionary<int, RobotProxy> _robots = new Dictionary<int, RobotProxy>();
        private readonly List<int> _robotOrder = new List<int>();
        private readonly List<SceneObjectDescriptor> _sceneObjects = new List<SceneObjectDescriptor>();
        private readonly List<CollisionPrimitives.WorldPrimitive> _scenePrimitives =
            new List<CollisionPrimitives.WorldPrimitive>();
        private readonly List<bool> _sceneEnabled = new List<bool>();
        private readonly ReadOnlyCollection<SceneObjectDescriptor> _sceneView;
        private readonly Dictionary<string, int> _sceneIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<int, HashSet<string>> _ignoredPairs = new Dictionary<int, HashSet<string>>();
        private readonly HashSet<int> _unregisteredWarned = new HashSet<int>();
        private long _revision;

        /// <summary>Constructs a CPU collision world; the layer matrix defaults to the M05 table.</summary>
        /// <param name="options">Query tuning; defaults when null.</param>
        /// <param name="layerMatrix">Layer detection matrix; defaults when null.</param>
        /// <param name="log">Optional log sink for validation warnings.</param>
        public CpuCollisionWorld(
            CollisionWorldOptions options = null,
            CollisionLayerMatrix layerMatrix = null,
            ILogSink log = null)
        {
            _options = options ?? CollisionWorldOptions.Default;
            _layerMatrix = layerMatrix ?? CollisionLayerMatrix.CreateDefault();
            _log = log;
            _sceneView = _sceneObjects.AsReadOnly();
        }

        /// <inheritdoc/>
        public IReadOnlyList<SceneObjectDescriptor> SceneObjects => _sceneView;

        /// <inheritdoc/>
        public long Revision => _revision;

        /// <inheritdoc/>
        public void RegisterSceneObject(SceneObjectDescriptor descriptor)
        {
            if (string.IsNullOrEmpty(descriptor.ObjectId))
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NullReference,
                    "Scene object requires a non-empty id.");
                return;
            }
            if (!descriptor.Shape.Validate(out string shapeError))
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NullReference,
                    $"Scene object '{descriptor.ObjectId}' has an invalid shape: {shapeError}");
                return;
            }
            if (descriptor.Layer < 0 || descriptor.Layer >= CollisionLayerMatrix.LayerCount)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NullReference,
                    $"Scene object '{descriptor.ObjectId}' has an invalid layer {descriptor.Layer}.");
                return;
            }
            if (_sceneIndexById.ContainsKey(descriptor.ObjectId))
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NullReference,
                    $"Scene object '{descriptor.ObjectId}' is already registered.");
                return;
            }

            _sceneObjects.Add(descriptor);
            _scenePrimitives.Add(new CollisionPrimitives.WorldPrimitive(descriptor.Shape, descriptor.Pose));
            _sceneEnabled.Add(true);
            _sceneIndexById.Add(descriptor.ObjectId, _sceneObjects.Count - 1);
            _revision++;
        }

        /// <inheritdoc/>
        public void UnregisterSceneObject(string objectId)
        {
            if (objectId == null || !_sceneIndexById.TryGetValue(objectId, out int index))
            {
                return;
            }

            _sceneObjects.RemoveAt(index);
            _scenePrimitives.RemoveAt(index);
            _sceneEnabled.RemoveAt(index);
            RebuildSceneIndex();
            _revision++;
        }

        /// <inheritdoc/>
        public Result<bool> RegisterRobot(int robotId, IReadOnlyList<RobotColliderDescriptor> linkColliders)
        {
            if (robotId <= 0)
            {
                return Result<bool>.Fail(ErrorCodes.M5NullReference, "Robot id must be positive.");
            }
            if (_robots.ContainsKey(robotId))
            {
                _log?.Log(LogSeverity.Warning, string.Empty, $"Robot {robotId} is already registered.");
                return Result<bool>.Ok(false);
            }
            if (linkColliders == null || linkColliders.Count == 0)
            {
                return Result<bool>.Fail(ErrorCodes.M5NullReference,
                    "Robot registration requires at least one collider.");
            }
            if (!_allocator.TryAllocate(robotId, out int slot))
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5LayerExhausted,
                    $"No collision layer slot is free for robot {robotId}.");
                return Result<bool>.Fail(ErrorCodes.M5LayerExhausted,
                    "All four collision layer slots are in use.");
            }

            for (int index = 0; index < linkColliders.Count; index++)
            {
                RobotColliderDescriptor descriptor = linkColliders[index];
                if (!descriptor.Shape.Validate(out string error))
                {
                    _allocator.Release(robotId);
                    return Result<bool>.Fail(ErrorCodes.M5NullReference,
                        $"Robot {robotId} link {descriptor.LinkIndex}: " + error);
                }
            }

            int capacity = Math.Max(4, _options.MaxContacts);
            var proxy = new RobotProxy(robotId, slot, CollisionLayers.RobotLayer(slot), linkColliders, capacity);
            _robots.Add(robotId, proxy);
            InsertRobotOrder(robotId);
            _revision++;
            return Result<bool>.Ok(true);
        }

        /// <inheritdoc/>
        public void UnregisterRobot(int robotId)
        {
            if (!_robots.Remove(robotId))
            {
                return;
            }
            _robotOrder.Remove(robotId);
            _allocator.Release(robotId);
            _revision++;
        }

        /// <inheritdoc/>
        public CollisionQueryResult QueryRobot(int robotId, IReadOnlyList<CorePose> linkPoses)
        {
            if (!_robots.TryGetValue(robotId, out RobotProxy proxy))
            {
                WarnUnregisteredOnce(robotId);
                return CollisionQueryResult.Empty;
            }
            if (!ValidateLinkPoses(linkPoses, nameof(QueryRobot)))
            {
                return CollisionQueryResult.Empty;
            }
            proxy.SetLinkPoses(linkPoses);
            return QuerySceneCore(proxy);
        }

        /// <inheritdoc/>
        public CollisionQueryResult QuerySelfCollision(int robotId, IReadOnlyList<CorePose> linkPoses)
        {
            if (!_options.EnableSelfCollision)
            {
                return CollisionQueryResult.Empty;
            }
            if (!_robots.TryGetValue(robotId, out RobotProxy proxy))
            {
                WarnUnregisteredOnce(robotId);
                return CollisionQueryResult.Empty;
            }
            if (!ValidateLinkPoses(linkPoses, nameof(QuerySelfCollision)))
            {
                return CollisionQueryResult.Empty;
            }
            proxy.SetLinkPoses(linkPoses);
            return QuerySelfCore(proxy);
        }

        /// <inheritdoc/>
        public void QueryRobotAndSelf(
            int robotId,
            IReadOnlyList<CorePose> linkPoses,
            out CollisionQueryResult scene,
            out CollisionQueryResult self)
        {
            if (!_robots.TryGetValue(robotId, out RobotProxy proxy))
            {
                WarnUnregisteredOnce(robotId);
                scene = CollisionQueryResult.Empty;
                self = CollisionQueryResult.Empty;
                return;
            }
            if (!ValidateLinkPoses(linkPoses, nameof(QueryRobotAndSelf)))
            {
                scene = CollisionQueryResult.Empty;
                self = CollisionQueryResult.Empty;
                return;
            }
            proxy.SetLinkPoses(linkPoses);
            scene = QuerySceneCore(proxy);
            self = _options.EnableSelfCollision ? QuerySelfCore(proxy) : CollisionQueryResult.Empty;
        }

        /// <inheritdoc/>
        public void SetLayerMatrix(CollisionLayerMatrix matrix)
        {
            _layerMatrix = matrix ?? throw new ArgumentNullException(nameof(matrix));
            _revision++;
        }

        /// <inheritdoc/>
        public void SetPose(string objectId, CorePose worldPose)
        {
            if (objectId == null || !_sceneIndexById.TryGetValue(objectId, out int index))
            {
                return;
            }
            SceneObjectDescriptor descriptor = _sceneObjects[index];
            _sceneObjects[index] = descriptor.WithPose(worldPose);
            _scenePrimitives[index] = new CollisionPrimitives.WorldPrimitive(descriptor.Shape, worldPose);
            _revision++;
        }

        /// <inheritdoc/>
        public void SetCollisionEnabled(string objectId, bool enabled)
        {
            if (objectId == null || !_sceneIndexById.TryGetValue(objectId, out int index))
            {
                return;
            }
            _sceneEnabled[index] = enabled;
            _revision++;
        }

        /// <inheritdoc/>
        public void SetPairIgnored(int robotId, string objectId, bool ignored)
        {
            if (objectId == null)
            {
                return;
            }
            if (!_ignoredPairs.TryGetValue(robotId, out HashSet<string> pairs))
            {
                pairs = new HashSet<string>(StringComparer.Ordinal);
                _ignoredPairs.Add(robotId, pairs);
            }
            if (ignored)
            {
                pairs.Add(objectId);
            }
            else
            {
                pairs.Remove(objectId);
            }
            _revision++;
        }

        private CollisionQueryResult QuerySceneCore(RobotProxy proxy)
        {
            ContactRecord[] records = proxy.Records;
            int capacity = records.Length;
            int count = 0;
            double maxPenetration = 0d;
            double threshold = _options.ThresholdMeters + Tolerances.CollisionPenetration;
            int robotLayer = proxy.Layer;
            int sceneCount = _sceneObjects.Count;

            for (int i = 0; i < proxy.Colliders.Length; i++)
            {
                RobotColliderDescriptor collider = proxy.Colliders[i];
                CollisionPrimitives.WorldPrimitive ours = proxy.Primitives[i];
                int linkIndex = collider.LinkIndex;
                string linkName = collider.LinkName;

                for (int s = 0; s < sceneCount; s++)
                {
                    if (!_sceneEnabled[s])
                    {
                        continue;
                    }
                    SceneObjectDescriptor scene = _sceneObjects[s];
                    if (!_layerMatrix.ShouldDetect(robotLayer, scene.Layer))
                    {
                        continue;
                    }
                    if (IsPairIgnored(proxy.RobotId, scene.ObjectId))
                    {
                        continue;
                    }
                    if (!CollisionPrimitives.TryComputeContact(
                            ours, _scenePrimitives[s],
                            out double depth, out Double3 normal, out Double3 point))
                    {
                        continue;
                    }
                    if (depth <= threshold)
                    {
                        continue;
                    }
                    if (count < capacity)
                    {
                        var contact = new ContactInfo(
                            proxy.RobotId, linkName, scene.ObjectId, point, normal, depth);
                        records[count++] = new ContactRecord(linkIndex, scene.ObjectId, contact);
                        if (depth > maxPenetration)
                        {
                            maxPenetration = depth;
                        }
                    }
                }

                for (int order = 0; order < _robotOrder.Count; order++)
                {
                    int otherId = _robotOrder[order];
                    if (otherId == proxy.RobotId)
                    {
                        continue;
                    }
                    if (!_robots.TryGetValue(otherId, out RobotProxy other))
                    {
                        continue;
                    }
                    if (!_layerMatrix.ShouldDetect(robotLayer, other.Layer))
                    {
                        continue;
                    }
                    for (int j = 0; j < other.Colliders.Length; j++)
                    {
                        if (!CollisionPrimitives.TryComputeContact(
                                ours, other.Primitives[j],
                                out double depth, out Double3 normal, out Double3 point))
                        {
                            continue;
                        }
                        if (depth <= threshold)
                        {
                            continue;
                        }
                        if (count < capacity)
                        {
                            string otherObjectId = other.ObjectIds[j];
                            var contact = new ContactInfo(
                                proxy.RobotId, linkName, otherObjectId, point, normal, depth);
                            records[count++] = new ContactRecord(linkIndex, otherObjectId, contact);
                            if (depth > maxPenetration)
                            {
                                maxPenetration = depth;
                            }
                        }
                    }
                }
            }

            Sort(records, count);
            ContactBuffer buffer = proxy.Contacts;
            buffer.Count = count;
            for (int index = 0; index < count; index++)
            {
                buffer.Set(index, records[index].Contact);
            }
            return new CollisionQueryResult(count > 0, buffer, maxPenetration);
        }

        private CollisionQueryResult QuerySelfCore(RobotProxy proxy)
        {
            ContactRecord[] records = proxy.SelfRecords;
            int capacity = records.Length;
            int count = 0;
            double maxPenetration = 0d;
            double threshold = _options.ThresholdMeters + Tolerances.CollisionPenetration;

            for (int first = 1; first <= 6; first++)
            {
                for (int second = first + 2; second <= 6; second++)
                {
                    bool found = false;
                    double worstDepth = 0d;
                    ContactInfo worst = default;
                    for (int i = 0; i < proxy.Colliders.Length; i++)
                    {
                        if (proxy.Colliders[i].LinkIndex != first)
                        {
                            continue;
                        }
                        CollisionPrimitives.WorldPrimitive shapeA = proxy.Primitives[i];
                        for (int j = 0; j < proxy.Colliders.Length; j++)
                        {
                            if (proxy.Colliders[j].LinkIndex != second)
                            {
                                continue;
                            }
                            if (!CollisionPrimitives.TryComputeContact(
                                    shapeA, proxy.Primitives[j],
                                    out double depth, out Double3 normal, out Double3 point))
                            {
                                continue;
                            }
                            if (depth <= threshold)
                            {
                                continue;
                            }
                            if (!found || depth > worstDepth)
                            {
                                worstDepth = depth;
                                worst = new ContactInfo(
                                    proxy.RobotId,
                                    "link" + first,
                                    proxy.SelfObjectIds[second],
                                    point,
                                    normal,
                                    depth);
                                found = true;
                            }
                        }
                    }
                    if (found && count < capacity)
                    {
                        records[count++] = new ContactRecord(first, proxy.SelfObjectIds[second], worst);
                        if (worstDepth > maxPenetration)
                        {
                            maxPenetration = worstDepth;
                        }
                    }
                }
            }

            Sort(records, count);
            ContactBuffer buffer = proxy.SelfContacts;
            buffer.Count = count;
            for (int index = 0; index < count; index++)
            {
                buffer.Set(index, records[index].Contact);
            }
            return new CollisionQueryResult(count > 0, buffer, maxPenetration);
        }

        private bool ValidateLinkPoses(IReadOnlyList<CorePose> linkPoses, string methodName)
        {
            if (linkPoses == null || linkPoses.Count < 6)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NotInitialized,
                    methodName + " requires six link poses.");
                return false;
            }
            return true;
        }

        private bool IsPairIgnored(int robotId, string objectId) =>
            _ignoredPairs.TryGetValue(robotId, out HashSet<string> pairs) && pairs.Contains(objectId);

        private void WarnUnregisteredOnce(int robotId)
        {
            if (_log == null)
            {
                return;
            }
            if (_unregisteredWarned.Add(robotId))
            {
                _log.Log(LogSeverity.Warning, ErrorCodes.M5NotInitialized,
                    "Robot " + robotId + " is not registered in the collision world.");
            }
        }

        private void InsertRobotOrder(int robotId)
        {
            int index = 0;
            while (index < _robotOrder.Count && _robotOrder[index] < robotId)
            {
                index++;
            }
            _robotOrder.Insert(index, robotId);
        }

        private void RebuildSceneIndex()
        {
            _sceneIndexById.Clear();
            for (int index = 0; index < _sceneObjects.Count; index++)
            {
                _sceneIndexById[_sceneObjects[index].ObjectId] = index;
            }
        }

        private static void Sort(ContactRecord[] records, int count)
        {
            for (int index = 1; index < count; index++)
            {
                ContactRecord current = records[index];
                int position = index - 1;
                while (position >= 0 && Compare(records[position], current) > 0)
                {
                    records[position + 1] = records[position];
                    position--;
                }
                records[position + 1] = current;
            }
        }

        private static int Compare(ContactRecord a, ContactRecord b)
        {
            int byLink = a.LinkIndex.CompareTo(b.LinkIndex);
            return byLink != 0 ? byLink : string.CompareOrdinal(a.OtherId, b.OtherId);
        }
    }
}
