using System;
using System.Reflection;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MineOnline.Tests
{
    public sealed class GameModeServicesTests
    {
        private sealed class LocalOnlyMode : GameModeDefinition
        {
            public override GameModeRuntime CreateRuntime() => new VoxalonGameModeRuntime();
        }

        private sealed class CustomMining : ILocalMiningService
        {
            public MiningRuleResult Resolve(BlockType block, Items item, ItemComponents components) =>
                new MiningRuleResult(true, true, .25f);
        }

        private sealed class MemoryStore : ILocalSessionStore
        {
            private readonly Dictionary<string, string> values = new Dictionary<string, string>();
            public int Saves;
            public bool HasKey(string key) => values.ContainsKey(key);
            public int GetInt(string key, int fallback = 0) => values.TryGetValue(key, out string value) ? int.Parse(value) : fallback;
            public string GetString(string key) => values.TryGetValue(key, out string value) ? value : "";
            public void SetInt(string key, int value) => values[key] = value.ToString();
            public void SetString(string key, string value) => values[key] = value;
            public void DeleteKey(string key) => values.Remove(key);
            public void Save() => Saves++;
        }

        private sealed class MiningMode : GameModeRuntime
        {
            public readonly ILocalMiningService Mining = new CustomMining();
            public override void ConfigureLocalServices(LocalGameServicesBuilder services) => services.Mining = Mining;
        }

        private sealed class ConstantGenerator : ILocalVoxelGenerator
        {
            public bool TryGenerate(BlockPosition position, int seed, out byte blockId)
            {
                blockId = (byte)Items.Stone;
                return true;
            }
        }

        [Test]
        public void ProjectModeSelection_OverridesSceneAndExplicitVoxalonClearsIt()
        {
            var sceneMode = ScriptableObject.CreateInstance<LocalOnlyMode>();
            var selectedMode = ScriptableObject.CreateInstance<LocalOnlyMode>();
            var settings = ScriptableObject.CreateInstance<GameProductSettings>();
            try
            {
                Assert.That(GameProductSettings.Resolve(null, sceneMode), Is.SameAs(sceneMode));
                settings.Mode = selectedMode;
                Assert.That(GameProductSettings.Resolve(settings, sceneMode), Is.SameAs(selectedMode));
                settings.Mode = null;
                Assert.That(GameProductSettings.Resolve(settings, sceneMode), Is.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
                UnityEngine.Object.DestroyImmediate(selectedMode);
                UnityEngine.Object.DestroyImmediate(sceneMode);
            }
        }

        [Test]
        public void StandaloneClientGames_AreProductsSeparateFromVoxalonModes()
        {
            ClientGameProductDefinition geometry = AssetDatabase.LoadAssetAtPath<ClientGameProductDefinition>(
                "Assets/Game/GameDefinitions/GeometryPlayground/GeometryPlayground.asset");
            ClientGameProductDefinition topDown = AssetDatabase.LoadAssetAtPath<ClientGameProductDefinition>(
                "Assets/Game/GameDefinitions/TopDownPlayground/TopDownPlayground.asset");
            var settings = ScriptableObject.CreateInstance<GameProductSettings>();
            try
            {
                Assert.That(geometry, Is.Not.Null);
                Assert.That(topDown, Is.Not.Null);
                Assert.That(geometry, Is.Not.InstanceOf<GameModeDefinition>());
                Assert.That(topDown, Is.Not.InstanceOf<GameModeDefinition>());
                settings.Product = topDown;
                Assert.That(GameProductSettings.ResolveProduct(settings, geometry), Is.SameAs(topDown));
                Assert.That(GameProductSettings.Resolve(settings, null), Is.Null,
                    "A client product must not be cast back into the legacy voxel mode path");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void RuntimeProductSelection_ResolvesCatalogEntryByStableProductId()
        {
            GameProductSettings settings = GameProductSettings.Load();
            Assert.That(settings, Is.Not.Null);
            Assert.That(settings.Catalog, Is.Not.Null);
            ClientGameProductDefinition topDown = AssetDatabase.LoadAssetAtPath<ClientGameProductDefinition>(
                "Assets/Game/GameDefinitions/TopDownPlayground/TopDownPlayground.asset");
            string previous = PlayerPrefs.GetString(GameProductSettings.RuntimeProductPreferenceKey, string.Empty);
            try
            {
                Assert.That(settings.Catalog.Validate(out IReadOnlyList<string> issues), Is.True,
                    string.Join("; ", issues));
                Assert.That(GameProductSettings.SelectRuntimeProduct(settings.Catalog, topDown), Is.True);
                Assert.That(GameProductSettings.ResolveRuntimeProduct(settings), Is.SameAs(topDown));
                Assert.That(GameProductSettings.ResolveLaunchProduct(settings, settings.Product), Is.SameAs(topDown));
                Assert.That(topDown.LocalSaveNamespace, Is.EqualTo("ClientGame_TopDownPlayground"));
            }
            finally
            {
                if (string.IsNullOrEmpty(previous)) PlayerPrefs.DeleteKey(GameProductSettings.RuntimeProductPreferenceKey);
                else PlayerPrefs.SetString(GameProductSettings.RuntimeProductPreferenceKey, previous);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void BuiltInGames_KeepOnlineAuthoritySeparateFromDigThrough()
        {
            var online = ScriptableObject.CreateInstance<VoxalonOnlineGameDefinition>();
            var digThrough = ScriptableObject.CreateInstance<DigThroughGameDefinition>();
            try
            {
                Assert.That(online.SupportsOnline, Is.True);
                Assert.That(online.DisplayName, Is.EqualTo("VOXALON"));
                Assert.That(online.CreateRuntime(), Is.TypeOf<VoxalonGameModeRuntime>());
                Assert.That(digThrough.SupportsOnline, Is.False);
                Assert.That(digThrough.UsesSharedSurvivalGameplay, Is.False);
                Assert.That(digThrough.ControlsHint(false, false), Does.Contain("U"));
                Assert.That(digThrough.DisplayName, Is.EqualTo("Dig Through"));
                Assert.That(digThrough.CreateRuntime(), Is.TypeOf<DigThroughGameRuntime>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(digThrough);
                UnityEngine.Object.DestroyImmediate(online);
            }
        }

        [Test]
        public void BuiltInGameAssets_AreAvailableToTheGameSelector()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<VoxalonOnlineGameDefinition>(
                "Assets/Game/GameDefinitions/VoxalonOnline.asset"), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<DigThroughGameDefinition>(
                "Assets/Game/GameDefinitions/DigThrough.asset"), Is.Not.Null);
        }

        [Test]
        public void GamesMenu_SelectsEachGameWithoutAnEditorWindow()
        {
            const string settingsPath = "Assets/Game/Resources/GameProductSettings.asset";
            GameProductSettings settings = AssetDatabase.LoadAssetAtPath<GameProductSettings>(settingsPath);
            Assert.That(settings, Is.Not.Null);
            GameProductDefinition previous = settings.Product;
            try
            {
                Assert.That(EditorApplication.ExecuteMenuItem("Tools/Voxalon/Games/Dig Through"), Is.True);
                Assert.That(settings.Product, Is.TypeOf<DigThroughGameDefinition>());
                Assert.That(EditorApplication.ExecuteMenuItem("Tools/Voxalon/Games/VoxalonOnline"), Is.True);
                Assert.That(settings.Product, Is.TypeOf<VoxalonOnlineGameDefinition>());
                Assert.That(EditorApplication.ExecuteMenuItem("Tools/Voxalon/Games/Geometry Playground"), Is.True);
                Assert.That(settings.Product, Is.TypeOf<ClientGameProductDefinition>());
                Assert.That(EditorApplication.ExecuteMenuItem("Tools/Voxalon/Games/Top Down Playground"), Is.True);
                Assert.That(settings.Product.name, Is.EqualTo("TopDownPlayground"));
            }
            finally
            {
                settings.Product = previous;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
            }
        }

        [Test]
        public void LocalSaveKeys_PreserveVoxalonAndSeparateDigThrough()
        {
            var online = ScriptableObject.CreateInstance<VoxalonOnlineGameDefinition>();
            var digThrough = ScriptableObject.CreateInstance<DigThroughGameDefinition>();
            try
            {
                LocalGameSaveKeys.SelectGame(online);
                Assert.That(LocalGameSaveKeys.For("Chunk2_3"), Is.EqualTo("Chunk2_3"));
                Assert.That(LocalGameSaveKeys.For("Inventory.ContainerV2"), Is.EqualTo("Inventory.ContainerV2"));
                LocalGameSaveKeys.SelectGame(digThrough);
                Assert.That(LocalGameSaveKeys.For("Chunk2_3"), Is.EqualTo("DigThroughV1.Chunk2_3"));
                Assert.That(LocalGameSaveKeys.For("Inventory.ContainerV2"), Is.EqualTo("DigThroughV1.Inventory.ContainerV2"));
            }
            finally
            {
                LocalGameSaveKeys.SelectGame(null);
                UnityEngine.Object.DestroyImmediate(digThrough);
                UnityEngine.Object.DestroyImmediate(online);
            }
        }

        [Test]
        public void CustomMode_RejectsOnlineBeforeTouchingCloudOrNetwork()
        {
            var root = new GameObject("Mode authority test");
            root.SetActive(false);
            var mode = ScriptableObject.CreateInstance<LocalOnlyMode>();
            try
            {
                var bootstrap = root.AddComponent<GameBootstrap>();
                bootstrap.ConfigureGameMode(mode);
                Assert.That(mode.SupportsOnline, Is.False);
                MethodInfo start = typeof(GameBootstrap).GetMethod("StartRuntime", BindingFlags.Instance | BindingFlags.NonPublic);
                TargetInvocationException error = Assert.Throws<TargetInvocationException>(() =>
                    start.Invoke(bootstrap, new object[] { true, null }));
                Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
                Assert.That(error.InnerException.Message, Does.Contain("does not support"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mode);
            }
        }

        [Test]
        public void SessionStore_RestoresLifeWithoutSharingStateBetweenStores()
        {
            var root = new GameObject("Mode persistence test");
            root.SetActive(false);
            try
            {
                World world = root.AddComponent<World>();
                var store = new MemoryStore();
                var builder = new LocalGameServicesBuilder { SessionStore = store };
                using (var session = new OfflineGameSession(world, services: builder.Build())) session.SetLocalHealth(7);
                using (var restored = new OfflineGameSession(world, services: builder.Build()))
                    Assert.That(restored.LocalLife.Health, Is.EqualTo(7));
                builder.SessionStore = new MemoryStore();
                using (var separate = new OfflineGameSession(world, services: builder.Build()))
                    Assert.That(separate.LocalLife.Health, Is.EqualTo(20));
                Assert.That(store.Saves, Is.GreaterThan(0));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void EmptyMode_PreservesVoxalonServices()
        {
            var builder = new LocalGameServicesBuilder();
            using (var mode = new VoxalonGameModeRuntime()) mode.ConfigureLocalServices(builder);
            LocalGameServices services = builder.Build();
            Assert.That(services.Mining, Is.TypeOf<VoxalonLocalMiningService>());
            Assert.That(services.BlockBreaking, Is.TypeOf<VoxalonLocalBlockBreakService>());
            Assert.That(services.SessionStore, Is.TypeOf<VoxalonLocalSessionStore>());
        }

        [Test]
        public void MiningOverride_PreservesOtherDefaultsAndDoesNotLeakIntoNextRun()
        {
            var builder = new LocalGameServicesBuilder();
            using (var mode = new MiningMode())
            {
                mode.ConfigureLocalServices(builder);
                LocalGameServices services = builder.Build();
                Assert.That(services.Mining, Is.SameAs(mode.Mining));
                Assert.That(services.Mining.Resolve(null, Items.Empty, null).RequiredBreakDuration, Is.EqualTo(.25f));
                Assert.That(services.BlockBreaking, Is.TypeOf<VoxalonLocalBlockBreakService>());
                builder.Mining = new VoxalonLocalMiningService();
                Assert.That(services.Mining, Is.SameAs(mode.Mining), "Built services must be immutable");
            }
            Assert.That(new LocalGameServicesBuilder().Build().Mining, Is.TypeOf<VoxalonLocalMiningService>());
        }

        [Test]
        public void MissingService_IsRejectedBeforeSessionCreation()
        {
            var builder = new LocalGameServicesBuilder { Mining = null };
            Assert.Throws<ArgumentNullException>(() => builder.Build());
            builder = new LocalGameServicesBuilder { BlockBreaking = null };
            Assert.Throws<ArgumentNullException>(() => builder.Build());
            builder = new LocalGameServicesBuilder { SessionStore = null };
            Assert.Throws<ArgumentNullException>(() => builder.Build());
        }

        [Test]
        public void DefaultBreaking_PreservesExistingBlockBehaviorAndArguments()
        {
            int calls = 0;
            var position = new Vector3Int(17, 20, 19);
            var definition = new BlockType
            {
                breakBlock = (cell, block, tool) =>
                {
                    calls++;
                    Assert.That(cell, Is.EqualTo(position));
                    Assert.That(block, Is.EqualTo(Items.Stone));
                    Assert.That(tool, Is.EqualTo(Items.Empty));
                }
            };
            new VoxalonLocalBlockBreakService().Break(null, position, Items.Stone, definition, Items.Empty, false);
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void DefaultMining_PreservesExistingBareHandRules()
        {
            var block = new BlockType { BreakTime = 4f, RequiredTool = ToolCategory.None, EffecientTool = ToolCategory.None };
            MiningRuleResult result = new VoxalonLocalMiningService().Resolve(block, Items.Empty, null);
            MiningRuleResult expected = MiningRules.Resolve(
                new MiningBlockDefinition(4f, ToolCategory.None, ToolCategory.None, 0),
                new MiningItemDefinition(ToolCategory.None, 1f, 0));
            Assert.That(result.RequiredBreakDuration, Is.EqualTo(expected.RequiredBreakDuration));
            Assert.That(result.CanHarvestLoot, Is.EqualTo(expected.CanHarvestLoot));
        }

        [Test]
        public void LocalGenerator_IsUsedOfflineAndCannotBeInstalledOnline()
        {
            var root = new GameObject("Mode generator test");
            root.SetActive(false);
            try
            {
                World world = root.AddComponent<World>();
                world.ConfigureSessionMode(false);
                world.ConfigureLocalGenerator(new ConstantGenerator());
                Assert.That(world.GenerateVoxel(new Vector3(16, 10, 16), null), Is.EqualTo((byte)Items.Stone));
                world.ConfigureSessionMode(true);
                Assert.Throws<InvalidOperationException>(() => world.ConfigureLocalGenerator(new ConstantGenerator()));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
