using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MineOnline.Tests
{
    public sealed class DigThroughPlayModeTestGame : GameModeDefinition
    {
        public GameRuntimePackageDefinition TestRuntimePackage { get; set; }
        public override GameRuntimePackageDefinition RuntimePackage => TestRuntimePackage;
        public override string DisplayName => "Dig Through";
        public override string LocalSaveNamespace => "DigThrough.PlayModeTest";
        public override bool UsesSharedSurvivalGameplay => false;
        public override GameModeRuntime CreateRuntime() => new DigThroughGameRuntime();
    }

    public sealed class DigThroughBootTests
    {
        [UnityTest]
        public IEnumerator GameScene_DigThroughStartsWithItsOwnRuntimeAndUi()
        {
            GameProductSettings settings = GameProductSettings.Load();
            Assert.That(settings, Is.Not.Null);
            GameModeDefinition previous = settings.Mode;
            DigThroughPlayModeTestGame testGame = CreateTestGame();
            Scene gameScene = default;
            try
            {
                ClearTestSaves();
                settings.Mode = testGame;
                AsyncOperation load = SceneManager.LoadSceneAsync("Game", LoadSceneMode.Additive);
                Assert.That(load, Is.Not.Null);
                yield return load;
                gameScene = SceneManager.GetSceneByName("Game");
                Assert.That(gameScene.isLoaded, Is.True);
                StartupMainMenuView menu = Object.FindAnyObjectByType<StartupMainMenuView>();
                float deadline = Time.realtimeSinceStartup + 20f;
                while ((menu == null || menu.Root == null || !menu.Root.activeInHierarchy) &&
                       Time.realtimeSinceStartup < deadline)
                {
                    menu = Object.FindAnyObjectByType<StartupMainMenuView>();
                    yield return null;
                }
                Assert.That(menu, Is.Not.Null);
                Button play = null;
                foreach (Button button in menu.Root.GetComponentsInChildren<Button>(true))
                    if (button.name == "Play") play = button;
                Assert.That(play, Is.Not.Null);
                play.onClick.Invoke();
                while (!(GameSession.Current is OfflineGameSession) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(GameSession.Current, Is.TypeOf<OfflineGameSession>());
                Assert.That(Object.FindAnyObjectByType<DigThroughHud>(), Is.Not.Null);
                Assert.That(Object.FindAnyObjectByType<DigThroughMiningInput>(), Is.Not.Null);
                Player player = Object.FindAnyObjectByType<Player>();
                UIController ui = Object.FindAnyObjectByType<UIController>();
                RectTransform hudRoot = ui.Hud.CanvasRoot;
                Assert.That(hudRoot.Find("DigThroughWallStatus"), Is.Not.Null);
                Assert.That(hudRoot.Find("DigThroughUpgradePanel"), Is.Not.Null);
                Assert.That(ui.transform.Find("DigThroughHUD"), Is.Null);
                Button upgrades = hudRoot.Find("top_right_actions/DigThroughUpgrades")?.GetComponent<Button>();
                Button settingsButton = hudRoot.Find("top_right_actions/OpenSettings")?.GetComponent<Button>();
                Assert.That(upgrades, Is.Not.Null);
                Assert.That(settingsButton, Is.Not.Null);
                Assert.That(((RectTransform)upgrades.transform).sizeDelta,
                    Is.EqualTo(((RectTransform)settingsButton.transform).sizeDelta));
                Assert.That(upgrades.transform.Find("HotkeyLabel/Glyph")?.GetComponent<TMPro.TMP_Text>()?.text,
                    Is.EqualTo("U"));
                DigThroughImpactEffects impact = player.GetComponent<DigThroughImpactEffects>();
                Assert.That(impact, Is.Not.Null);
                ParticleSystem chips = impact.GetComponentInChildren<ParticleSystem>();
                Assert.That(chips, Is.Not.Null);
                impact.EmitImpact(player.Position + Vector3.forward, Vector3.back, Items.Stone, false);
                Assert.That(chips.particleCount, Is.GreaterThan(0));
                Vector3Int pulseCell = Vector3Int.FloorToInt(player.Position + Vector3.forward);
                Vector3 pulseHitPoint = (Vector3)pulseCell + Vector3.one * .5f + Vector3.back * .5f;
                impact.EmitBlockPulse(pulseCell, pulseHitPoint, Vector3.back, Items.Stone, .4f);
                GameObject blockPulse = GameObject.Find("DigThroughImpactBlock");
                Assert.That(blockPulse, Is.Not.Null);
                Assert.That(blockPulse.GetComponent<MeshRenderer>().sharedMaterial,
                    Is.SameAs(Object.FindAnyObjectByType<World>().Material));
                Mesh pulseMesh = blockPulse.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(pulseMesh, Is.Not.Null);
                Assert.That(pulseMesh.uv2[0].x, Is.EqualTo(BlockRegistry.Types[Items.Stone].FaceTextures[0][0]));
                MeshRenderer pulseCracks = blockPulse.transform.Find("DigThroughImpactCracks")
                    ?.GetComponent<MeshRenderer>();
                Assert.That(pulseCracks, Is.Not.Null);
                var pulseCrackProperties = new MaterialPropertyBlock();
                pulseCracks.GetPropertyBlock(pulseCrackProperties);
                Assert.That(pulseCrackProperties.GetTexture(Shader.PropertyToID("_MainTex")),
                    Is.SameAs(player.BlockBreakTextures[4]));
                float initialScale = blockPulse.transform.localScale.x;
                yield return new WaitForSeconds(.08f);
                Assert.That(blockPulse.transform.localScale.x, Is.GreaterThan(initialScale));
                yield return new WaitForSeconds(.5f);
                Assert.That(blockPulse == null, Is.True);
                upgrades.onClick.Invoke();
                Assert.That(ui.InputCoordinator.IsHeld("dig-through-upgrades"), Is.True);
                upgrades.onClick.Invoke();
                Assert.That(ui.InputCoordinator.IsHeld("dig-through-upgrades"), Is.False);
                Assert.That(player.GetComponent<PlayerActionInput>().enabled, Is.False);
                Assert.That(player.GetComponent<BlockInteractionInput>().enabled, Is.False);
                ui.ToggleInventory();
                Assert.That(ui.IsInventoryOpen, Is.False);
                Transform survivalHud = player.transform.Find("RuntimePlayerStatusUI");
                if (survivalHud != null) Assert.That(survivalHud.gameObject.activeSelf, Is.False);
                bool insideCorridor = false;
                for (int index = 0; index < DigThroughWalls.Levels.Length; index++)
                    insideCorridor |= DigThroughWalls.ContainsPlayer(index, player.Position);
                Assert.That(insideCorridor, Is.True);
            }
            finally
            {
                settings.Mode = previous;
                if (gameScene.IsValid() && gameScene.isLoaded)
                    SceneManager.UnloadSceneAsync(gameScene);
                Object.Destroy(testGame);
                ClearTestSaves();
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator StoneWall_DamageCoinsUpgradeAndNextWallSurviveRestart()
        {
            GameProductSettings settings = GameProductSettings.Load();
            Assert.That(settings, Is.Not.Null);
            GameModeDefinition previous = settings.Mode;
            DigThroughPlayModeTestGame testGame = CreateTestGame();
            Scene gameScene = default;
            GameBootstrap bootstrap = null;
            ClearTestSaves();
            try
            {
                settings.Mode = testGame;
                yield return SceneManager.LoadSceneAsync("Game", LoadSceneMode.Additive);
                gameScene = SceneManager.GetSceneByName("Game");
                bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
                StartupMainMenuView menu = Object.FindAnyObjectByType<StartupMainMenuView>();
                Assert.That(bootstrap, Is.Not.Null);
                Assert.That(menu, Is.Not.Null);
                Button play = menu.Root.transform.Find("Play")?.GetComponent<Button>();
                Assert.That(play, Is.Not.Null);
                play.onClick.Invoke();
                float deadline = Time.realtimeSinceStartup + 30f;
                while (!(GameSession.Current is OfflineGameSession) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                DigThroughGameRuntime runtime = RuntimeOf(bootstrap);
                Assert.That(runtime, Is.Not.Null);
                Assert.That(runtime.Progress.wall, Is.EqualTo(0));
                World world = Object.FindAnyObjectByType<World>();
                Player player = Object.FindAnyObjectByType<Player>();
                Assert.That(world, Is.Not.Null);
                Assert.That(player, Is.Not.Null);
                BlockPosition first = new BlockPosition(800, 100, DigThroughWalls.Levels[0].WallStartZ);
                deadline = Time.realtimeSinceStartup + 30f;
                while (world.GetVoxel(first.ToVector3Int()) == 0 && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(world.GetVoxel(first.ToVector3Int()), Is.Not.Zero, "Stone Wall did not stream in");

                DigThroughBlockDamageService damage = DamageOf(runtime);
                Assert.That(damage, Is.Not.Null);
                DigThroughDamageResult firstHit = damage.Hit(0, first, 1);
                Assert.That(firstHit.Applied, Is.True);
                Assert.That(firstHit.Destroyed, Is.False);
                Assert.That(damage.ProgressAt(0, first), Is.GreaterThan(0f));
                var adjacent = new BlockPosition(first.X + 1, first.Y, first.Z);
                Assert.That(damage.ProgressAt(0, adjacent), Is.Zero);
                DigThroughDamageOverlay cracks = player.GetComponent<DigThroughDamageOverlay>();
                Assert.That(cracks, Is.Not.Null);
                Assert.That(cracks.HasOverlay(first), Is.True);
                Assert.That(cracks.HasOverlay(adjacent), Is.False);
                Assert.That(damage.Hit(0, adjacent, 1).Applied, Is.True);
                Assert.That(cracks.HasOverlay(first), Is.True, "First block lost its damage when another was hit");
                Assert.That(cracks.HasOverlay(adjacent), Is.True);
                BlockHighlighter firstCrack = GameObject.Find($"DigThroughDamage_{first.X}_{first.Y}_{first.Z}")
                    ?.GetComponent<BlockHighlighter>();
                Assert.That(firstCrack, Is.Not.Null);
                var textureProperties = new MaterialPropertyBlock();
                firstCrack.GetComponent<MeshRenderer>().GetPropertyBlock(textureProperties);
                int firstStage = Mathf.Clamp(Mathf.FloorToInt(damage.ProgressAt(0, first) * 10f), 0, 9);
                Assert.That(textureProperties.GetTexture(Shader.PropertyToID("_MainTex")),
                    Is.SameAs(player.BlockBreakTextures[firstStage]));
                for (int hit = 0; hit < 20 && world.GetVoxel(first.ToVector3Int()) != 0; hit++)
                    damage.Hit(0, first, 1);
                Assert.That(world.GetVoxel(first.ToVector3Int()), Is.Zero);
                for (int x = 798; x <= 802 && runtime.Progress.coins < runtime.DamageCost; x++)
                for (int y = 99; y <= 101 && runtime.Progress.coins < runtime.DamageCost; y++)
                {
                    var cell = new BlockPosition(x, y, first.Z);
                    for (int hit = 0; hit < 20 && world.GetVoxel(cell.ToVector3Int()) != 0; hit++)
                        damage.Hit(0, cell, 1);
                }
                Assert.That(runtime.Progress.destroyed, Is.GreaterThan(0));
                Assert.That(runtime.Progress.coins, Is.GreaterThanOrEqualTo(runtime.DamageCost));
                int oldCoins = runtime.Progress.coins;
                Assert.That(runtime.BuyDamage(), Is.True);
                Assert.That(runtime.Progress.damageLevel, Is.EqualTo(1));
                Assert.That(runtime.Progress.coins, Is.LessThan(oldCoins));
                const string savePrefix = "DigThrough.PlayModeTest.";
                Assert.That(DigThroughBrokenBlocks.TryDecode(
                    ClientCloudPlayerPrefs.GetString(savePrefix + DigThroughBrokenBlocks.SaveKey),
                    out DigThroughBrokenBlocks savedMask), Is.True);
                Assert.That(savedMask.IsBroken(first), Is.True);
                Assert.That(ClientCloudPlayerPrefs.HasKey(savePrefix +
                    $"Chunk{first.X / VoxelData.ChunkWidth}_{first.Z / VoxelData.ChunkWidth}"), Is.False);

                float shopZ = DigThroughWalls.Levels[0].WallEndZ + 1.5f;
                player.transform.position = new Vector3(800.5f, 99f, shopZ);
                int carriedCoins = runtime.Progress.coins;
                runtime.Tick(0f);
                Assert.That(runtime.Progress.wall, Is.EqualTo(1));
                Assert.That(runtime.Progress.coins, Is.EqualTo(carriedCoins));
                Assert.That(player.Position.z, Is.EqualTo(shopZ).Within(.1f));
                bootstrap.ReturnToMainMenu();
                yield return null;
                play.onClick.Invoke();
                deadline = Time.realtimeSinceStartup + 20f;
                while (!(GameSession.Current is OfflineGameSession) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                DigThroughGameRuntime restarted = RuntimeOf(bootstrap);
                Assert.That(restarted, Is.Not.Null);
                Assert.That(restarted, Is.Not.SameAs(runtime));
                Assert.That(restarted.Progress.wall, Is.EqualTo(1));
                Assert.That(restarted.Progress.damageLevel, Is.Zero);
                World secondWorld = Object.FindAnyObjectByType<World>();
                Vector3Int nextFloor = new Vector3Int(800, DigThroughWalls.FloorY,
                    DigThroughWalls.Levels[1].SpawnZ);
                deadline = Time.realtimeSinceStartup + 30f;
                while (secondWorld.GetVoxel(nextFloor) != (ushort)Items.Stone &&
                       Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(secondWorld.GetVoxel(nextFloor), Is.EqualTo((ushort)Items.Stone));
                deadline = Time.realtimeSinceStartup + 30f;
                while (secondWorld.GetChunkFromVector3(first.ToVector3Int())?.IsVoxelMapPopulated != true &&
                       Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(secondWorld.GetVoxel(first.ToVector3Int()), Is.Zero);
                Player secondPlayer = Object.FindAnyObjectByType<Player>();
                secondPlayer.GetComponent<PlayerMotor>().ApplyAuthoritativePosition(
                    new Vector3(800.5f, 99f, DigThroughWalls.Levels[1].SpawnZ + 2.5f));
                bootstrap.ReturnToMainMenu();
                yield return null;
                play.onClick.Invoke();
                deadline = Time.realtimeSinceStartup + 20f;
                while (!(GameSession.Current is OfflineGameSession) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Player restoredPlayer = Object.FindAnyObjectByType<Player>();
                Assert.That(restoredPlayer.Position.z,
                    Is.EqualTo(DigThroughWalls.Levels[1].SpawnZ + 2.5f).Within(.1f));
            }
            finally
            {
                bootstrap?.ReturnToMainMenu();
                settings.Mode = previous;
                if (gameScene.IsValid() && gameScene.isLoaded)
                    SceneManager.UnloadSceneAsync(gameScene);
                Object.Destroy(testGame);
                ClearTestSaves();
            }
            yield return null;
        }

        private static DigThroughGameRuntime RuntimeOf(GameBootstrap bootstrap) =>
            (DigThroughGameRuntime)typeof(GameBootstrap)
                .GetField("modeRuntime", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(bootstrap);

        private static DigThroughBlockDamageService DamageOf(DigThroughGameRuntime runtime) =>
            (DigThroughBlockDamageService)typeof(DigThroughGameRuntime)
                .GetField("damage", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(runtime);

        private static DigThroughPlayModeTestGame CreateTestGame()
        {
            DigThroughGameDefinition product = AssetDatabase.LoadAssetAtPath<DigThroughGameDefinition>(
                "Assets/Game/GameDefinitions/DigThrough.asset");
            Assert.That(product, Is.Not.Null);
            Assert.That(product.RuntimePackage, Is.Not.Null);
            DigThroughPlayModeTestGame testGame = ScriptableObject.CreateInstance<DigThroughPlayModeTestGame>();
            testGame.TestRuntimePackage = product.RuntimePackage;
            return testGame;
        }

        private static void ClearTestSaves()
        {
            const string prefix = "DigThrough.PlayModeTest.";
            foreach (string key in new[] { "ProgressV1", "BrokenMaskV1", "PlayerPos", "OfflineWorldSeed",
                         "Inventory.ContainerV2", "OfflineContainersV1", "OfflineLifeV1" })
                ClientCloudPlayerPrefs.DeleteKey(prefix + key);
            for (int x = 49; x <= 51; x++)
            for (int z = 49; z <= 57; z++)
                ClientCloudPlayerPrefs.DeleteKey(prefix + $"Chunk{x}_{z}");
            ClientCloudPlayerPrefs.Save();
        }
    }
}
