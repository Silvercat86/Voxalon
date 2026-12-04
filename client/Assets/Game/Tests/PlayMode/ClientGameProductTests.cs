using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MineOnline.Tests
{
    public sealed class FailOnceClientGameModule : ClientGameModuleBehaviour
    {
        public static bool FailNextStart;
        public override void StartModule()
        {
            if (!FailNextStart) return;
            FailNextStart = false;
            throw new System.InvalidOperationException("intentional test startup failure");
        }
    }

    public sealed class TestClientGameApplication : IClientGameApplication
    {
        public void ExitToMenu() { }
    }

    public sealed class ClientGameProductTests
    {
#if UNITY_EDITOR
        private bool hadPlayProfile;
        private int previousPlayProfile;
        private GameProductSettings settings;
        private GameProductDefinition previousGame;
        private Scene gameScene;

        [SetUp]
        public void SelectClientGame()
        {
            hadPlayProfile = UnityEditor.EditorPrefs.HasKey(ClientEntryProfileSettings.EditorPreferenceKey);
            previousPlayProfile = UnityEditor.EditorPrefs.GetInt(ClientEntryProfileSettings.EditorPreferenceKey);
            UnityEditor.EditorPrefs.SetInt(ClientEntryProfileSettings.EditorPreferenceKey,
                (int)ClientEntryProfile.Development);

            settings = GameProductSettings.Load();
            Assert.That(settings, Is.Not.Null);
            previousGame = settings.Product;
            var game = UnityEditor.AssetDatabase.LoadAssetAtPath<ClientGameProductDefinition>(
                "Assets/Game/GameDefinitions/GeometryPlayground/GeometryPlayground.asset");
            Assert.That(game, Is.Not.Null, "Geometry Playground product asset is missing");
            settings.Product = game;
        }

        [UnityTearDown]
        public IEnumerator RestoreClientGameSelection()
        {
            if (gameScene.IsValid() && gameScene.isLoaded)
            {
                AsyncOperation unload = SceneManager.UnloadSceneAsync(gameScene);
                if (unload != null) yield return unload;
            }
            if (settings != null) settings.Product = previousGame;
            if (hadPlayProfile)
                UnityEditor.EditorPrefs.SetInt(ClientEntryProfileSettings.EditorPreferenceKey, previousPlayProfile);
            else
                UnityEditor.EditorPrefs.DeleteKey(ClientEntryProfileSettings.EditorPreferenceKey);
        }
#endif

        [UnityTest]
        public IEnumerator RuntimeHost_RebuildsCompositionAfterModuleStartupFailure()
        {
            GameObject prefab = new GameObject("Recovery Test Runtime");
            prefab.AddComponent<FailOnceClientGameModule>();
            GameObject hostObject = new GameObject("Recovery Test Host");
            ClientGameRuntimeHost host = hostObject.AddComponent<ClientGameRuntimeHost>();
            host.Initialize(SceneManager.GetActiveScene(), prefab, new TestClientGameApplication(), "Recovery Test");
            GameObject firstRoot = host.RuntimeRoot;
            FailOnceClientGameModule.FailNextStart = true;
            LogAssert.Expect(LogType.Exception, new Regex("intentional test startup failure"));
            Assert.Throws<System.InvalidOperationException>(() => host.Activate());
            Assert.That(host.IsRunning, Is.False);
            Assert.That(host.RuntimeRoot, Is.Not.SameAs(firstRoot),
                "Failed runtime services must not be reused after teardown");

            Assert.DoesNotThrow(() => host.Activate());
            Assert.That(host.IsRunning, Is.True, "A fresh composition should start after the failed attempt");
            host.StopAndPrepareNext();
            Object.Destroy(hostObject);
            Object.Destroy(prefab);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ClientGameProduct_LoadsFromSharedSceneAndCanRestart()
        {
#if !UNITY_EDITOR
            Assert.Ignore("This product-selection check uses Editor product settings.");
#else
            AsyncOperation load = SceneManager.LoadSceneAsync("Game", LoadSceneMode.Additive);
            Assert.That(load, Is.Not.Null, "Game bootstrap scene is missing from build settings");
            yield return load;
            gameScene = SceneManager.GetSceneByName("Game");
            Assert.That(gameScene.IsValid() && gameScene.isLoaded, Is.True);

            StartupMainMenuView menu = null;
            GameBootstrap bootstrap = null;
            ClientGameRuntimeHost host = null;
            float deadline = Time.realtimeSinceStartup + 25f;
            while (Time.realtimeSinceStartup < deadline)
            {
                menu = Object.FindAnyObjectByType<StartupMainMenuView>();
                bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
                if (menu != null && menu.Root != null && menu.Root.activeInHierarchy && bootstrap != null)
                    break;
                yield return null;
            }
            Assert.That(menu, Is.Not.Null, "Startup menu did not appear");
            host = bootstrap.GetComponent<ClientGameRuntimeHost>();
            Assert.That(host, Is.Not.Null, "Client runtime host is missing");
            Button play = FindButton(menu, "Play");
            Assert.That(play, Is.Not.Null, "Play button is missing");

            play.onClick.Invoke();
            yield return WaitForRuntime(host, true);
            GameObject firstRoot = host.RuntimeRoot;
            Assert.That(host.Get<ClientEntityRegistryModule>(), Is.Not.Null);
            Assert.That(host.Get<ClientEntityRegistryModule>().Entities.Count, Is.GreaterThan(0));
            Assert.That(host.Get<PhysicsEntityInteractionModule>(), Is.Not.Null);
            Assert.That(host.Get<ClientEscapeToMenuModule>(), Is.Not.Null);
            Assert.That(host.Get<UnityCharacterControlSourceModule>(), Is.Not.Null,
                "Standalone product should use the generic Unity input adapter");
            Assert.That(host.Get<ClientGameAudioService>(), Is.Not.Null);
            Assert.That(host.Get<ClientGameUiService>(), Is.Not.Null);
            Assert.That(host.Get<ClientGameVisualService>(), Is.Not.Null);
            Assert.That(host.Get<ClientGameLightingService>(), Is.Not.Null);
            Assert.That(host.Get<ClientGameResourceScope>(), Is.Not.Null);
            Assert.That(bootstrap.GetComponent<ClientCloudPreferences>(), Is.Null,
                "Local client product should not start cloud preference loading");
            Assert.That(bootstrap.GetComponent<PlatformServices>(), Is.Null,
                "Local client product should not initialize platform SDK services by default");
            Assert.That(host.Get<World>(), Is.Null, "Standalone game unexpectedly created the voxel World");
            Assert.That(host.Get<Player>(), Is.Null, "Standalone game unexpectedly created the Voxalon Player");
            Assert.That(host.Get<Inventory>(), Is.Null, "Standalone game unexpectedly created the Voxalon Inventory");

            ClientEntityRegistryModule registry = host.Get<ClientEntityRegistryModule>();
            int initialEntityCount = registry.Entities.Count;
            GameObject entityPrefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            entityPrefab.AddComponent<ClientEntityIdentity>();
            ClientEntityIdentity spawned = registry.Spawn(entityPrefab, new Vector3(50f, 0f, 50f), Quaternion.identity);
            Assert.That(registry.Entities.Count, Is.EqualTo(initialEntityCount + 1));
            Assert.That(registry.TryGet(spawned.Id, out ClientEntityIdentity registered), Is.True);
            Assert.That(registered, Is.SameAs(spawned));
            GameObject detachedParent = new GameObject("Out Of Runtime Parent");
            Assert.Throws<System.ArgumentException>(() => registry.Spawn(entityPrefab, Vector3.zero,
                Quaternion.identity, detachedParent.transform));
            Object.Destroy(detachedParent);
            Renderer renderer = spawned.GetComponent<Renderer>();
            host.Get<ClientGameVisualService>().SetColor(renderer, "_BaseColor", Color.magenta);
            var propertyBlock = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(propertyBlock);
            Assert.That(propertyBlock.GetColor("_BaseColor"), Is.EqualTo(Color.magenta));
            Assert.That(registry.Despawn(spawned.Id), Is.True);
            Assert.That(registry.Entities.Count, Is.EqualTo(initialEntityCount));

            ClientEntityIdentity externallyDestroyed = registry.Spawn(entityPrefab, new Vector3(51f, 0f, 50f), Quaternion.identity);
            Object.Destroy(entityPrefab);
            Object.Destroy(externallyDestroyed.gameObject);
            yield return null;
            Assert.That(registry.TryGet(externallyDestroyed.Id, out _), Is.False,
                "Unity Destroy should automatically unregister an entity identity");
            Assert.That(registry.Entities.Count, Is.EqualTo(initialEntityCount));

            host.Get<ClientEscapeToMenuModule>().RequestExitToMenu();
            yield return WaitForRuntime(host, false);
            Assert.That(menu.Root.activeInHierarchy, Is.True, "Menu did not return after stopping the game");
            play.onClick.Invoke();
            yield return WaitForRuntime(host, true);
            Assert.That(host.RuntimeRoot, Is.Not.SameAs(firstRoot), "Restart reused the previous runtime root");
            Assert.That(host.Get<ClientEntityRegistryModule>().Entities.Count, Is.GreaterThan(0));

            bootstrap.ExitToMenu();
            yield return WaitForRuntime(host, false);
            AsyncOperation unload = SceneManager.UnloadSceneAsync(gameScene);
            if (unload != null) yield return unload;
            gameScene = default;
#endif
        }

        [UnityTest]
        public IEnumerator TopDownProduct_UsesDifferentMotorAndViewFromSharedRuntime()
        {
#if !UNITY_EDITOR
            Assert.Ignore("This product-selection check uses Editor product settings.");
#else
            ClientGameProductDefinition topDown = UnityEditor.AssetDatabase.LoadAssetAtPath<ClientGameProductDefinition>(
                "Assets/Game/GameDefinitions/TopDownPlayground/TopDownPlayground.asset");
            Assert.That(topDown, Is.Not.Null, "Top Down Playground product asset is missing");
            settings.Product = topDown;

            AsyncOperation load = SceneManager.LoadSceneAsync("Game", LoadSceneMode.Additive);
            Assert.That(load, Is.Not.Null, "Game bootstrap scene is missing from build settings");
            yield return load;
            gameScene = SceneManager.GetSceneByName("Game");
            Assert.That(gameScene.IsValid() && gameScene.isLoaded, Is.True);

            StartupMainMenuView menu = null;
            GameBootstrap bootstrap = null;
            float deadline = Time.realtimeSinceStartup + 25f;
            while (Time.realtimeSinceStartup < deadline)
            {
                menu = Object.FindAnyObjectByType<StartupMainMenuView>();
                bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
                if (menu != null && menu.Root != null && menu.Root.activeInHierarchy && bootstrap != null) break;
                yield return null;
            }
            Assert.That(menu, Is.Not.Null, "Top-down startup menu did not appear");
            ClientGameRuntimeHost host = bootstrap.GetComponent<ClientGameRuntimeHost>();
            Assert.That(host, Is.Not.Null);
            FindButton(menu, "Play").onClick.Invoke();
            yield return WaitForRuntime(host, true);
            Assert.That(host.Get<TopDownCharacterMotorModule>(), Is.Not.Null);
            Assert.That(host.Get<ClientTopDownViewModule>(), Is.Not.Null);
            Assert.That(host.Get<TopDownCollectionGameModule>(), Is.Not.Null);
            Assert.That(host.Get<UnityCharacterMotorModule>(), Is.Null);
            Assert.That(host.Get<ClientFirstPersonViewModule>(), Is.Null);
            Assert.That(host.Get<World>(), Is.Null);
            Assert.That(host.Get<ClientEntityRegistryModule>().Entities.Count, Is.GreaterThanOrEqualTo(4),
                "Top-down gameplay should register its three spawned crystals without a voxel World");
            TopDownCharacterMotorModule motor = host.Get<TopDownCharacterMotorModule>();
            Vector3 start = motor.Position;
            motor.Simulate(new CharacterControlIntent(Vector2.up, Vector2.zero, false, false, false), .05f);
            Assert.That(motor.Position.z, Is.GreaterThan(start.z),
                "Top-down movement should use world Z and not depend on the camera's aim direction");

            host.Get<ClientEscapeToMenuModule>().RequestExitToMenu();
            yield return WaitForRuntime(host, false);
            Assert.That(menu.Root.activeInHierarchy, Is.True);
            AsyncOperation unload = SceneManager.UnloadSceneAsync(gameScene);
            if (unload != null) yield return unload;
            gameScene = default;
#endif
        }

#if UNITY_EDITOR
        private static Button FindButton(StartupMainMenuView menu, string name)
        {
            foreach (Button button in menu.Root.GetComponentsInChildren<Button>(true))
                if (button.name == name) return button;
            return null;
        }

        private static IEnumerator WaitForRuntime(ClientGameRuntimeHost host, bool running)
        {
            float deadline = Time.realtimeSinceStartup + 25f;
            while (host.IsRunning != running && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(host.IsRunning, Is.EqualTo(running), running
                ? "Standalone game runtime did not start" : "Standalone game runtime did not stop");
        }
#endif
    }
}
