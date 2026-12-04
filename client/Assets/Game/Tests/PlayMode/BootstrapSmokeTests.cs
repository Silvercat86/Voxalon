using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MineOnline.Tests
{
    public sealed class PlayModeTestRuntimeSentinel : MonoBehaviour
    {
        private const string RequestRelativePath = "Temp/CodexTestRequest.json";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ReportRuntimeStart()
        {
            string requestPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", RequestRelativePath));
            if (!File.Exists(requestPath) || !File.ReadAllText(requestPath).Contains("\"mode\": \"PlayMode\""))
                return;
            BootstrapSmokeTests.WriteRuntimeStatus("runtime_started");
        }
    }

    public sealed class BootstrapSmokeTests
    {
#if UNITY_EDITOR
        private bool hadPlayProfile;
        private int previousPlayProfile;
        private GameProductSettings gameSettings;
        private GameProductDefinition previousGame;

        [SetUp]
        public void SelectDevelopmentMenu()
        {
            hadPlayProfile = UnityEditor.EditorPrefs.HasKey(ClientEntryProfileSettings.EditorPreferenceKey);
            previousPlayProfile = UnityEditor.EditorPrefs.GetInt(ClientEntryProfileSettings.EditorPreferenceKey);
            UnityEditor.EditorPrefs.SetInt(ClientEntryProfileSettings.EditorPreferenceKey,
                (int)ClientEntryProfile.Development);
            gameSettings = GameProductSettings.Load();
            Assert.That(gameSettings, Is.Not.Null);
            previousGame = gameSettings.Product;
            var product = UnityEditor.AssetDatabase.LoadAssetAtPath<GameModeDefinition>(
                "Assets/Game/GameDefinitions/VoxalonOnline.asset");
            Assert.That(product, Is.Not.Null);
            gameSettings.Product = product;
        }

        [TearDown]
        public void RestorePlayProfile()
        {
            if (gameSettings != null) gameSettings.Product = previousGame;
            if (hadPlayProfile)
                UnityEditor.EditorPrefs.SetInt(ClientEntryProfileSettings.EditorPreferenceKey, previousPlayProfile);
            else
                UnityEditor.EditorPrefs.DeleteKey(ClientEntryProfileSettings.EditorPreferenceKey);
        }
#endif
        private static string ResultPath => Path.GetFullPath(Path.Combine(Application.dataPath,
            "..", "Logs", "PlayModeBootstrapSmokeResult.txt"));

        internal static void WriteRuntimeStatus(string status)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, status);
        }

        private Scene gameScene;

        [UnityTearDown]
        public IEnumerator UnloadBootstrapScene()
        {
            if (gameScene.IsValid() && gameScene.isLoaded)
            {
                AsyncOperation unload = SceneManager.UnloadSceneAsync(gameScene);
                if (unload != null) yield return unload;
            }
            gameScene = default;
        }


        [UnityTest]
        public IEnumerator GameScene_ShowsStartupMenuAndStartsOfflineRuntime()
        {
            WriteRuntimeStatus("running");
            // Keep Unity Test Framework's generated bootstrap scene alive. Loading Game in
            // Single mode destroys that temporary scene before the runner can restore it.
            AsyncOperation load = SceneManager.LoadSceneAsync("Game", LoadSceneMode.Additive);
            string failure = load == null ? "Game scene is missing from build settings" : null;

            if (load != null)
            {
                yield return load;
                gameScene = SceneManager.GetSceneByName("Game");
                if (!gameScene.IsValid() || !gameScene.isLoaded) failure = "Game scene did not finish loading";
                const float timeoutSeconds = 15f;
                float deadline = Time.realtimeSinceStartup + timeoutSeconds;
                StartupMainMenuView menu = null;
                while ((menu == null || menu.Root == null || !menu.Root.activeInHierarchy) &&
                       Time.realtimeSinceStartup < deadline)
                {
                    menu = Object.FindAnyObjectByType<StartupMainMenuView>();
                    yield return null;
                }

                GameBootstrap bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
                if (bootstrap == null) failure = "GameBootstrap is missing";
                else if (bootstrap.GetComponent<PlatformServices>() == null) failure = "PlatformServices is missing";
                else if (bootstrap.GetComponent<PlatformServices>().PlatformId != "none" ||
                         bootstrap.GetComponent<PlatformServices>().IsAvailable)
                    failure = "The public offline product did not use the platform fallback";
                else if (menu == null || menu.Root == null || !menu.Root.activeInHierarchy)
                    failure = "Startup menu is missing";
                else if (GameSession.Current != null) failure = "Gameplay session started before mode selection";
                else
                {
                    Button offline = null;
                    foreach (Button button in menu.Root.GetComponentsInChildren<Button>(true))
                        if (button.name == "Offline") { offline = button; break; }
                    if (offline == null) failure = "Offline button is missing";
                    else
                    {
                        offline.onClick.Invoke();
                        yield return null;
                        IGameSession firstSession = GameSession.Current;
                        World firstWorld = Object.FindAnyObjectByType<World>();
                        if (!(firstSession is OfflineGameSession))
                            failure = "Offline selection did not start an offline session";
                        else if (firstWorld == null) failure = "World is missing";
                        else if (Object.FindAnyObjectByType<Player>() == null) failure = "Player is missing";
                        else if (Object.FindAnyObjectByType<Inventory>() == null) failure = "Inventory is missing";
                        else if (Object.FindAnyObjectByType<UIController>() == null) failure = "UIController is missing";
                        else
                        {
                            bootstrap.ReturnToMainMenu();
                            yield return null;
                            yield return null;
                            if (GameSession.Current != null) failure = "Session remained active after returning to menu";
                            else if (!menu.Root.activeInHierarchy) failure = "Startup menu did not reopen";
                            else
                            {
                                offline.onClick.Invoke();
                                yield return null;
                                World secondWorld = Object.FindAnyObjectByType<World>();
                                if (!(GameSession.Current is OfflineGameSession))
                                    failure = "Offline runtime did not start a second time";
                                else if (ReferenceEquals(GameSession.Current, firstSession))
                                    failure = "Second launch reused the previous session";
                                else if (secondWorld == null || secondWorld == firstWorld)
                                    failure = "Second launch reused the previous world runtime";
                            }
                        }
                    }
                }
            }

            WriteRuntimeStatus(failure == null ? "passed" : $"failed: {failure}");
            Assert.That(failure, Is.Null);
        }
    }
}
