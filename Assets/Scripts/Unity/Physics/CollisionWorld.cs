using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using CorePose = RoboSim.Core.Numerics.Pose;
using RoboSim.Unity;
using RoboSim.World.Collision.Abstractions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoboSim.World.Collision
{
    /// <summary>
    /// Unity Physics backed collision world (M05). Robot links are represented by dedicated proxy
    /// colliders driven by simulation poses; source/render transforms are never moved. Query
    /// buffers are preallocated and contacts are stably sorted by (link, object id).
    /// </summary>
    public sealed class CollisionWorld : ICollisionWorld, ISceneObjectController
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

        private sealed class ShapeProxy
        {
            internal Collider Collider;
        }

        private sealed class LinkProxy
        {
            internal int Index;
            internal string Name;
            internal GameObject Root;
            internal readonly List<ShapeProxy> Shapes = new List<ShapeProxy>();
        }

        private readonly struct ColliderOwner
        {
            internal readonly int RobotId;
            internal readonly string LinkName;
            internal readonly string ObjectId;

            internal ColliderOwner(int robotId, string linkName)
            {
                RobotId = robotId;
                LinkName = linkName;
                ObjectId = "robot" + robotId + "/" + linkName;
            }
        }

        private sealed class RobotProxy
        {
            internal int RobotId;
            internal int Slot;
            internal int Layer;
            internal GameObject Root;
            internal readonly LinkProxy[] Links = new LinkProxy[6];
            internal readonly List<ShapeProxy> BaseShapes = new List<ShapeProxy>();
            internal readonly Collider[] OverlapBuffer;
            internal readonly ContactRecord[] Records;
            internal readonly ContactBuffer Contacts;
            internal readonly ContactRecord[] SelfRecords;
            internal readonly ContactBuffer SelfContacts;
            internal readonly string[] SelfObjectIds = new string[7];
            internal readonly CorePose[] AppliedLinkPoses = new CorePose[6];
            internal bool HasAppliedLinkPoses;

            internal RobotProxy(int robotId, int capacity)
            {
                RobotId = robotId;
                OverlapBuffer = new Collider[capacity];
                Records = new ContactRecord[capacity];
                Contacts = new ContactBuffer(capacity);
                SelfRecords = new ContactRecord[capacity];
                SelfContacts = new ContactBuffer(capacity);
                for (int link = 1; link <= 6; link++)
                {
                    SelfObjectIds[link] = "robot" + robotId + "/link" + link;
                }
            }
        }

        private readonly CollisionWorldOptions _options;
        private readonly ILogSink _log;
        private readonly RobotLayerAllocator _allocator = new RobotLayerAllocator();
        private CollisionLayerMatrix _layerMatrix;
        private readonly Dictionary<int, RobotProxy> _robots = new Dictionary<int, RobotProxy>();
        private readonly Dictionary<Collider, ColliderOwner> _robotColliders = new Dictionary<Collider, ColliderOwner>();
        private readonly List<SceneObjectDescriptor> _sceneObjects = new List<SceneObjectDescriptor>();
        private readonly ReadOnlyCollection<SceneObjectDescriptor> _sceneView;
        private readonly Dictionary<string, int> _sceneIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<Collider, string> _sceneColliders = new Dictionary<Collider, string>();
        private readonly List<GameObject> _sceneProxyRoots = new List<GameObject>();
        private readonly List<Collider> _sceneProxyColliders = new List<Collider>();
        private readonly Dictionary<int, HashSet<string>> _ignoredPairs = new Dictionary<int, HashSet<string>>();
        private readonly HashSet<int> _unregisteredWarned = new HashSet<int>();
        private long _revision;

        /// <summary>Constructs a collision world. <paramref name="layerMatrix"/> defaults to the M05 table.</summary>
        public CollisionWorld(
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

            GameObject root = CreateSceneProxy(descriptor, out Collider collider);
            _sceneObjects.Add(descriptor);
            _sceneProxyRoots.Add(root);
            _sceneProxyColliders.Add(collider);
            _sceneIndexById.Add(descriptor.ObjectId, _sceneObjects.Count - 1);
            _sceneColliders[collider] = descriptor.ObjectId;
            _revision++;
        }

        /// <inheritdoc/>
        public void UnregisterSceneObject(string objectId)
        {
            if (objectId == null || !_sceneIndexById.TryGetValue(objectId, out int index))
            {
                return;
            }

            Collider collider = _sceneProxyColliders[index];
            _sceneColliders.Remove(collider);
            DestroyObject(_sceneProxyRoots[index]);
            _sceneProxyRoots.RemoveAt(index);
            _sceneProxyColliders.RemoveAt(index);
            _sceneObjects.RemoveAt(index);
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
                _log?.Log(LogSeverity.Warning, string.Empty,
                    $"Robot {robotId} is already registered.");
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

            int capacity = Math.Max(4, _options.MaxContacts);
            var proxy = new RobotProxy(robotId, capacity)
            {
                Slot = slot,
                Layer = CollisionLayers.RobotLayer(slot),
            };
            proxy.Root = new GameObject("CollisionProxy_" + robotId);
            proxy.Root.hideFlags = HideFlags.HideAndDontSave;
            // Proxies are registered during startup while 0_Setup is active; unload of the boot
            // scene must not destroy them (issue #165).
            if (Application.isPlaying)
            {
                Object.DontDestroyOnLoad(proxy.Root);
            }

            try
            {
                BuildProxies(proxy, linkColliders);
            }
            catch (ArgumentException exception)
            {
                RemoveColliderMappings(proxy);
                DestroyObject(proxy.Root);
                _allocator.Release(robotId);
                return Result<bool>.Fail(ErrorCodes.M5NullReference, exception.Message);
            }

            _robots.Add(robotId, proxy);
            _revision++;
            return Result<bool>.Ok(true);
        }

        /// <inheritdoc/>
        public void UnregisterRobot(int robotId)
        {
            if (!_robots.TryGetValue(robotId, out RobotProxy proxy))
            {
                return;
            }

            RemoveColliderMappings(proxy);
            DestroyObject(proxy.Root);
            _robots.Remove(robotId);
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
            if (linkPoses == null || linkPoses.Count < 6)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NotInitialized,
                    "QueryRobot requires six link poses.");
                return CollisionQueryResult.Empty;
            }

            if (ApplyPoses(proxy, linkPoses))
            {
                Physics.SyncTransforms();
            }
            return QuerySceneCore(proxy);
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
            if (linkPoses == null || linkPoses.Count < 6)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NotInitialized,
                    "QueryRobotAndSelf requires six link poses.");
                scene = CollisionQueryResult.Empty;
                self = CollisionQueryResult.Empty;
                return;
            }

            // One pose application and one SyncTransforms per step (P-15 / #110).
            if (ApplyPoses(proxy, linkPoses))
            {
                Physics.SyncTransforms();
            }
            scene = QuerySceneCore(proxy);
            self = _options.EnableSelfCollision ? QuerySelfCore(proxy) : CollisionQueryResult.Empty;
        }

        private CollisionQueryResult QuerySceneCore(RobotProxy proxy)
        {
            ContactBuffer buffer = proxy.Contacts;
            ContactRecord[] records = proxy.Records;
            int count = 0;
            double maxPenetration = 0d;
            float threshold = (float)(_options.ThresholdMeters + Tolerances.CollisionPenetration);
            int mask = _layerMatrix.GetMask(proxy.Layer);

            for (int link = 1; link <= 6; link++)
            {
                LinkProxy linkProxy = proxy.Links[link - 1];
                QueryShapes(proxy, link, linkProxy.Name, linkProxy.Shapes, mask, threshold,
                    records, ref count, ref maxPenetration);
            }
            QueryShapes(proxy, 0, "base", proxy.BaseShapes, mask, threshold,
                records, ref count, ref maxPenetration);

            Sort(records, count);
            buffer.Count = count;
            for (int index = 0; index < count; index++)
            {
                buffer.Set(index, records[index].Contact);
            }

            return new CollisionQueryResult(count > 0, buffer, maxPenetration);
        }

        private void QueryShapes(
            RobotProxy proxy,
            int linkIndex,
            string linkName,
            List<ShapeProxy> shapes,
            int mask,
            float threshold,
            ContactRecord[] records,
            ref int count,
            ref double maxPenetration)
        {
            int robotId = proxy.RobotId;
            foreach (ShapeProxy shape in shapes)
            {
                int hits = Overlap(shape.Collider, proxy.OverlapBuffer, mask);
                for (int index = 0; index < hits; index++)
                {
                    Collider other = proxy.OverlapBuffer[index];
                    if (other == null || other == shape.Collider)
                    {
                        continue;
                    }

                    if (!TryResolveOther(other, out string otherId, out int otherRobotId))
                    {
                        continue;
                    }
                    if (otherRobotId > 0)
                    {
                        if (otherRobotId == robotId)
                        {
                            continue;
                        }
                    }
                    else if (IsPairIgnored(robotId, otherId))
                    {
                        continue;
                    }

                    if (!TryCreateContact(shape.Collider, other, robotId, linkName, otherId,
                            threshold, out ContactInfo contact))
                    {
                        continue;
                    }

                    if (count < records.Length)
                    {
                        records[count++] = new ContactRecord(linkIndex, otherId, contact);
                        if (contact.Penetration > maxPenetration)
                        {
                            maxPenetration = contact.Penetration;
                        }
                    }
                }
            }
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
            if (linkPoses == null || linkPoses.Count < 6)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NotInitialized,
                    "QuerySelfCollision requires six link poses.");
                return CollisionQueryResult.Empty;
            }

            if (ApplyPoses(proxy, linkPoses))
            {
                Physics.SyncTransforms();
            }
            return QuerySelfCore(proxy);
        }

        private CollisionQueryResult QuerySelfCore(RobotProxy proxy)
        {
            int robotId = proxy.RobotId;
            ContactRecord[] records = proxy.SelfRecords;
            int count = 0;
            double maxPenetration = 0d;
            float threshold = (float)(_options.ThresholdMeters + Tolerances.CollisionPenetration);

            for (int first = 1; first <= 6; first++)
            {
                LinkProxy linkA = proxy.Links[first - 1];
                if (linkA.Shapes.Count == 0)
                {
                    continue;
                }

                for (int second = first + 1; second <= 6; second++)
                {
                    if (second - first == 1)
                    {
                        continue; // adjacent links are intentionally excluded
                    }

                    LinkProxy linkB = proxy.Links[second - 1];
                    if (linkB.Shapes.Count == 0)
                    {
                        continue;
                    }

                    ContactInfo worst = default;
                    bool found = false;
                    foreach (ShapeProxy shapeA in linkA.Shapes)
                    {
                        foreach (ShapeProxy shapeB in linkB.Shapes)
                        {
                            if (!shapeA.Collider.bounds.Intersects(shapeB.Collider.bounds))
                            {
                                continue;
                            }
                            if (!TryCreateContact(shapeA.Collider, shapeB.Collider, robotId,
                                    linkA.Name, proxy.SelfObjectIds[second], threshold, out ContactInfo contact))
                            {
                                continue;
                            }
                            if (!found || contact.Penetration > worst.Penetration)
                            {
                                worst = contact;
                                found = true;
                            }
                        }
                    }

                    if (found && count < records.Length)
                    {
                        records[count++] = new ContactRecord(first, proxy.SelfObjectIds[second], worst);
                        if (worst.Penetration > maxPenetration)
                        {
                            maxPenetration = worst.Penetration;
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

            Collider collider = _sceneProxyColliders[index];
            UnityEngine.Pose pose = SimulationCoordinateMapper.ToUnityPose(worldPose);
            collider.transform.SetPositionAndRotation(pose.position, pose.rotation);
            _sceneObjects[index] = _sceneObjects[index].WithPose(worldPose);
            _revision++;
        }

        /// <inheritdoc/>
        public void SetCollisionEnabled(string objectId, bool enabled)
        {
            if (objectId == null || !_sceneIndexById.TryGetValue(objectId, out int index))
            {
                return;
            }
            _sceneProxyColliders[index].enabled = enabled;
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

        private void BuildProxies(RobotProxy proxy, IReadOnlyList<RobotColliderDescriptor> descriptors)
        {
            for (int link = 1; link <= 6; link++)
            {
                var root = new GameObject("link" + link + "_proxy");
                root.hideFlags = HideFlags.HideAndDontSave;
                root.layer = proxy.Layer;
                root.transform.SetParent(proxy.Root.transform, false);
                proxy.Links[link - 1] = new LinkProxy
                {
                    Index = link,
                    Name = "link" + link,
                    Root = root,
                };
            }

            for (int index = 0; index < descriptors.Count; index++)
            {
                RobotColliderDescriptor descriptor = descriptors[index];
                if (!descriptor.Shape.Validate(out string shapeError))
                {
                    throw new ArgumentException(
                        $"Robot {proxy.RobotId} link {descriptor.LinkIndex}: " + shapeError);
                }

                if (descriptor.LinkIndex == 0)
                {
                    ShapeProxy baseShape = CreateShapeProxy(
                        descriptor.Shape, proxy.Root.transform, proxy.Layer, "base_" + index);
                    proxy.BaseShapes.Add(baseShape);
                    _robotColliders[baseShape.Collider] = new ColliderOwner(proxy.RobotId, "base");
                }
                else
                {
                    LinkProxy link = proxy.Links[descriptor.LinkIndex - 1];
                    ShapeProxy shape = CreateShapeProxy(
                        descriptor.Shape, link.Root.transform, proxy.Layer, link.Name + "_" + index);
                    link.Shapes.Add(shape);
                    _robotColliders[shape.Collider] = new ColliderOwner(proxy.RobotId, link.Name);
                }
            }
        }

        private static ShapeProxy CreateShapeProxy(
            CollisionShape shape, Transform parent, int layer, string name)
        {
            var shapeObject = new GameObject(name + "_proxy");
            shapeObject.hideFlags = HideFlags.HideAndDontSave;
            shapeObject.layer = layer;
            shapeObject.transform.SetParent(parent, false);
            shapeObject.transform.localPosition = Vector3.zero;
            shapeObject.transform.localRotation = Quaternion.identity;
            shapeObject.transform.localScale = Vector3.one;

            Collider collider = AttachShapeCollider(shapeObject, shape);
            collider.isTrigger = false;
            return new ShapeProxy { Collider = collider };
        }

        private static GameObject CreateSceneProxy(SceneObjectDescriptor descriptor, out Collider collider)
        {
            var root = new GameObject("SceneProxy_" + descriptor.ObjectId);
            root.hideFlags = HideFlags.HideAndDontSave;
            root.layer = descriptor.Layer;
            // Scene objects can be registered after 0_Setup unloads (scenario switch in Play Mode).
            if (Application.isPlaying)
            {
                Object.DontDestroyOnLoad(root);
            }

            UnityEngine.Pose pose = SimulationCoordinateMapper.ToUnityPose(descriptor.Pose);
            root.transform.SetPositionAndRotation(pose.position, pose.rotation);
            collider = AttachShapeCollider(root, descriptor.Shape);
            collider.isTrigger = false;
            return root;
        }

        private static Collider AttachShapeCollider(GameObject host, CollisionShape shape)
        {
            switch (shape.Kind)
            {
                case CollisionShapeKind.Box:
                {
                    var box = host.AddComponent<BoxCollider>();
                    box.center = ToUnityLocal(shape.Center);
                    box.size = new Vector3((float)shape.Size.X, (float)shape.Size.Z, (float)shape.Size.Y);
                    return box;
                }
                case CollisionShapeKind.Capsule:
                {
                    var capsule = host.AddComponent<CapsuleCollider>();
                    capsule.center = ToUnityLocal(shape.Center);
                    capsule.radius = (float)shape.Radius;
                    capsule.height = (float)shape.Height;
                    capsule.direction = ToUnityAxis(shape.Axis);
                    return capsule;
                }
                case CollisionShapeKind.Sphere:
                {
                    var sphere = host.AddComponent<SphereCollider>();
                    sphere.center = ToUnityLocal(shape.Center);
                    sphere.radius = (float)shape.Radius;
                    return sphere;
                }
                default:
                    throw new ArgumentException("Unsupported collision shape kind: " + shape.Kind);
            }
        }

        /// <summary>Simulation-local vector (Z-up) to Unity-local vector (Y-up): (x, y, z) -> (x, z, -y).</summary>
        private static Vector3 ToUnityLocal(Double3 value) =>
            new Vector3((float)value.X, (float)value.Z, (float)-value.Y);

        /// <summary>Simulation local axis index (X/Y/Z) to Unity capsule direction index.</summary>
        private static int ToUnityAxis(int simulationAxis) => simulationAxis switch
        {
            0 => 0,
            1 => 2,
            _ => 1,
        };

        private static int Overlap(Collider collider, Collider[] buffer, int mask)
        {
            switch (collider)
            {
                case BoxCollider box:
                {
                    Transform transform = box.transform;
                    Vector3 center = transform.TransformPoint(box.center);
                    Vector3 halfExtents = Vector3.Scale(box.size * 0.5f, Abs(transform.lossyScale));
                    return Physics.OverlapBoxNonAlloc(center, halfExtents, buffer,
                        transform.rotation, mask, QueryTriggerInteraction.Ignore);
                }
                case CapsuleCollider capsule:
                {
                    Transform transform = capsule.transform;
                    float scale = MaxAbs(transform.lossyScale);
                    Vector3 axis = transform.TransformDirection(AxisVector(capsule.direction)).normalized;
                    Vector3 center = transform.TransformPoint(capsule.center);
                    float radius = capsule.radius * scale;
                    float halfHeight = Mathf.Max(0f, capsule.height * 0.5f * scale - radius);
                    return Physics.OverlapCapsuleNonAlloc(center - axis * halfHeight, center + axis * halfHeight,
                        radius, buffer, mask, QueryTriggerInteraction.Ignore);
                }
                case SphereCollider sphere:
                {
                    Transform transform = sphere.transform;
                    Vector3 center = transform.TransformPoint(sphere.center);
                    float radius = sphere.radius * MaxAbs(transform.lossyScale);
                    return Physics.OverlapSphereNonAlloc(center, radius, buffer, mask,
                        QueryTriggerInteraction.Ignore);
                }
                default:
                    return 0;
            }
        }

        private bool TryCreateContact(
            Collider ours,
            Collider other,
            int robotId,
            string linkName,
            string otherObjectId,
            float threshold,
            out ContactInfo contact)
        {
            contact = default;
            if (!Physics.ComputePenetration(
                    ours, ours.transform.position, ours.transform.rotation,
                    other, other.transform.position, other.transform.rotation,
                    out Vector3 direction, out float distance))
            {
                return false;
            }
            if (float.IsNaN(distance) || float.IsInfinity(distance) || distance <= threshold)
            {
                return false;
            }

            Vector3 point = other.ClosestPoint(ours.bounds.center);
            contact = new ContactInfo(
                robotId,
                linkName,
                otherObjectId,
                SimulationCoordinateMapper.ToSimulationPosition(point),
                SimulationCoordinateMapper.ToSimulationDirection(direction),
                distance);
            return true;
        }

        private bool TryResolveOther(Collider collider, out string objectId, out int otherRobotId)
        {
            if (_sceneColliders.TryGetValue(collider, out objectId))
            {
                otherRobotId = 0;
                return true;
            }
            if (_robotColliders.TryGetValue(collider, out ColliderOwner owner))
            {
                objectId = owner.ObjectId;
                otherRobotId = owner.RobotId;
                return true;
            }
            objectId = null;
            otherRobotId = 0;
            return false;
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

        private static bool ApplyPoses(RobotProxy proxy, IReadOnlyList<CorePose> linkPoses)
        {
            bool changed = !proxy.HasAppliedLinkPoses;
            for (int link = 1; link <= 6; link++)
            {
                CorePose target = linkPoses[link - 1];
                if (!changed && proxy.AppliedLinkPoses[link - 1].Equals(target))
                {
                    continue;
                }

                LinkProxy linkProxy = proxy.Links[link - 1];
                UnityEngine.Pose pose = SimulationCoordinateMapper.ToUnityPose(target);
                linkProxy.Root.transform.SetPositionAndRotation(pose.position, pose.rotation);
                proxy.AppliedLinkPoses[link - 1] = target;
                changed = true;
            }
            proxy.HasAppliedLinkPoses = true;
            return changed;
        }

        private void RemoveColliderMappings(RobotProxy proxy)
        {
            for (int link = 1; link <= 6; link++)
            {
                foreach (ShapeProxy shape in proxy.Links[link - 1].Shapes)
                {
                    _robotColliders.Remove(shape.Collider);
                }
            }
            foreach (ShapeProxy shape in proxy.BaseShapes)
            {
                _robotColliders.Remove(shape.Collider);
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

        private void RebuildSceneIndex()
        {
            _sceneIndexById.Clear();
            for (int index = 0; index < _sceneObjects.Count; index++)
            {
                _sceneIndexById[_sceneObjects[index].ObjectId] = index;
            }
        }

        private static Vector3 AxisVector(int direction) => direction switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };

        private static Vector3 Abs(Vector3 value) =>
            new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));

        private static float MaxAbs(Vector3 value) =>
            Mathf.Max(Mathf.Abs(value.x), Mathf.Max(Mathf.Abs(value.y), Mathf.Abs(value.z)));

        private static void DestroyObject(Object target)
        {
            if (target == null)
            {
                return;
            }
            if (Application.isPlaying)
            {
                Object.Destroy(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
