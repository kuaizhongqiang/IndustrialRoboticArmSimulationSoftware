using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.Tests.EditMode.Refactor
{
    /// <summary>
    /// Stage-R W3 tests: the pure computation assemblies (RoboSim.World, RoboSim.World.Abstractions,
    /// RoboSim.Core) carry no UnityEngine reference and the engine-free query contract is the one
    /// used by robot/world algorithms.
    /// </summary>
    public sealed class WorldBoundaryTests
    {
        private static void AssertNoUnityEngineReference(Type type)
        {
            string[] referenced = type.Assembly.GetReferencedAssemblies().Select(name => name.Name).ToArray();
            foreach (string name in referenced)
            {
                Assert.IsFalse(
                    name == "UnityEngine" || name.StartsWith("UnityEngine.", StringComparison.Ordinal),
                    type.Assembly.GetName().Name + " must not reference " + name);
            }
        }

        [Test]
        public void WorldAssembly_DoesNotReferenceUnityEngine()
        {
            AssertNoUnityEngineReference(typeof(ReachabilityChecker));
            AssertNoUnityEngineReference(typeof(ICollisionQuery));
            AssertNoUnityEngineReference(typeof(RoboSim.Core.SimConstants));
        }

        [Test]
        public void WorldAsmdef_HasNoEngineReferencesEnabled()
        {
            string root = Directory.GetCurrentDirectory();
            Assert.IsTrue(File.Exists(Path.Combine(root, "Assets", "Scripts", "World", "RoboSim.World.asmdef")));
            string world = File.ReadAllText(Path.Combine(root, "Assets", "Scripts", "World", "RoboSim.World.asmdef"));
            string abstractions = File.ReadAllText(Path.Combine(root, "Assets", "Scripts", "World", "Abstractions", "RoboSim.World.Abstractions.asmdef"));
            StringAssert.Contains("\"noEngineReferences\": true", world);
            StringAssert.Contains("\"noEngineReferences\": true", abstractions);
            StringAssert.DoesNotContain("RoboSim.Unity", world);
        }

        [Test]
        public void CollisionQueryContract_IsImplementedByUnityCollisionWorld()
        {
            Assert.IsTrue(typeof(ICollisionQuery).IsAssignableFrom(typeof(RoboSim.World.Collision.CollisionWorld)));
            Assert.IsTrue(typeof(ICollisionQuery).IsInterface);
        }

        [Test]
        public void CoreSources_LiveOnlyInRepositoryRootCore()
        {
            string root = Directory.GetCurrentDirectory();
            Assert.IsTrue(Directory.Exists(Path.Combine(root, "Core")));
            Assert.IsTrue(File.Exists(Path.Combine(root, "Core", "RoboSim.Core.asmdef")));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "Assets", "Scripts", "Core")),
                "Assets/Scripts/Core must be removed after the W2 migration to root Core/.");
        }
    }
}
