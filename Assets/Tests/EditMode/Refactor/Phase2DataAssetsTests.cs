using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.App.Managers.Assets;
using RoboSim.App.Managers.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoboSim.Tests.EditMode.Refactor
{
    /// <summary>
    /// Stage-R W6 EditMode tests: GlobalDataMgr async/cache/merge/failure/cancel behaviour and
    /// GlobalAssetsMgr facade merge/release/progress/failure behaviour, driven deterministically
    /// through fake fetchers/backends (no real IO, no Addressables dependency in the unit tests).
    /// </summary>
    public sealed class Phase2DataAssetsTests
    {
        /// <summary>Minimal coroutine driver that also flattens nested IEnumerators like Unity does.</summary>
        private sealed class Pump
        {
            private readonly Stack<IEnumerator> _stack = new Stack<IEnumerator>();

            public Pump(IEnumerator root)
            {
                _stack.Push(root);
            }

            public bool Finished => _stack.Count == 0;

            public void Step()
            {
                while (_stack.Count > 0)
                {
                    IEnumerator top = _stack.Peek();
                    if (!top.MoveNext())
                    {
                        _stack.Pop();
                        continue;
                    }

                    if (top.Current is IEnumerator nested)
                    {
                        _stack.Push(nested);
                        continue;
                    }

                    return;
                }
            }

            public void RunToEnd(int maxSteps = 1000)
            {
                int guard = 0;
                while (!Finished && guard++ < maxSteps)
                {
                    Step();
                }

                Assert.IsTrue(Finished, "Coroutine did not finish within " + maxSteps + " steps.");
            }
        }

        private sealed class FakeFetcher : ITextFetcher
        {
            public int Calls;
            public int FramesBeforeComplete = 2;
            public string Text = "{\"ok\":true}";
            public bool Fail;
            public string ErrorCode = "ERR-R6-002";
            public string ErrorMessage = "fake failure";
            public bool Aborted;

            public IEnumerator Fetch(string url, Action<DataLoadResult> onCompleted, Action<Action> registerAbort)
            {
                Calls++;
                registerAbort?.Invoke(() => Aborted = true);
                for (int frame = 0; frame < FramesBeforeComplete; frame++)
                {
                    if (Aborted)
                    {
                        break;
                    }

                    yield return null;
                }

                if (Aborted)
                {
                    onCompleted(DataLoadResult.Fail("aborted", "aborted"));
                }
                else if (Fail)
                {
                    onCompleted(DataLoadResult.Fail(ErrorCode, ErrorMessage));
                }
                else
                {
                    onCompleted(DataLoadResult.Ok(Text));
                }
            }
        }

        private GameObject _host;

        [TearDown]
        public void TearDown()
        {
            DestroyCreatedObjects();
            if (_host != null)
            {
                Object.DestroyImmediate(_host);
                _host = null;
            }
        }

        private GlobalDataMgr CreateDataMgr(FakeFetcher fetcher)
        {
            _host = new GameObject("DataMgrTestHost");
            var manager = _host.AddComponent<GlobalDataMgr>();
            manager.ConfigureFetcher(fetcher);
            return manager;
        }

        [Test]
        public void NormalizeKey_StripsAssetsPrefixAndRejectsTraversal()
        {
            Assert.AreEqual("Robots/IRB1200/irb1200_5_90.json", GlobalDataMgr.NormalizeKey("Robots/IRB1200/irb1200_5_90.json"));
            Assert.AreEqual("Robots/IRB1200/a.json", GlobalDataMgr.NormalizeKey("Assets/StreamingAssets/Robots/IRB1200/a.json"));
            Assert.AreEqual("Scenarios/Welding/scenario.json", GlobalDataMgr.NormalizeKey("Assets\\Scenarios\\Welding\\scenario.json"));
            Assert.IsNull(GlobalDataMgr.NormalizeKey(""));
            Assert.IsNull(GlobalDataMgr.NormalizeKey("   "));
            Assert.IsNull(GlobalDataMgr.NormalizeKey("Assets/../../secret.json"));
        }

        [Test]
        public void ReadText_ConcurrentSameKey_MergesIntoOneFetchAndCaches()
        {
            var fetcher = new FakeFetcher { FramesBeforeComplete = 8, Text = "{\"model\":\"irb1200\"}" };
            GlobalDataMgr manager = CreateDataMgr(fetcher);

            DataLoadResult first = default;
            DataLoadResult second = default;
            var pumpA = new Pump(manager.ReadText("Robots/IRB1200/irb1200_5_90.json", result => first = result));
            var pumpB = new Pump(manager.ReadText("Assets/StreamingAssets/Robots/IRB1200/irb1200_5_90.json", result => second = result));

            for (int step = 0; step < 4; step++)
            {
                pumpA.Step();
                pumpB.Step();
            }

            Assert.AreEqual(1, fetcher.Calls, "Concurrent reads of the same key must share one fetch.");
            Assert.AreEqual(1, manager.InFlightCount);
            pumpA.RunToEnd();
            pumpB.RunToEnd();

            Assert.IsTrue(first.IsSuccess, first.ErrorCode + ": " + first.Message);
            Assert.IsTrue(second.IsSuccess);
            Assert.AreEqual(fetcher.Text, first.Text);
            Assert.AreEqual(fetcher.Text, second.Text);
            Assert.AreEqual(0, manager.InFlightCount);
            Assert.AreEqual(1, manager.CachedCount);
            Assert.IsTrue(manager.TryGetCached("Robots/IRB1200/irb1200_5_90.json", out string cached));
            Assert.AreEqual(fetcher.Text, cached);

            DataLoadResult third = default;
            var pumpC = new Pump(manager.ReadText("Robots/IRB1200/irb1200_5_90.json", result => third = result));
            pumpC.RunToEnd();
            Assert.IsTrue(third.IsSuccess);
            Assert.AreEqual(1, fetcher.Calls, "A cached key must not fetch again.");
        }

        [Test]
        public void ReadText_Failure_ReturnsExplicitErrorAndIsNotCached()
        {
            var fetcher = new FakeFetcher { FramesBeforeComplete = 1, Fail = true, ErrorCode = "ERR-R6-002", ErrorMessage = "disk gone" };
            GlobalDataMgr manager = CreateDataMgr(fetcher);

            DataLoadResult result = default;
            new Pump(manager.ReadText("Scenarios/Welding/scenario.json", value => result = value)).RunToEnd();

            Assert.IsFalse(result.IsSuccess);
            Assert.IsFalse(result.IsCancelled);
            Assert.AreEqual("ERR-R6-002", result.ErrorCode);
            StringAssert.Contains("disk gone", result.Message);
            Assert.AreEqual(0, manager.CachedCount);
            Assert.AreEqual(0, manager.InFlightCount);

            new Pump(manager.ReadText("Scenarios/Welding/scenario.json", _ => { })).RunToEnd();
            Assert.AreEqual(2, fetcher.Calls, "Failed reads must not be cached.");
        }

        [Test]
        public void ReadText_InvalidKey_FailsWithInvalidKeyCode()
        {
            var fetcher = new FakeFetcher();
            GlobalDataMgr manager = CreateDataMgr(fetcher);
            DataLoadResult result = default;
            new Pump(manager.ReadText("../escape.json", value => result = value)).RunToEnd();

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(GlobalDataMgr.InvalidKeyCode, result.ErrorCode);
            Assert.AreEqual(0, fetcher.Calls);
        }

        [Test]
        public void ReadText_Cancelled_AbortsRequestAndReportsCancelled()
        {
            var fetcher = new FakeFetcher { FramesBeforeComplete = 100 };
            GlobalDataMgr manager = CreateDataMgr(fetcher);
            DataLoadResult result = default;
            var pump = new Pump(manager.ReadText("Robots/IRB2600/irb2600_12_165.json", value => result = value));
            pump.Step();
            pump.Step();
            Assert.AreEqual(1, manager.InFlightCount);

            Assert.IsTrue(manager.Cancel("Robots/IRB2600/irb2600_12_165.json"));
            pump.RunToEnd();

            Assert.IsTrue(fetcher.Aborted);
            Assert.IsTrue(result.IsCancelled);
            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("ERR-R6-003", result.ErrorCode);
            Assert.AreEqual(0, manager.CachedCount);
            Assert.AreEqual(0, manager.InFlightCount);
        }

        [Test]
        public void ReadText_CacheRelease_ForcesFreshFetch()
        {
            var fetcher = new FakeFetcher { FramesBeforeComplete = 0 };
            GlobalDataMgr manager = CreateDataMgr(fetcher);
            DataLoadResult first = default;
            new Pump(manager.ReadText("Scenarios/PickAndPlace/scenario.json", value => first = value)).RunToEnd();
            Assert.IsTrue(first.IsSuccess);
            Assert.IsTrue(manager.ReleaseCache("Scenarios/PickAndPlace/scenario.json"));
            Assert.IsFalse(manager.TryGetCached("Scenarios/PickAndPlace/scenario.json", out _));

            DataLoadResult second = default;
            new Pump(manager.ReadText("Scenarios/PickAndPlace/scenario.json", value => second = value)).RunToEnd();
            Assert.IsTrue(second.IsSuccess);
            Assert.AreEqual(2, fetcher.Calls);
        }

        private sealed class FakeOperation : IAssetOperation
        {
            public bool DoneFlag;
            public bool OkFlag = true;
            public float Progress;
            public Object ObjectResult;
            public string ErrorText = string.Empty;

            public bool IsDone => DoneFlag;
            public float PercentComplete => Progress;
            public bool Succeeded => OkFlag;
            public Object Result => ObjectResult;
            public string Error => ErrorText;
        }

        private sealed class FakeBackend : IAssetBackend
        {
            public int LoadCalls;
            public int InstantiateCalls;
            public int ReleaseLoadCalls;
            public int ReleaseInstanceCalls;
            public FakeOperation LastOperation;

            public IAssetOperation LoadAsset<T>(string key) where T : Object
            {
                LoadCalls++;
                LastOperation = new FakeOperation { Progress = 0.25f };
                return LastOperation;
            }

            public IAssetOperation Instantiate(string key, Transform parent, bool instantiateInWorldSpace)
            {
                InstantiateCalls++;
                LastOperation = new FakeOperation { Progress = 0.1f };
                return LastOperation;
            }

            public void ReleaseLoad(IAssetOperation operation) => ReleaseLoadCalls++;

            public bool ReleaseInstance(GameObject instance)
            {
                ReleaseInstanceCalls++;
                return true;
            }
        }

        private GlobalAssetsMgr CreateAssetsMgr(FakeBackend backend)
        {
            _host = new GameObject("AssetsMgrTestHost");
            var manager = _host.AddComponent<GlobalAssetsMgr>();
            manager.ConfigureBackend(backend);
            return manager;
        }

        private readonly List<Object> _createdObjects = new List<Object>();

        public void DestroyCreatedObjects()
        {
            for (int index = 0; index < _createdObjects.Count; index++)
            {
                if (_createdObjects[index] != null)
                {
                    Object.DestroyImmediate(_createdObjects[index]);
                }
            }

            _createdObjects.Clear();
        }

        private GameObject CreateObject(string name)
        {
            var created = new GameObject(name);
            _createdObjects.Add(created);
            return created;
        }

        [Test]
        public void LoadAsset_ConcurrentSameKey_MergesIntoOneBackendHandleAndReleases()
        {
            var backend = new FakeBackend();
            GlobalAssetsMgr manager = CreateAssetsMgr(backend);
            GameObject asset = CreateObject("IRB1200_Asset");

            AssetLoadResult<GameObject> first = default;
            AssetLoadResult<GameObject> second = default;
            var pumpA = new Pump(manager.LoadAsset<GameObject>("robots/irb1200", result => first = result, null));
            var pumpB = new Pump(manager.LoadAsset<GameObject>("robots/irb1200", result => second = result, null));
            pumpA.Step();
            pumpB.Step();
            Assert.AreEqual(1, backend.LoadCalls, "Duplicate in-flight load must reuse the registered handle.");
            Assert.AreEqual(1, manager.HandleCount);

            // Progress reaches the waiting caller while the operation is in flight.
            float observedProgress = 0f;
            var pumpC = new Pump(manager.LoadAsset<GameObject>("robots/irb1200", _ => { }, value => observedProgress = value));
            backend.LastOperation.Progress = 0.6f;
            pumpC.Step();
            Assert.GreaterOrEqual(observedProgress, 0.6f);

            backend.LastOperation.ObjectResult = asset;
            backend.LastOperation.DoneFlag = true;
            pumpA.RunToEnd();
            pumpB.RunToEnd();
            pumpC.RunToEnd();

            Assert.IsTrue(first.IsSuccess, first.ErrorCode + ": " + first.Message);
            Assert.AreEqual(asset, first.Asset);
            Assert.IsTrue(second.IsSuccess);
            Assert.AreEqual(asset, second.Asset);
            Assert.AreEqual(1, backend.LoadCalls);
            Assert.AreEqual(1, manager.HandleCount);
            Assert.IsTrue(manager.TryGetLoaded<GameObject>("robots/irb1200", out GameObject loaded));
            Assert.AreEqual(asset, loaded);

            Assert.IsTrue(manager.Release("robots/irb1200"));
            Assert.AreEqual(1, backend.ReleaseLoadCalls);
            Assert.AreEqual(0, manager.HandleCount);
            Assert.IsFalse(manager.Release("robots/irb1200"), "Release must be idempotent.");
            Assert.IsFalse(manager.TryGetLoaded<GameObject>("robots/irb1200", out _));

            var pumpReload = new Pump(manager.LoadAsset<GameObject>("robots/irb1200", _ => { }, null));
            pumpReload.Step();
            backend.LastOperation.ObjectResult = asset;
            backend.LastOperation.DoneFlag = true;
            pumpReload.RunToEnd();
            Assert.AreEqual(2, backend.LoadCalls, "After Release the next load creates a fresh handle.");
        }

        [Test]
        public void LoadAsset_BackendFailure_ReturnsExplicitLoadFailedCode()
        {
            var backend = new FakeBackend();
            GlobalAssetsMgr manager = CreateAssetsMgr(backend);
            AssetLoadResult<GameObject> result = default;
            var pump = new Pump(manager.LoadAsset<GameObject>("robots/missing", value => result = value, null));
            pump.Step();
            backend.LastOperation.OkFlag = false;
            backend.LastOperation.ErrorText = "key not found";
            backend.LastOperation.DoneFlag = true;
            pump.RunToEnd();

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(GlobalAssetsMgr.LoadFailedCode, result.ErrorCode);
            StringAssert.Contains("key not found", result.Message);
            Assert.IsNull(result.Asset);
            Assert.AreEqual(1, manager.HandleCount, "Failed handles stay registered until released.");
            Assert.IsTrue(manager.Release("robots/missing"));
        }

        [Test]
        public void LoadAsset_InvalidKeyAndTypeMismatch_ReturnStableCodes()
        {
            var backend = new FakeBackend();
            GlobalAssetsMgr manager = CreateAssetsMgr(backend);
            AssetLoadResult<GameObject> empty = default;
            new Pump(manager.LoadAsset<GameObject>(string.Empty, value => empty = value, null)).RunToEnd();
            Assert.IsFalse(empty.IsSuccess);
            Assert.AreEqual(GlobalAssetsMgr.InvalidKeyCode, empty.ErrorCode);
            Assert.AreEqual(0, backend.LoadCalls);

            var first = new Pump(manager.LoadAsset<GameObject>("robots/irb1200", _ => { }, null));
            first.Step();
            backend.LastOperation.ObjectResult = CreateObject("asset");
            backend.LastOperation.DoneFlag = true;
            first.RunToEnd();

            AssetLoadResult<Texture2D> mismatch = default;
            new Pump(manager.LoadAsset<Texture2D>("robots/irb1200", value => mismatch = value, null)).RunToEnd();
            Assert.IsFalse(mismatch.IsSuccess);
            Assert.AreEqual(GlobalAssetsMgr.TypeMismatchCode, mismatch.ErrorCode);
            Assert.AreEqual(1, backend.LoadCalls);
        }

        [Test]
        public void InstantiateAndReleaseInstance_TracksInstanceByKey()
        {
            var backend = new FakeBackend();
            GlobalAssetsMgr manager = CreateAssetsMgr(backend);
            GameObject instance = CreateObject("Welding_Instance");
            AssetLoadResult<GameObject> result = default;
            var pump = new Pump(manager.Instantiate("scenarios/welding", null, false, value => result = value, null));
            pump.Step();
            backend.LastOperation.ObjectResult = instance;
            backend.LastOperation.DoneFlag = true;
            pump.RunToEnd();

            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual(instance, result.Asset);
            Assert.AreEqual(1, backend.InstantiateCalls);
            Assert.AreEqual(1, manager.InstanceCount);
            Assert.IsFalse(manager.ReleaseInstance("scenarios/other", instance));
            Assert.IsFalse(manager.ReleaseInstance("scenarios/welding", null));
            Assert.IsTrue(manager.ReleaseInstance("scenarios/welding", instance));
            Assert.AreEqual(1, backend.ReleaseInstanceCalls);
            Assert.AreEqual(0, manager.InstanceCount);
            Assert.IsFalse(manager.ReleaseInstance("scenarios/welding", instance), "Second release must be a no-op.");
        }
    }
}
