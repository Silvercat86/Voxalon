using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MineOnline.Tests
{
    public sealed class CoreModelTests
    {
        [SetUp]
        public void SetUp()
        {
            GameContentCatalog voxelContent = AssetDatabase.LoadAssetAtPath<GameContentCatalog>(
                "Assets/Game/ContentPacks/VoxelClient/VoxelContentCatalog.asset");
            GameContentCatalog voxalonContent = AssetDatabase.LoadAssetAtPath<GameContentCatalog>(
                "Assets/Game/ContentPacks/VoxalonOnline/VoxalonUiContentCatalog.asset");
            Assert.That(voxelContent, Is.Not.Null);
            Assert.That(voxalonContent, Is.Not.Null);
            GameContent.Configure(voxelContent, voxalonContent);
        }

        private sealed class DisposableSession : IGameSession
        {
            public bool IsDisposed { get; private set; }
            // This lifecycle-only test double does not publish gameplay events.
            public event Action<BlockChangedEvent> BlockChanged { add { } remove { } }
            public event Action<EntityStateEvent> EntityStateChanged { add { } remove { } }
            public event Action<uint> EntityRemoved { add { } remove { } }
            public event Action<EntityDamagedEvent> EntityDamaged { add { } remove { } }
            public event Action<EntityRespawnedEvent> EntityRespawned { add { } remove { } }
            public event Action<EntityPositionCorrectionEvent> EntityPositionCorrected { add { } remove { } }
            public event Action<EntityEquipmentEvent> EntityEquipmentChanged { add { } remove { } }
            public event Action<EntityHealthEvent> EntityHealthChanged { add { } remove { } }
            public event Action<SessionActionRejectedEvent> ActionRejected { add { } remove { } }
            public event Action<ContainerAddress> ContainerOpened;
            public event Action<ContainerAddress> ContainerClosed;
            public event Action<DropEntityEvent> DropSpawned { add { } remove { } }
            public event Action<uint> DropRemoved { add { } remove { } }
            public event Action<DropMotionEvent> DropMotionChanged { add { } remove { } }
            public event Action<DropPickupEvent> DropPickedUp { add { } remove { } }
            public event Action<SaturationChangedEvent> SaturationChanged { add { } remove { } }
            public uint LocalEntityId => 0;
            public IInventorySession Inventory => null;
            public ContainerCollection Containers { get; } = new ContainerCollection();
            public float Saturation => 20f;
            public float MaximumSaturation => 20f;
            public SessionActionResult StartBreaking(StartBreakingCommand command) => SessionActionResult.Applied();
            public SessionActionResult CancelBreaking() => SessionActionResult.Applied();
            public SessionActionResult CompleteBreaking(CompleteBreakingCommand command) => SessionActionResult.Applied();
            public SessionActionResult PlaceBlock(PlaceBlockCommand command) => SessionActionResult.Applied();
            public SessionActionResult MoveItem(ContainerMoveCommand command) => SessionActionResult.Applied();
            public SessionActionResult DropSelectedItem(DropSelectedItemCommand command) => SessionActionResult.Applied();
            public SessionActionResult OpenContainer(ContainerAddress address)
            {
                Containers.Open(address, 1, false);
                ContainerOpened?.Invoke(address);
                return SessionActionResult.Applied();
            }
            public SessionActionResult OpenBlockContainer(BlockPosition position) =>
                OpenContainer(new ContainerAddress(ContainerKind.Chest, 1));
            public SessionActionResult CloseContainer(ContainerAddress address)
            {
                if (!Containers.Close(address)) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
                ContainerClosed?.Invoke(address);
                return SessionActionResult.Applied();
            }
            public SessionActionResult Start() => SessionActionResult.Applied();
            public SessionActionResult Disconnect() => SessionActionResult.Applied();
            public SessionActionResult Reconnect() => SessionActionResult.Applied();
            public SessionActionResult AttackEntity(AttackEntityCommand command) => SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
            public SessionActionResult CraftItem(CraftItemCommand command) => SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
            public SessionActionResult StartEating(StartEatingCommand command) => SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
            public SessionActionResult CancelEating() => SessionActionResult.Applied();
            public SessionActionResult CompleteEating(StartEatingCommand command) => SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
            public void Dispose() => IsDisposed = true;
        }

        [TearDown]
        public void TearDown()
        {
            GameContent.Configure(null, null);
            GameSession.Clear();
        }

        [Test]
        public void MenuAndSpawnDisplayLabels_HaveEnglishTranslations()
        {
            GameLocalization.Attach(() => "en", null);
            try
            {
                Assert.That(GameLocalization.Text("ИГРАТЬ"), Is.EqualTo("PLAY"));
                Assert.That(GameLocalization.Text("Управление"), Is.EqualTo("Controls"));
                Assert.That(GameLocalization.Text("Автошахта"), Is.EqualTo("Auto mine"));
                Assert.That(GameLocalization.Text("До обновления:"), Is.EqualTo("Until refresh:"));
                Assert.That(GameLocalization.Text("Случайный телепорт"), Is.EqualTo("Random teleport"));
            }
            finally
            {
                GameLocalization.Attach(null, null);
            }
        }

        [Test]
        public void TouchControlMode_UsesPointerHintsAndActualInput()
        {
            Assert.That(TouchControlMode.ShouldStartTouch(true, false, false, false, false), Is.True);
            Assert.That(TouchControlMode.ShouldStartTouch(false, false, true, false, true), Is.True);
            Assert.That(TouchControlMode.ShouldStartTouch(false, true, false, true, true), Is.False,
                "A touchscreen laptop with a fine primary pointer should start in desktop mode");
            Assert.That(TouchControlMode.ShouldStartTouch(false, false, false, true, false), Is.False);
            Assert.That(TouchControlMode.AfterInput(false, true, false), Is.True);
            Assert.That(TouchControlMode.AfterInput(true, false, true), Is.False);
            Assert.That(TouchControlMode.AfterInput(true, true, true), Is.True,
                "An active touch should take precedence over a simultaneous keypress");
            Assert.That(TouchControlMode.ApplyEditorProfile(EditorControlProfile.ForcedMobile, false), Is.True);
            Assert.That(TouchControlMode.ApplyEditorProfile(EditorControlProfile.ForcedDesktop, true), Is.False);
            Assert.That(TouchControlMode.ApplyEditorProfile(EditorControlProfile.Automatic, true), Is.True);
            Assert.That(EditorControlProfileSettings.Resolve(false, (int)EditorControlProfile.ForcedMobile),
                Is.EqualTo(EditorControlProfile.Automatic), "Player builds ignore Editor control preferences");
            Assert.That(EditorControlProfileSettings.Resolve(true, 99), Is.EqualTo(EditorControlProfile.Automatic));
        }

        [Test]
        public void WorldDisplay_WithIncompleteOptionalTranslation_RemainsVisible()
        {
            var text = new JsonWorldDisplayText
            {
                x = 0f, y = 0f, width = 1f, height = .5f,
                text = "Автошахта", textI18n = new JsonLocalizedText(),
                fontSize = 20f, color = "#111111FF"
            };
            var display = new JsonWorldDisplay
            {
                id = "spawn:auto_mine", chunkX = 50, chunkZ = 50,
                position = new JsonWorldDisplayPosition { x = 800.5f, y = 61f, z = 800.5f },
                width = 1.5f, height = 2f,
                orientation = new JsonWorldDisplayOrientation { mode = "billboard" },
                backgroundColor = "#FFFFFF0D", texts = new[] { text }
            };
            long chunkKey = ((long)50 << 32) | 50u;
            var valid = typeof(WorldDisplayView).GetMethod("Valid", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(valid, Is.Not.Null);
            Assert.That(valid.Invoke(null, new object[] { display, chunkKey }), Is.EqualTo(true));

            GameLocalization.Attach(() => "en", null);
            try
            {
                var localized = typeof(WorldDisplayView).GetMethod("LocalizedText",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.That(localized, Is.Not.Null);
                Assert.That(localized.Invoke(null, new object[] { text }), Is.EqualTo("Auto mine"));
            }
            finally
            {
                GameLocalization.Attach(null, null);
            }
        }

        [Test]
        public void BlockPosition_RoundTripsVectorAndUsesValueEquality()
        {
            var vector = new Vector3Int(-17, 63, 2048);

            BlockPosition position = vector.ToBlockPosition();

            Assert.That(position.ToVector3Int(), Is.EqualTo(vector));
            Assert.That(position, Is.EqualTo(new BlockPosition(-17, 63, 2048)));
            Assert.That(position.GetHashCode(), Is.EqualTo(new BlockPosition(-17, 63, 2048).GetHashCode()));
        }

        [Test]
        public void BlockPlacementCollision_MatchesPlayerBodyBounds()
        {
            Assert.That(BlockInteractionRules.BlockIntersectsPlayer(new BlockPosition(10, 20, 30),
                10.5f, 20f, 30.5f), Is.True);
            Assert.That(BlockInteractionRules.BlockIntersectsPlayer(new BlockPosition(11, 20, 30),
                10.5f, 20f, 30.5f), Is.False);
            Assert.That(BlockInteractionRules.BlockIntersectsPlayer(new BlockPosition(10, 22, 30),
                10.5f, 20f, 30.5f), Is.False);
        }

        [Test]
        public void EquipmentRules_RejectWrongArmorSlotAndOrdinaryItems()
        {
            var rules = new SlotContainerRules((slot, item) =>
            {
                if (item == null || !ItemRegistry.Types.TryGetValue(item.Item, out ItemType type) ||
                    !type.Attributes.TryGetValue(AttributeKeys.ArmorCategory, out object category)) return false;
                return category is ArmorCategory actual && actual == (ArmorCategory)(slot + 1);
            });
            ItemRegistry.Initialize();
            var equipment = new ItemContainerModel(new ContainerAddress(ContainerKind.PlayerEquipment, 0), 4, false, rules);
            var source = new ItemContainerModel(ContainerAddress.PlayerInventory, 2, false);
            source.ReplaceLocal(new[]
            {
                new InventoryItem { Item = Items.DiamondHelmet, Count = 1 },
                new InventoryItem { Item = Items.Oak, Count = 1 }
            });

            Assert.That(source.TryMoveTo(equipment, 0, 0, 0, _ => 1), Is.True);
            Assert.That(source.TryMoveTo(equipment, 1, 1, 0, _ => 64), Is.False);
        }

        [Test]
        public void ConnectionStatus_OnlyReadyStateAllowsGameplayPresentationToClear()
        {
            var synchronizing = new ConnectionStatusInfo(ConnectionStatusKind.Synchronizing,
                "Synchronizing", false);
            var ready = new ConnectionStatusInfo(ConnectionStatusKind.Ready, "Ready", false);

            Assert.That(synchronizing.IsReady, Is.False);
            Assert.That(ready.IsReady, Is.True);
        }

        [Test]
        public void AppFlow_MapsTransportStatusToApplicationState()
        {
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Loading), Is.EqualTo(AppFlowState.Boot));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Connecting), Is.EqualTo(AppFlowState.Connecting));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Joining), Is.EqualTo(AppFlowState.Connecting));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.CheckingContent), Is.EqualTo(AppFlowState.Connecting));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Synchronizing), Is.EqualTo(AppFlowState.Synchronizing));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Ready), Is.EqualTo(AppFlowState.Gameplay));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Reconnecting), Is.EqualTo(AppFlowState.Connecting));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Failed), Is.EqualTo(AppFlowState.Error));
            Assert.That(AppFlowController.StateFor(ConnectionStatusKind.Incompatible), Is.EqualTo(AppFlowState.Error));
        }

        [Test]
        public void ChatProtocol_UsesPlainPayloadAndNeverIncludesGuestCredentials()
        {
            string chat = NetworkProtocol.CreateChatJson("hello", 91);
            string playerList = NetworkProtocol.CreatePlayerListJson(92);

            Assert.That(chat, Does.Contain("\"type\":\"chat\""));
            Assert.That(chat, Does.Contain("\"text\":\"hello\""));
            Assert.That(chat, Does.Not.Contain("guestToken"));
            Assert.That(playerList, Does.Contain("\"type\":\"player_list\""));
            Assert.That(playerList, Does.Not.Contain("guestToken"));
        }

        [Test]
        public void PluginYGAdapter_AuditsInstalledCoreSignaturesAndOptionalModules()
        {
            PluginYGAdapterAudit audit = PluginYGAdapterAudit.Inspect();

            Assert.That(audit.HasCoreContract, Is.True, audit.Summary);
            Assert.That(audit.GameReadyMethod.GetParameters(), Is.Empty);
            Assert.That(audit.GameplayStartMethod.GetParameters().Select(parameter => parameter.ParameterType),
                Is.EqualTo(new[] { typeof(bool) }));
            Assert.That(audit.GameplayStopMethod.GetParameters().Select(parameter => parameter.ParameterType),
                Is.EqualTo(new[] { typeof(bool) }));
            Assert.That(audit.PauseEvent.FieldType, Is.EqualTo(typeof(Action<bool>)));
            Assert.That(audit.SupportsAuthorization, Is.True,
                "PluginYG2 v2.0092 Authorization module must expose OpenAuthDialog");
            Assert.That(audit.SupportsInterstitial, Is.True,
                "PluginYG2 v2.0092 InterstitialAdv module must expose InterstitialAdvShow");
            Assert.That(audit.InterstitialCooldownProperty.PropertyType, Is.EqualTo(typeof(int)));
            Assert.That(audit.InterstitialReadyProperty.PropertyType, Is.EqualTo(typeof(bool)));
            Assert.That(audit.SupportsRewarded, Is.True,
                "PluginYG2 v2.0092 RewardedAdv module must expose its callback contract");
            Assert.That(audit.SupportsPayments, Is.True,
                "PluginYG2 v2.0092 Payments module must expose BuyPayments");
            Assert.That(audit.PurchaseMethod.GetParameters().Select(parameter => parameter.ParameterType),
                Is.EqualTo(new[] { typeof(string) }));
        }

        [Test]
        public void OfflineInterstitialCadence_RequestsOncePerActivePluginCooldown()
        {
            var cadence = new OfflineInterstitialAdCadence(OfflineInterstitialAdScheduler.DefaultIntervalSeconds);

            Assert.That(cadence.Advance(59.9f), Is.False);
            Assert.That(cadence.Advance(0.1f), Is.True);
            Assert.That(cadence.ElapsedActiveSeconds, Is.EqualTo(0f));
            Assert.That(cadence.Advance(120f), Is.True,
                "A stalled frame must create only one request rather than a burst of ads");
            Assert.That(cadence.Advance(0f), Is.False);
        }

        [Test]
        public void WorldPackageCodec_RoundTripsChunkWithoutLosingVoxelState()
        {
            var source = new ushort[VoxelData.ChunkWidth, VoxelData.ChunkHeight, VoxelData.ChunkWidth];
            source[0, 0, 0] = 2;
            source[15, 127, 15] = 0x0307;
            source[8, 64, 4] = ushort.MaxValue;

            byte[] encoded = WorldPackageCodec.EncodeChunk(source);
            ushort[,,] decoded = WorldPackageCodec.DecodeChunk(encoded);

            Assert.That(decoded[0, 0, 0], Is.EqualTo(2));
            Assert.That(decoded[15, 127, 15], Is.EqualTo(0x0307));
            Assert.That(decoded[8, 64, 4], Is.EqualTo(ushort.MaxValue));
            Assert.That(decoded[1, 1, 1], Is.Zero);
        }

        [TestCase(null)]
        [TestCase(new byte[0])]
        [TestCase(new byte[] { 1, 2, 3 })]
        public void WorldPackageCodec_RejectsMalformedPayload(byte[] payload)
        {
            Assert.Throws<ArgumentException>(() => WorldPackageCodec.DecodeChunk(payload));
        }

        [Test]
        public void ItemContainerModel_RejectsOlderServerSnapshot()
        {
            var container = new ItemContainerModel(ContainerAddress.PlayerInventory, 2, true);
            var current = new[]
            {
                new InventorySlotState(2, 5),
                default(InventorySlotState)
            };
            var stale = new[]
            {
                new InventorySlotState(3, 9),
                default(InventorySlotState)
            };

            Assert.That(container.ApplySnapshot(10, current), Is.True);
            Assert.That(container.ApplySnapshot(9, stale), Is.False);
            Assert.That(container.GetSlot(0).ItemId, Is.EqualTo(2));
            Assert.That(container.GetSlot(0).Count, Is.EqualTo(5));
            Assert.That(container.Revision, Is.EqualTo(10));
        }

        [Test]
        public void ItemContainerModel_PredictionChangesOnlyVisibleSlotsAndKeepsServerRevision()
        {
            var container = new ItemContainerModel(ContainerAddress.PlayerInventory, 2, true);
            var original = new[] { new InventorySlotState(2, 5), default(InventorySlotState) };
            Assert.That(container.ApplySnapshot(10, original), Is.True);
            int changed = 0;
            container.SlotChanged += (_, __) => changed++;
            var predicted = new[]
            {
                new InventoryItem { Item = (Items)2, Count = 2 },
                new InventoryItem { Item = (Items)2, Count = 3 }
            };

            Assert.That(container.ApplyPrediction(10, predicted), Is.True);
            Assert.That(container.Revision, Is.EqualTo(10));
            Assert.That(container.GetSlot(0).Count, Is.EqualTo(2));
            Assert.That(container.GetSlot(1).Count, Is.EqualTo(3));
            Assert.That(changed, Is.EqualTo(2));
            Assert.That(container.ApplyPrediction(10, predicted), Is.True);
            Assert.That(changed, Is.EqualTo(2));

            var rolledBack = new[] { new InventoryItem { Item = (Items)2, Count = 5 }, null };
            Assert.That(container.ApplyPrediction(10, rolledBack), Is.True);
            Assert.That(container.GetSlot(0).Count, Is.EqualTo(5));
            Assert.That(container.GetSlot(1).ItemId, Is.Zero);
            Assert.That(changed, Is.EqualTo(4));
        }

        [Test]
        public void ContainerSession_OpensAppliesSnapshotAndCloses()
        {
            var containers = new ContainerCollection();
            var address = new ContainerAddress(ContainerKind.Chest, 1);
            int opened = 0;
            int closed = 0;
            containers.ContainerOpened += _ => opened++;
            containers.ContainerClosed += _ => closed++;

            ItemContainerModel chest = containers.Open(address, 18, true);
            var snapshot = new InventorySlotState[18];
            snapshot[0] = new InventorySlotState(5, 16);

            Assert.That(opened, Is.EqualTo(1));
            Assert.That(chest.ApplySnapshot(1, snapshot), Is.True);
            Assert.That(chest.GetSlot(0), Is.EqualTo(new InventorySlotState(5, 16)));
            Assert.That(containers.Close(address), Is.True);
            Assert.That(closed, Is.EqualTo(1));
            Assert.That(containers.TryGet(address, out _), Is.False);
        }

        [Test]
        public void ItemContainerModel_PartialMovePreservesTotalCount()
        {
            var source = new ItemContainerModel(ContainerAddress.PlayerInventory, 2, false);
            var destination = new ItemContainerModel(new ContainerAddress(ContainerKind.Chest, 7), 2, false);
            source.ReplaceLocal(new InventoryItem[]
            {
                new InventoryItem { Item = (Items)2, Count = 12 },
                null
            });

            bool moved = source.TryMoveTo(destination, 0, 1, 5, _ => 64);

            Assert.That(moved, Is.True);
            Assert.That(source.GetSlot(0).Count, Is.EqualTo(7));
            Assert.That(destination.GetSlot(1).ItemId, Is.EqualTo(2));
            Assert.That(destination.GetSlot(1).Count, Is.EqualTo(5));
        }

        [Test]
        public void ItemContainerModel_MergesStacksUpToLimit()
        {
            var container = new ItemContainerModel(ContainerAddress.PlayerInventory, 2, false);
            container.ReplaceLocal(new InventoryItem[]
            {
                new InventoryItem { Item = (Items)2, Count = 10 },
                new InventoryItem { Item = (Items)2, Count = 60 }
            });

            Assert.That(container.TryMoveTo(container, 0, 1, 0, _ => 64), Is.True);
            Assert.That(container.GetSlot(0).Count, Is.EqualTo(6));
            Assert.That(container.GetSlot(1).Count, Is.EqualTo(64));
        }

        [Test]
        public void ItemContainerModel_SwapsDifferentStacksAtomically()
        {
            var container = new ItemContainerModel(ContainerAddress.PlayerInventory, 2, false);
            container.ReplaceLocal(new InventoryItem[]
            {
                new InventoryItem { Item = (Items)2, Count = 3 },
                new InventoryItem { Item = (Items)3, Count = 5 }
            });

            Assert.That(container.TryMoveTo(container, 0, 1, 0, _ => 64), Is.True);
            Assert.That(container.GetSlot(0).ItemId, Is.EqualTo(3));
            Assert.That(container.GetSlot(1).ItemId, Is.EqualTo(2));
        }

        [Test]
        public void FurnaceRules_RejectInsertionIntoOutputSlot()
        {
            var source = new ItemContainerModel(ContainerAddress.PlayerInventory, 1, false);
            var furnace = new ItemContainerModel(new ContainerAddress(ContainerKind.Furnace, 1), 3, false,
                new FurnaceContainerRules(_ => true, _ => true));
            source.ReplaceLocal(new[] { new InventoryItem { Item = (Items)2, Count = 1 } });

            Assert.That(source.TryMoveTo(furnace, 0, 2, 1, _ => 64), Is.False);
            Assert.That(source.GetSlot(0).Count, Is.EqualTo(1));
            Assert.That(furnace.GetSlot(2).Count, Is.Zero);
        }

        [Test]
        public void SlotRules_MakeFutureTypedContainerConstraintsInjectable()
        {
            var source = new ItemContainerModel(ContainerAddress.PlayerInventory, 1, false);
            var chest = new ItemContainerModel(new ContainerAddress(ContainerKind.Chest, 8), 2, false,
                new SlotContainerRules((slot, _) => slot == 1));
            source.ReplaceLocal(new[] { new InventoryItem { Item = (Items)2, Count = 1 } });

            Assert.That(source.TryMoveTo(chest, 0, 0, 0, _ => 64), Is.False);
            Assert.That(source.TryMoveTo(chest, 0, 1, 0, _ => 64), Is.True);
        }

        [Test]
        public void ContainerCollection_RejectsConflictingDuplicateContractAndSupportsClose()
        {
            var containers = new ContainerCollection();
            var address = new ContainerAddress(ContainerKind.Chest, 42);
            containers.Open(address, 18, false);

            Assert.Throws<InvalidOperationException>(() => containers.Open(address, 9, false));
            Assert.That(containers.Count, Is.EqualTo(1));
            Assert.That(containers.Close(address), Is.True);
            Assert.That(containers.TryGet(address, out _), Is.False);
        }

        [Test]
        public void InventoryFacade_HasNoParallelSlotArraysOrSceneObjectBindings()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.DeclaredOnly;
            FieldInfo[] fields = typeof(Inventory).GetFields(flags);

            Assert.That(fields.Any(field => field.FieldType == typeof(InventoryItem[])), Is.False);
            Assert.That(fields.Any(field => typeof(GameObject).IsAssignableFrom(field.FieldType)), Is.False);
            Assert.That(fields.Any(field => typeof(Transform).IsAssignableFrom(field.FieldType)), Is.False);
            Assert.That(typeof(InventorySlot).GetFields(flags).Any(field => field.FieldType == typeof(Inventory)),
                Is.False, "Generated slots must send commands through IInventoryActions");
        }

        [TestCase(10, 0, DamageType.Physical, 10)]
        [TestCase(10, 25, DamageType.Physical, 5)]
        [TestCase(10, 25, DamageType.Fire, 10)]
        [TestCase(-1, 0, DamageType.Physical, 0)]
        public void HealthRules_ApplyArmorOnlyToPhysicalDamage(int damage, int armor, DamageType type, int expected)
        {
            Assert.That(HealthRules.AppliedDamage(damage, armor, type), Is.EqualTo(expected));
        }

        [Test]
        public void HealthRules_CooldownAndMaximumHealthAreDeterministic()
        {
            Assert.That(HealthRules.IsDamageCooldownReady(10.5f, 10f, .5f), Is.False);
            Assert.That(HealthRules.IsDamageCooldownReady(10.51f, 10f, .5f), Is.True);
            Assert.That(HealthRules.ClampHealth(30, 20, 4), Is.EqualTo(24));
            Assert.That(HealthRules.ClampHealth(-2, 20, 4), Is.Zero);
        }

        [Test]
        public void PlayerFacade_DoesNotOwnUnityFrameLoops()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Assert.That(typeof(Player).GetMethod("Update", flags), Is.Null);
            Assert.That(typeof(Player).GetMethod("FixedUpdate", flags), Is.Null);
        }

        [Test]
        public void GameSession_ReplacingSessionDisposesPreviousOwner()
        {
            var previous = new DisposableSession();
            var next = new DisposableSession();
            GameSession.Set(previous);

            GameSession.Set(next);

            Assert.That(previous.IsDisposed, Is.True);
            Assert.That(next.IsDisposed, Is.False);
            Assert.That(GameSession.Current, Is.SameAs(next));
        }

        [Test]
        public void NetworkAutomaticReconnectInterval_IsFiveSeconds()
        {
            Assert.That(NetworkManager.AutomaticReconnectIntervalSeconds, Is.EqualTo(5f));
        }

        [Test]
        public void BrowserResume_ReconnectsOnlyForAnActiveClosedSession()
        {
            Assert.That(NetworkManager.ShouldScheduleReconnectAfterResume(true, false, true), Is.True);
            Assert.That(NetworkManager.ShouldScheduleReconnectAfterResume(true, false, false), Is.False);
            Assert.That(NetworkManager.ShouldScheduleReconnectAfterResume(false, false, true), Is.False);
            Assert.That(NetworkManager.ShouldScheduleReconnectAfterResume(true, true, true), Is.False);
        }

        [Test]
        public void Reconnect_InvalidatesActiveOnlineChunksForAuthoritativeReload()
        {
            GameObject gameObject = new GameObject("ReconnectChunkResyncTest");
            World world = null;
            try
            {
                world = gameObject.AddComponent<World>();
                world.ConfigureSessionMode(true);
                var active = (System.Collections.Generic.List<ChunkCoord>)typeof(World)
                    .GetField("_activeChunks", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(world);
                var chunks = (Chunk[,])typeof(World)
                    .GetField("_chunks", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(world);
                var activeChunk = new Chunk(new ChunkCoord(10, 11), world, false)
                {
                    IsVoxelMapPopulated = true
                };
                var inactiveChunk = new Chunk(new ChunkCoord(12, 13), world, false)
                {
                    IsVoxelMapPopulated = true
                };
                chunks[10, 11] = activeChunk;
                chunks[12, 13] = inactiveChunk;
                active.Add(activeChunk.Coord);

                int invalidated = world.ResynchronizeActiveOnlineChunks();

                Assert.That(invalidated, Is.EqualTo(1));
                Assert.That(activeChunk.IsVoxelMapPopulated, Is.False,
                    "The chunk generator must request this active chunk from the new server session");
                Assert.That(inactiveChunk.IsVoxelMapPopulated, Is.True,
                    "Inactive cached chunks should remain untouched until normal streaming needs them");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
                if (World.Instance == world) World.Instance = null;
            }
        }

        [Test]
        public void ChunkArrival_InvalidatesOnlyNeighborSlicesWithBoundaryBlocks()
        {
            GameObject gameObject = new GameObject("ChunkBoundaryInvalidationTest");
            World world = null;
            try
            {
                world = gameObject.AddComponent<World>();
                var chunks = (Chunk[,])typeof(World)
                    .GetField("_chunks", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(world);
                var arrived = new Chunk(new ChunkCoord(10, 10), world, false)
                {
                    IsVoxelMapPopulated = true
                };
                var neighbor = new Chunk(new ChunkCoord(9, 10), world, false)
                {
                    IsVoxelMapPopulated = true
                };
                var diagonal = new Chunk(new ChunkCoord(9, 9), world, false)
                {
                    IsVoxelMapPopulated = true
                };
                neighbor.VoxelMap[15, 40, 3] = 1;
                neighbor.VoxelMap[8, 90, 8] = 1;
                diagonal.VoxelMap[15, 48, 15] = 1;
                chunks[10, 10] = arrived;
                chunks[9, 10] = neighbor;
                chunks[9, 9] = diagonal;
                var active = (System.Collections.Generic.List<ChunkCoord>)typeof(World)
                    .GetField("_activeChunks", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(world);
                active.Add(neighbor.Coord);

                world.OnChunkVoxelMapReady(arrived);

                var dirty = (bool[])typeof(Chunk)
                    .GetField("_dirtySlices", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(neighbor);
                Assert.That(neighbor.needToUpdate, Is.True);
                Assert.That(dirty[5], Is.True, "The occupied border section needs new faces and AO");
                Assert.That(dirty[11], Is.False, "An interior block must not force a distant section rebuild");
                var diagonalDirty = (bool[])typeof(Chunk)
                    .GetField("_dirtySlices", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(diagonal);
                Assert.That(diagonalDirty[6], Is.True, "Corner AO depends on the diagonal chunk");
                Assert.That(diagonal.needToUpdate, Is.False,
                    "An inactive neighbor should wait until it re-enters the view distance");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
                if (World.Instance == world) World.Instance = null;
            }
        }

        [Test]
        public void ChunkUpdate_QueuesMeshWorkInsteadOfBuildingImmediately()
        {
            GameObject gameObject = new GameObject("ChunkUpdateQueueTest");
            try
            {
                World world = gameObject.AddComponent<World>();
                Chunk chunk = new Chunk(new ChunkCoord(5, 5), world, false);
                chunk.MarkSliceDirtyFromWorldY(32);

                chunk.UpdateChunk();

                Assert.That(chunk.needToUpdate, Is.True);
                Assert.That(chunk.IsUpdating, Is.False);
                Assert.That(chunk.HasDirtySlices, Is.True,
                    "The world update loop should consume the pending mesh work");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void AmbientOcclusionToggle_RestoresConfiguredMaterialStrength()
        {
            Shader shader = Shader.Find("Minecraft/BlocksNew");
            Assert.That(shader, Is.Not.Null);
            Material material = new Material(shader);
            GameObject gameObject = new GameObject("AmbientOcclusionToggleTest");
            World previousWorld = World.Instance;
            bool previousValue = Chunk.AmbientOcclusionEnabled;
            try
            {
                material.SetFloat("_AO", 0.65f);
                World world = gameObject.AddComponent<World>();
                World.Instance = world;
                world.Material = material;
                typeof(World).GetField("runtimeInitialized", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(world, true);

                Chunk.SetAmbientOcclusion(false);
                Assert.That(material.GetFloat("_AO"), Is.EqualTo(0f));
                Chunk.SetAmbientOcclusion(true);
                Assert.That(material.GetFloat("_AO"), Is.EqualTo(0.65f).Within(0.001f));
            }
            finally
            {
                Chunk.AmbientOcclusionEnabled = previousValue;
                UnityEngine.Object.DestroyImmediate(gameObject);
                UnityEngine.Object.DestroyImmediate(material);
                World.Instance = previousWorld;
            }
        }

        [Test]
        public void WebGlServerUrl_AlwaysPrefersConfiguredEndpoint()
        {
            Assert.That(NetworkManager.ResolveServerUrl("ws://localhost:3000", "http://localhost:61616/index.html"),
                Is.EqualTo("ws://localhost:3000"));
            Assert.That(NetworkManager.ResolveServerUrl("ws://localhost:3000", "https://play.example.com/game/index.html"),
                Is.EqualTo("ws://localhost:3000"));
            Assert.That(NetworkManager.ResolveServerUrl("ws://localhost:3000", string.Empty),
                Is.EqualTo("ws://localhost:3000"));
            Assert.That(NetworkManager.ResolveServerUrl(string.Empty, string.Empty),
                Is.EqualTo("ws://localhost:3000"), "Editor development keeps an explicit localhost fallback");
            Assert.That(NetworkManager.ResolveServerUrl(string.Empty, "https://play.example.com/index.html"),
                Is.EqualTo("wss://play.example.com/ws"), "Same-origin WSS is only a fallback when no server is configured");
        }

        [Test]
        public void EditorPlayProfile_CanPreviewBothPublicEntryAndLocalServer()
        {
            Assert.That(ClientEntryProfileSettings.Resolve(true, (int)ClientEntryProfile.PublicBuild),
                Is.EqualTo(ClientEntryProfile.PublicBuild));
            Assert.That(ClientEntryProfileSettings.Resolve(true, (int)ClientEntryProfile.PublicUiLocalServer),
                Is.EqualTo(ClientEntryProfile.PublicUiLocalServer));
            Assert.That(ClientEntryProfileSettings.Resolve(true, (int)ClientEntryProfile.Development),
                Is.EqualTo(ClientEntryProfile.Development));
            Assert.That(ClientEntryProfileSettings.Resolve(false, (int)ClientEntryProfile.Development),
                Is.EqualTo(ClientEntryProfile.PublicBuild), "Player builds ignore Editor preferences");
            Assert.That(ClientEntryProfileSettings.Resolve(false, (int)ClientEntryProfile.PublicBuild, true),
                Is.EqualTo(ClientEntryProfile.PublicUiLocalServer), "Local Docker build uses the Editor's public local profile");

            var localDirectory = new HttpServerDirectorySource("http://localhost:3100", true, true);
            ServerDirectoryResult local = localDirectory.GetServersAsync(
                new ServerDirectoryRequest(ServerCompatibility.ClientVersion),
                System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(local.Servers.Count, Is.EqualTo(1));
            Assert.That(local.Servers[0].Id, Is.EqualTo("local-docker"));
            Assert.That(local.Servers[0].SessionApiUrl, Is.EqualTo("http://localhost:3100/v1/guest/session"));
        }

        [Test]
        public void RemotePickaxePose_GripsAtPalmAndFollowsArmYaw()
        {
            var shoulder = new GameObject("RightArmPivot");
            var held = new GameObject("HeldItem");
            var voxel = new GameObject("VoxelItem");
            try
            {
                held.transform.SetParent(shoulder.transform, false);
                voxel.transform.SetParent(held.transform, false);
                voxel.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                RemoteHeldItemPose.Apply(held.transform, 1102); // stone pickaxe
                Assert.That(Quaternion.Angle(held.transform.localRotation,
                    Quaternion.AngleAxis(-8f, Vector3.right) *
                    Quaternion.AngleAxis(90f, Vector3.right) * Quaternion.AngleAxis(180f, Vector3.up) *
                    Quaternion.AngleAxis(-90f, Vector3.up) * Quaternion.AngleAxis(55f, Vector3.forward)),
                    Is.LessThan(.1f));
                Assert.That(held.transform.localScale.x, Is.EqualTo(.85f * .88f).Within(.001f));

                // The stone_pickaxe texture's handle is at bottom-left in XZ.
                Vector3 handlePixel = new Vector3(-.375f, 0f, -.375f);
                Vector3 palm = shoulder.transform.TransformPoint(new Vector3(0f, -.54f, -.02f));
                Vector3 grip = voxel.transform.TransformPoint(handlePixel);
                Assert.That(Vector3.Distance(grip, palm), Is.LessThan(.04f));
                Assert.That(palm.z, Is.LessThan(0f), "The handle should sit deeper inside the arm");
                Vector3 head = voxel.transform.TransformPoint(new Vector3(.25f, 0f, .25f));
                Assert.That(head.y, Is.GreaterThan(palm.y - .06f),
                    "The pickaxe should not droop below the hand");
                Assert.That(head.y, Is.LessThan(palm.y + .35f),
                    "The pickaxe head must not rise in front of the player's face");
                Assert.That(head.z, Is.GreaterThan(palm.z + .25f),
                    "The pickaxe head should extend forward from the hand");

                shoulder.transform.rotation = Quaternion.Euler(0f, 110f, 0f);
                grip = voxel.transform.TransformPoint(handlePixel);
                palm = shoulder.transform.TransformPoint(new Vector3(0f, -.54f, -.02f));
                Assert.That(Vector3.Distance(grip, palm), Is.LessThan(.04f),
                    "The item pose must remain attached when the player turns");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(shoulder);
            }
        }

        [Test]
        public void NetheriteEquipment_RendersArmorAndHeldToolOnRemotePlayer()
        {
            ItemRegistry.Initialize();
            var player = new GameObject("NetheriteRemoteTest");
            try
            {
                var view = player.AddComponent<RemotePlayerView>();
                view.Initialize(42, null, null, false);
                view.SetEquipment(new ushort[] { 613, 614, 615, 616 }, 1105);

                string[] armorPaths = {
                    "HeadPivot/Helmet", "BodyRoot/Chestplate", "BodyRoot/LeftLegPivot/LeftLeggings",
                    "BodyRoot/LeftLegPivot/LeftBoot"
                };
                string[] textureNames = { "netherite_layer_1", "netherite_layer_1",
                    "netherite_layer_2", "netherite_layer_1" };
                for (int index = 0; index < armorPaths.Length; index++)
                {
                    Transform part = player.transform.Find(armorPaths[index]);
                    Assert.That(part, Is.Not.Null, $"Missing remote armor part {armorPaths[index]}");
                    Assert.That(part.gameObject.activeSelf, Is.True);
                    Assert.That(part.GetComponent<MeshRenderer>().sharedMaterial.mainTexture,
                        Is.EqualTo(GameContent.Load<Texture2D>("Content/Textures/Armor/" + textureNames[index])));
                }

                Transform held = player.transform.Find("BodyRoot/RightArmPivot/HeldItem/VoxelItem");
                Assert.That(held, Is.Not.Null);
                Assert.That(held.gameObject.activeSelf, Is.True);
                Assert.That(held.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(0));
                foreach ((ushort itemId, string textureName) in new[] {
                    ((ushort)505, "netherite_sword"), ((ushort)1105, "netherite_pickaxe"),
                    ((ushort)1205, "netherite_axe"), ((ushort)1305, "netherite_shovel"),
                    ((ushort)1405, "netherite_hoe")
                })
                {
                    view.SetEquipment(new ushort[] { 613, 614, 615, 616 }, itemId);
                    Assert.That(held.GetComponent<SpriteToVoxel>().sourceTexture,
                        Is.EqualTo(GameContent.Load<Texture2D>("Content/Textures/Item/" + textureName)));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
            }
        }

        [Test]
        public void RemoteBlockPose_KeepsCubeDiagonalPerpendicularToArm()
        {
            var shoulder = new GameObject("RightArmPivot");
            var held = new GameObject("HeldBlock");
            try
            {
                held.transform.SetParent(shoulder.transform, false);
                RemoteHeldItemPose.Apply(held.transform, 1); // bedrock block model
                Assert.That(Vector3.Distance(held.transform.localPosition, new Vector3(0f, -.54375f, .20f)),
                    Is.LessThan(.01f));
                Assert.That(held.transform.localScale.x, Is.EqualTo(.375f * .5f).Within(.001f));
                Vector3 nearCorner = held.transform.TransformPoint(VoxelData.VoxelVerts[0] - Vector3.one * .5f);
                Vector3 farCorner = held.transform.TransformPoint(VoxelData.VoxelVerts[6] - Vector3.one * .5f);
                Vector3 diagonal = farCorner - nearCorner;
                Assert.That(diagonal.magnitude, Is.EqualTo(Mathf.Sqrt(3f) * .375f * .5f).Within(.001f),
                    "The selected line must cross the whole cube, not one face");
                Assert.That(Vector3.Distance(diagonal.normalized, shoulder.transform.right),
                    Is.LessThan(.001f), "The far corner should point outward from the right arm");
                shoulder.transform.rotation = Quaternion.Euler(-28f, 70f, 0f);
                nearCorner = held.transform.TransformPoint(VoxelData.VoxelVerts[0] - Vector3.one * .5f);
                farCorner = held.transform.TransformPoint(VoxelData.VoxelVerts[6] - Vector3.one * .5f);
                Vector3 worldDiagonal = (farCorner - nearCorner).normalized;
                Vector3 worldArm = shoulder.transform.TransformDirection(Vector3.down);
                Assert.That(Mathf.Abs(Vector3.Dot(worldDiagonal, worldArm)), Is.LessThan(.001f),
                    "The cube must stay perpendicular as the arm swings and the player turns");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(shoulder);
            }
        }

        [Test]
        public void PlayerArmSwing_AttackStopsAndMiningRepeats()
        {
            Assert.That(PlayerArmSwing.Stroke(0f, .32f), Is.EqualTo(0f).Within(.001f));
            Assert.That(PlayerArmSwing.Stroke(.16f, .32f), Is.EqualTo(1f).Within(.001f));
            Assert.That(PlayerArmSwing.Stroke(.33f, .32f), Is.EqualTo(0f));
            Assert.That(PlayerArmSwing.Stroke(.72f, .48f, true), Is.EqualTo(1f).Within(.001f));
            Assert.That(PlayerArmSwing.Stroke(-.1f, .48f, true), Is.EqualTo(0f));
        }

        [Test]
        public void FirstPersonSwing_KeepsGripAndStrikesTowardTarget()
        {
            Vector3 rest = new Vector3(0f, -.1f, 0f);
            Vector3 grip = new Vector3(.36f, -.05f, .42f);
            FirstPersonHeldItemSwing.Pose(rest, Quaternion.identity, grip, 1f,
                out Vector3 position, out Quaternion rotation);
            Vector3 movedGrip = position + rotation * grip;
            Assert.That(Vector3.Distance(movedGrip, rest + grip + new Vector3(-.09f, .025f, .04f)),
                Is.LessThan(.0001f));
            // The item object's scene rotation matches the block; its voxel mesh
            // is turned upright internally, so the strike advances the head in camera Z.
            Quaternion modelRotation = Quaternion.Euler(30f, 0f, 0f) *
                Quaternion.Euler(-90f, 90f, 0f);
            Vector3 headFromHandle = modelRotation * new Vector3(.75f, 0f, .75f);
            Vector3 uprightHead = Quaternion.Euler(-90f, 90f, 0f) * new Vector3(.75f, 0f, .75f);
            Assert.That(headFromHandle.z, Is.GreaterThan(uprightHead.z),
                "The 30-degree tilt should lean the pickaxe head forward");
            Vector3 strikingHead = rotation * headFromHandle;
            Assert.That(strikingHead.z, Is.GreaterThan(headFromHandle.z),
                "The pickaxe head should move toward the block, not back toward the camera");
        }

        [Test]
        public void FirstPersonSwing_UsesSameGripForItemAndBlock()
        {
            var item = new GameObject("Item");
            var block = new GameObject("Block");
            try
            {
                item.transform.localPosition = block.transform.localPosition = new Vector3(.37f, -.115f, .418f);
                item.transform.localRotation = block.transform.localRotation = Quaternion.identity;
                block.transform.localScale = Vector3.one * .2f;
                item.SetActive(true);
                block.SetActive(false);
                Vector3 itemGrip = FirstPersonHeldItemSwing.Grip(item, block);
                Assert.That(Vector3.Distance(itemGrip, new Vector3(.37f, -.215f, .318f)),
                    Is.LessThan(.0001f));
                item.SetActive(false);
                block.SetActive(true);
                Assert.That(FirstPersonHeldItemSwing.Grip(item, block), Is.EqualTo(itemGrip));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(item);
                UnityEngine.Object.DestroyImmediate(block);
            }
        }

        [Test]
        public void PlayerTransform_CarriesSwingAndMiningPoseFlags()
        {
            byte flags = (byte)(PlayerPoseFlags.Breaking | PlayerPoseFlags.Swinging);
            byte[] packet = NetworkProtocol.CreatePlayerTransform(1, 2, Vector3.zero, Vector3.zero,
                0f, 0f, flags);
            Assert.That(packet[NetworkProtocol.BinaryHeaderSize + 36], Is.EqualTo(flags));
        }

        [Test]
        public void EnchantmentGlint_UsesNonemptyNbtAndOptionalEquipmentFlag()
        {
            var item = new InventoryItem { Item = (Items)1102, Count = 1, Components = new ItemComponents() };
            Assert.That(ItemEnchantmentGlint.HasGlint(item), Is.False);
            item.Components.Values[ItemComponentKeys.Enchantments] = ItemTagValue.List(ItemTagType.Compound,
                new[] { ItemTagValue.Compound() });
            Assert.That(ItemEnchantmentGlint.HasGlint(item), Is.True);
            item.Components.Values[ItemComponentKeys.Enchantments] = ItemTagValue.List(ItemTagType.Compound, null);
            item.Components.Values[ItemComponentKeys.MinecraftEnchantments] = ItemTagValue.Compound(
                new Dictionary<string, ItemTagValue> {
                    { "levels", ItemTagValue.Compound() },
                    { "show_in_tooltip", ItemTagValue.Byte(1) }
                });
            Assert.That(ItemEnchantmentGlint.HasGlint(item), Is.False);
            item.Components.Values[ItemComponentKeys.MinecraftEnchantments].CompoundValue["levels"] =
                ItemTagValue.Compound(new Dictionary<string, ItemTagValue> {
                    { "minecraft:efficiency", ItemTagValue.Int(2) }
                });
            Assert.That(ItemEnchantmentGlint.HasGlint(item), Is.True);
            Assert.That(ItemEnchantmentDescription.GetLevel(item.Components, "minecraft:efficiency", 5), Is.EqualTo(2));
            Assert.That(ItemEnchantmentDescription.For(item.Components), Does.Contain("II"));

            byte[] legacy = new byte[NetworkProtocol.BinaryHeaderSize + 14];
            Assert.That(NetworkProtocol.TryReadEntityEquipment(legacy, out EntityEquipmentPacket oldPacket), Is.True);
            Assert.That(oldPacket.GlintFlags, Is.Zero);
            byte[] extended = new byte[NetworkProtocol.BinaryHeaderSize + 15];
            extended[NetworkProtocol.BinaryHeaderSize + 14] = 0x11;
            Assert.That(NetworkProtocol.TryReadEntityEquipment(extended, out EntityEquipmentPacket newPacket), Is.True);
            Assert.That(newPacket.GlintFlags, Is.EqualTo(0x11));
        }

        [Test]
        public void DropChangeBatch_ReadsRemovalAndMovingSpawnInOrder()
        {
            byte[] packet = new byte[NetworkProtocol.BinaryHeaderSize + 2 + 5 + 34];
            packet[0] = NetworkProtocol.BinaryMagic; packet[1] = NetworkProtocol.Version;
            packet[2] = (byte)BinaryOpcode.DropChangeBatch;
            packet[8] = 2;
            packet[10] = 0; WriteUInt32(packet, 11, 42);
            packet[15] = 1; WriteUInt32(packet, 16, 43);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)2), 0, packet, 20, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)7), 0, packet, 22, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(1.5f), 0, packet, 24, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(2.5f), 0, packet, 28, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(3.5f), 0, packet, 32, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(.25f), 0, packet, 36, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(.5f), 0, packet, 40, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(-.25f), 0, packet, 44, 4);

            Assert.That(NetworkProtocol.TryReadDropChangeBatch(packet, out DropChangePacket[] changes), Is.True);
            Assert.That(changes.Length, Is.EqualTo(2));
            Assert.That((changes[0].Removed, changes[0].Id), Is.EqualTo((true, 42u)));
            Assert.That((changes[1].Removed, changes[1].Id, changes[1].Drop.ItemId, changes[1].Drop.Count),
                Is.EqualTo((false, 43u, (ushort)2, (ushort)7)));
            Assert.That(changes[1].Drop.Position, Is.EqualTo(new Vector3(1.5f, 2.5f, 3.5f)));
            Assert.That(changes[1].Drop.Velocity, Is.EqualTo(new Vector3(.25f, .5f, -.25f)));
            Assert.That(changes[1].Drop.HasMotion, Is.True);
            Array.Resize(ref packet, packet.Length - 1);
            Assert.That(NetworkProtocol.TryReadDropChangeBatch(packet, out _), Is.False);
        }

        [Test]
        public void ServerDirectoryStub_ReturnsLocalDevelopmentServer()
        {
            var source = new LocalServerDirectorySource();

            ServerDirectoryResult result = source.GetServersAsync(
                new ServerDirectoryRequest("0.1.0"), System.Threading.CancellationToken.None)
                .GetAwaiter().GetResult();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Servers.Count, Is.EqualTo(1));
            Assert.That(result.Servers[0].Id, Is.EqualTo("local"));
            Assert.That(result.Servers[0].WebSocketUrl, Is.EqualTo("ws://localhost:3000"));
        }

        [Test]
        public void ServerDirectory_AcceptsOnlyAbsoluteWebSocketEndpoints()
        {
            Assert.That(NetworkManager.IsSupportedServerEndpoint("ws://localhost:3000"), Is.True);
            Assert.That(NetworkManager.IsSupportedServerEndpoint("ws://127.0.0.1:3000"), Is.True);
            Assert.That(NetworkManager.IsSupportedServerEndpoint("wss://[::1]:3000"), Is.True);
            Assert.That(NetworkManager.IsSupportedServerEndpoint("wss://game.example.com/ws"), Is.False);
            Assert.That(NetworkManager.IsSupportedServerEndpoint("https://game.example.com"), Is.False);
            Assert.That(NetworkManager.IsSupportedServerEndpoint("/ws"), Is.False);
            Assert.That(NetworkManager.IsSupportedServerEndpoint(string.Empty), Is.False);
        }

        [Test]
        public void ClusterCredentials_UseIndependentStorageKeys()
        {
            string eu = NetworkManager.ClusterCredentialPreferenceKey("eu-an");
            string ru = NetworkManager.ClusterCredentialPreferenceKey("ru-an");

            Assert.That(eu, Is.EqualTo("voxalon_identity_credential_v1:eu-an"));
            Assert.That(ru, Is.EqualTo("voxalon_identity_credential_v1:ru-an"));
            Assert.That(eu, Is.Not.EqualTo(ru));
            Assert.Throws<System.ArgumentException>(() =>
                NetworkManager.ClusterCredentialPreferenceKey("invalid cluster"));
        }

        [Test]
        public void JoinRequest_CarriesSignedSessionTicket()
        {
            string json = NetworkProtocol.CreateJoinJson(string.Empty, string.Empty, 17, "signed-ticket",
                "0.1.0", "webgl", "desktop", "ru");

            StringAssert.Contains("\"sessionTicket\":\"signed-ticket\"", json);
            StringAssert.Contains("\"requestId\":17", json);
            StringAssert.Contains("\"clientBuild\":\"0.1.0\"", json);
            StringAssert.Contains("\"platform\":\"webgl\"", json);
            StringAssert.Contains("\"deviceType\":\"desktop\"", json);
            StringAssert.Contains("\"language\":\"ru\"", json);
        }

        [Test]
        public void CapabilityHandshake_RejectsUnknownServerRequirement()
        {
            Assert.That(NetworkProtocol.SupportsRequirements(
                SessionCapabilities.Client,
                new[] { SessionCapabilities.WorldActionsV1, "future-combat-v9" }), Is.False);
            Assert.That(NetworkProtocol.SupportsRequirements(
                SessionCapabilities.Client,
                new[] { SessionCapabilities.InventoryActionsV1 }), Is.True);
        }

        [Test]
        public void CraftRequest_UsesVersionedJsonContract()
        {
            string json = NetworkProtocol.CreateCraftJson("minecraft:stone_sword", 2, 17);
            var message = JsonUtility.FromJson<JsonCraftMessage>(json);

            Assert.That(message.v, Is.EqualTo(NetworkProtocol.Version));
            Assert.That(message.type, Is.EqualTo("craft"));
            Assert.That(message.requestId, Is.EqualTo(17));
            Assert.That(message.payload.recipeId, Is.EqualTo("minecraft:stone_sword"));
            Assert.That(message.payload.count, Is.EqualTo(2));
        }

        [Test]
        public void ServerUiAction_UsesOpaqueVersionedJsonContract()
        {
            string json = NetworkProtocol.CreateServerUiActionJson(
                "feature.window", 12, "primary", "selected-row", 44);
            var message = JsonUtility.FromJson<JsonServerUiActionMessage>(json);

            Assert.That(message.v, Is.EqualTo(NetworkProtocol.Version));
            Assert.That(message.type, Is.EqualTo("ui_action"));
            Assert.That(message.requestId, Is.EqualTo(44));
            Assert.That(message.payload.windowId, Is.EqualTo("feature.window"));
            Assert.That(message.payload.revision, Is.EqualTo(12));
            Assert.That(message.payload.actionId, Is.EqualTo("primary"));
            Assert.That(message.payload.selection, Is.EqualTo("selected-row"));
            Assert.That(json, Does.Not.Contain("buy"));
            Assert.That(json, Does.Not.Contain("sell"));
        }

        [Test]
        public void ServerUiTemplateRegistry_IsAllowListed()
        {
            Assert.That(ServerUiTemplateRegistry.Supports("catalog_details"), Is.True);
            Assert.That(ServerUiTemplateRegistry.Supports("arbitrary_remote_prefab"), Is.False);
        }

        [Test]
        public void HudZoneRegistry_IsAllowListed()
        {
            Assert.That(HudZoneRegistry.Supports("bottom_left_feed"), Is.True);
            Assert.That(HudZoneRegistry.Supports("top_right_actions"), Is.True);
            Assert.That(HudZoneRegistry.Supports("hotbar_left"), Is.True);
            Assert.That(HudZoneRegistry.Supports("hotbar_right"), Is.True);
            Assert.That(HudZoneRegistry.Supports("hotbar_status"), Is.True);
            Assert.That(HudZoneRegistry.Supports("top_center_events"), Is.True);
            Assert.That(HudZoneRegistry.Supports("center_notifications"), Is.True);
            Assert.That(HudZoneRegistry.Supports("server_absolute_position"), Is.False);
        }

        [Test]
        public void ServerUiRecommendedHotkeys_AcceptOnlySingleLetters()
        {
            Assert.That(UIController.TryParseRecommendedHotkey("b", out KeyCode buyer), Is.True);
            Assert.That(buyer, Is.EqualTo(KeyCode.B));
            Assert.That(UIController.TryParseRecommendedHotkey("M", out KeyCode donate), Is.True);
            Assert.That(donate, Is.EqualTo(KeyCode.M));
            Assert.That(UIController.TryParseRecommendedHotkey("Escape", out _), Is.False);
            Assert.That(UIController.TryParseRecommendedHotkey("1", out _), Is.False);
        }

        [Test]
        public void HudLaneLayout_SortsFromAnchorInGrowthDirection()
        {
            var root = new GameObject("Lane", typeof(RectTransform), typeof(HudLaneLayout));
            var later = new GameObject("Later", typeof(RectTransform), typeof(HudElementLayout));
            var first = new GameObject("First", typeof(RectTransform), typeof(HudElementLayout));
            try
            {
                later.transform.SetParent(root.transform, false);
                first.transform.SetParent(root.transform, false);
                ((RectTransform)later.transform).sizeDelta = new Vector2(50f, 20f);
                ((RectTransform)first.transform).sizeDelta = new Vector2(40f, 20f);
                later.GetComponent<HudElementLayout>().Configure("later", 20, 1);
                first.GetComponent<HudElementLayout>().Configure("first", 10, 1);
                HudLaneLayout lane = root.GetComponent<HudLaneLayout>();
                lane.Configure(HudGrowthDirection.Right, 12f);
                lane.Rebuild();

                Assert.That(((RectTransform)first.transform).anchoredPosition.x, Is.EqualTo(0f));
                Assert.That(((RectTransform)later.transform).anchoredPosition.x, Is.EqualTo(52f));

                lane.Configure(HudGrowthDirection.Up, 12f, 0f);
                Assert.That(((RectTransform)first.transform).pivot.x, Is.EqualTo(0f),
                    "Bottom-left lanes must align the whole element inside the screen");
                lane.Configure(HudGrowthDirection.Down, 12f, 1f);
                Assert.That(((RectTransform)first.transform).pivot.x, Is.EqualTo(1f),
                    "Top-right lanes must align the whole element inside the screen");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ContainerGridBuilder_CreatesAddressedBoundSlots()
        {
            var session = new DisposableSession();
            var owner = new GameObject("GeneratedInventory");
            try
            {
                var ui = owner.AddComponent<ClientGameUiService>();
                ui.Initialize(owner.transform);
                using IClientGameUiLayer layer = ui.CreateLayerHandle("InventoryTest");
                RectTransform root = ((IUguiClientGameUiContainer)layer.Root).RectTransform;
                var chestAddress = new ContainerAddress(ContainerKind.Chest, 42);
                session.Containers.Open(chestAddress, 18, false);
                var slots = ContainerGridBuilder.CreateGrid(root, chestAddress, 9, 6, 3,
                    session.Containers, session);

                Assert.That(slots.Count, Is.EqualTo(6));
                Assert.That(slots[0].Address, Is.EqualTo(new ContainerSlotAddress(chestAddress, 9)));
                Assert.That(slots[5].Address, Is.EqualTo(new ContainerSlotAddress(chestAddress, 14)));
                Assert.That(slots[0].IsBound, Is.True);
                Assert.That(root.GetComponent<UnityEngine.UI.GridLayoutGroup>().constraintCount, Is.EqualTo(3));
                Assert.That(root.GetComponent<UnityEngine.UI.GridLayoutGroup>().cellSize, Is.EqualTo(new Vector2(150f, 150f)));
                Assert.That(slots[0].GetComponent<InventorySlot>(), Is.Not.Null);
                Assert.That(slots[0].transform.Find("Material"), Is.Not.Null);
                Assert.That(slots[0].transform.Find("Amount"), Is.Not.Null);
                Assert.That(slots[0].transform.Find("Material").GetComponent<UnityEngine.UI.RawImage>().enabled,
                    Is.False, "Empty generated slots must not render RawImage's default white texture");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                session.Dispose();
            }
        }

        [Test]
        public void ContainerScrollGrid_ShowsThreeBySixMainInventory()
        {
            var session = new DisposableSession();
            var owner = new GameObject("Inventory");
            try
            {
                var ui = owner.AddComponent<ClientGameUiService>();
                ui.Initialize(owner.transform);
                using IClientGameUiLayer layer = ui.CreateLayerHandle("InventoryTest");
                RectTransform root = ((IUguiClientGameUiContainer)layer.Root).RectTransform;
                session.Containers.Open(ContainerAddress.PlayerInventory,
                    PlayerInventoryLayout.TotalSlotCount, false);
                ContainerScrollGridView view = ContainerScrollGridView.Create(root,
                    ContainerAddress.PlayerInventory, PlayerInventoryLayout.HotbarSlotCount,
                    PlayerInventoryLayout.MainSlotCount, 6, 3, session.Containers, session);

                Assert.That(view.Slots.Count, Is.EqualTo(18));
                Assert.That(((RectTransform)view.transform).sizeDelta.y, Is.EqualTo(458f));
                Assert.That(view.ScrollRect.vertical, Is.False);
                Assert.That(view.ScrollRect.horizontal, Is.False);
                Assert.That(view.Scrollbar, Is.Null);
                Assert.That(view.transform.Find("Viewport/Content").GetComponent<UnityEngine.UI.GridLayoutGroup>()
                    .constraintCount, Is.EqualTo(6));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                session.Dispose();
            }
        }

        [Test]
        public void MinecraftCanvasLayout_PreservesAspectAndNeverCropsReferenceCanvas()
        {
            var canvas = new GameObject("ResponsiveCanvas", typeof(RectTransform), typeof(UnityEngine.Canvas),
                typeof(UnityEngine.UI.CanvasScaler));
            try
            {
                UnityEngine.UI.CanvasScaler scaler = canvas.GetComponent<UnityEngine.UI.CanvasScaler>();
                MinecraftCanvasLayout.Configure(scaler);

                Assert.That(scaler.uiScaleMode,
                    Is.EqualTo(UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize));
                Assert.That(scaler.referenceResolution, Is.EqualTo(new Vector2(1920f, 1080f)));
                Assert.That(scaler.screenMatchMode,
                    Is.EqualTo(UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvas);
            }
        }

        [Test]
        public void ToolbeltSlotStyle_UsesSmallerRaisedIcon()
        {
            ContainerSlotStyle style = ContainerSlotStyle.MinecraftToolbelt;

            Assert.That(style.IconScale, Is.EqualTo(0.7f));
            Assert.That(style.IconOffset, Is.EqualTo(new Vector2(0f, 7.5f)));
            Assert.That(style.CountOnIcon, Is.True,
                "Toolbelt count must sit on the icon's lower-right corner");
            Assert.That(style.CountExpansion, Is.EqualTo(10f));
            Assert.That(ContainerSlotStyle.Minecraft.IconScale, Is.EqualTo(0.8f),
                "Inventory icon sizing must remain unchanged");
            Assert.That(ContainerSlotStyle.Minecraft.CountOnIcon, Is.True,
                "Inventory and future generated containers must use the same count placement");
            Assert.That(ContainerSlotStyle.Minecraft.CountExpansion, Is.EqualTo(10f));
        }

        [Test]
        public void MinecraftButtonFactory_HidesAndRestoresHotkeysWithTouchMode()
        {
            var root = new GameObject("Buttons", typeof(RectTransform));
            IClientGameUiLayer layer = null;
            try
            {
                ClientGameUiService ui = root.AddComponent<ClientGameUiService>();
                ui.Initialize(root.transform);
                layer = ui.CreateLayerHandle("TestButtons");
                RectTransform parent = ((IUguiClientGameUiContainer)layer.Root).RectTransform;
                MinecraftButtonFactory.SetTouchMode(false);
                UnityEngine.UI.Button button = MinecraftButtonFactory.Create(parent, "TestButton", null);
                MinecraftButtonFactory.SetHotkeyLabel(button, "E", false);
                Transform hint = button.transform.Find("HotkeyLabel");
                Assert.That(hint.gameObject.activeSelf, Is.True);

                MinecraftButtonFactory.SetTouchMode(true);
                Assert.That(hint.gameObject.activeSelf, Is.False);
                MinecraftButtonFactory.SetHotkeyLabel(button, "F", false);
                Assert.That(hint.gameObject.activeSelf, Is.False);

                MinecraftButtonFactory.SetTouchMode(false);
                Assert.That(hint.gameObject.activeSelf, Is.True);
                MinecraftButtonFactory.SetHotkeyLabel(button, string.Empty, false);
                MinecraftButtonFactory.SetTouchMode(true);
                MinecraftButtonFactory.SetTouchMode(false);
                Assert.That(hint.gameObject.activeSelf, Is.False);
            }
            finally
            {
                layer?.Dispose();
                UnityEngine.Object.DestroyImmediate(root);
                MinecraftButtonFactory.SetTouchMode(false);
            }
        }

        [Test]
        public void ItemGraphic_PreparesDragCanvasShaderChannels()
        {
            var canvasObject = new GameObject("DragCanvas", typeof(RectTransform), typeof(UnityEngine.Canvas));
            var imageObject = new GameObject("Material", typeof(RectTransform), typeof(UnityEngine.UI.RawImage));
            try
            {
                imageObject.transform.SetParent(canvasObject.transform, false);
                MinecraftItemGraphic.PrepareForCanvas(imageObject.GetComponent<UnityEngine.UI.RawImage>(),
                    canvasObject.GetComponent<UnityEngine.Canvas>());
                AdditionalCanvasShaderChannels channels = canvasObject.GetComponent<UnityEngine.Canvas>().additionalShaderChannels;
                Assert.That((channels & AdditionalCanvasShaderChannels.TexCoord1) != 0, Is.True);
                Assert.That((channels & AdditionalCanvasShaderChannels.TexCoord2) != 0, Is.True);
                Assert.That((channels & AdditionalCanvasShaderChannels.TexCoord3) != 0, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasObject);
            }
        }

        [Test]
        public void ItemGraphic_WebGlMaterialIsSerializedInResources()
        {
            Material material = GameContent.Load<Material>("Materials/Minecraft Item UI");

            Assert.That(material, Is.Not.Null,
                "The item UI shader must be referenced by an asset so WebGL does not strip it.");
            Assert.That(material.shader, Is.Not.Null);
            Assert.That(material.shader.name, Is.EqualTo("Minecraft/ItemUI"));
        }

        [Test]
        public void ItemGraphic_GeneratedItemKeepsVisibleWidthInGuiPlane()
        {
            var display = new MinecraftModelDatabase.Display
            {
                rotation = Vector3.zero,
                translation = Vector3.zero,
                scale = Vector3.one
            };
            var method = typeof(MinecraftItemGraphic).GetMethod("ApplyGeneratedDisplay",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

            Assert.That(method, Is.Not.Null);
            Vector3 left = (Vector3)method.Invoke(null, new object[] { new Vector3(-0.5f, 0f, 0f), display });
            Vector3 right = (Vector3)method.Invoke(null, new object[] { new Vector3(0.5f, 0f, 0f), display });

            Assert.That(right.x - left.x, Is.EqualTo(1f).Within(0.0001f),
                "A generated sword icon must not be rotated edge-on by the block-model correction");
        }

        [TestCase("invalid_position", SessionRejectionReason.InvalidPosition)]
        [TestCase("too_fast", SessionRejectionReason.TooFast)]
        [TestCase("inventory_full", SessionRejectionReason.InventoryFull)]
        [TestCase("rate_limited", SessionRejectionReason.RateLimited)]
        [TestCase("collision", SessionRejectionReason.Collision)]
        [TestCase("revision_conflict", SessionRejectionReason.Conflict)]
        [TestCase("unrecognized", SessionRejectionReason.Unknown)]
        public void ServerRejectionCode_MapsToTransportNeutralReason(string code, SessionRejectionReason expected)
        {
            Assert.That(OnlineGameSession.MapRejectionReason(code), Is.EqualTo(expected));
        }

        [Test]
        public void SessionReadiness_RequiresAllOwnAuthoritativeStateAndResets()
        {
            var readiness = new SessionReadinessTracker();
            readiness.Begin(42);
            readiness.RecordInventory();
            readiness.RecordEquipment(7);
            readiness.RecordPose(42);
            readiness.RecordLife(42);
            Assert.That(readiness.IsReady, Is.False);

            readiness.RecordEquipment(42);
            Assert.That(readiness.IsReady, Is.True);
            readiness.Reset();
            Assert.That(readiness.IsReady, Is.False);
        }

        [Test]
        public void GameplayInputGate_RequiresReadinessIndependentlyOfUiAndPlatformPause()
        {
            Assert.That(GameplayInputGate.IsEnabled(true, false, false), Is.False,
                "Closing UI must not bypass online synchronization");
            Assert.That(GameplayInputGate.IsEnabled(false, true, false), Is.False);
            Assert.That(GameplayInputGate.IsEnabled(true, true, true), Is.False,
                "Platform pause remains an independent gate");
            Assert.That(GameplayInputGate.IsEnabled(true, true, false), Is.True);
        }

        [Test]
        public void PlayerInputReader_ReadyLossClearsMobileContinuousInput()
        {
            var inputObject = new GameObject("input-test");
            try
            {
                var input = inputObject.AddComponent<PlayerInputReader>();
                input.SetMobileMove(Vector2.right);
                input.SetMobilePrimaryHeld(true);
                input.SetMobileJumpHeld(true);
                input.SetSessionReady(false);

                Assert.That(input.GameplayEnabled, Is.False);
                Assert.That(input.MobilePrimaryHeld, Is.False);
                input.SetGameplayEnabled(true);
                Assert.That(input.GameplayEnabled, Is.False, "UI close cannot restore readiness");
            }
            finally { UnityEngine.Object.DestroyImmediate(inputObject); }
        }

        [Test]
        public void MobileLookGesture_TapEmitsActionWithoutPrimary()
        {
            var gesture = new MobileLookGesture();
            gesture.Begin(new Vector2(100f, 100f), 0f, 20f);
            MobileGestureResult result = gesture.End(new Vector2(104f, 103f), .12f);
            Assert.That(result.TapAction, Is.True);
            Assert.That(result.BeginPrimary || result.EndPrimary, Is.False);
            Assert.That(result.LookDelta, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void MobileLookGesture_StationaryHoldStartsAndReleasesPrimary()
        {
            var gesture = new MobileLookGesture();
            gesture.Begin(Vector2.zero, 0f, 20f);
            Assert.That(gesture.Tick(.2f).BeginPrimary, Is.False);
            Assert.That(gesture.Tick(.3f).BeginPrimary, Is.True);
            MobileGestureResult released = gesture.End(new Vector2(2f, 1f), .5f);
            Assert.That(released.EndPrimary, Is.True);
            Assert.That(released.TapAction, Is.False);
        }

        [Test]
        public void MobileLookGesture_SwipeAndDragAfterHoldNeverEmitTapAction()
        {
            var gesture = new MobileLookGesture();
            gesture.Begin(Vector2.zero, 0f, 20f);
            MobileGestureResult swipe = gesture.Move(new Vector2(30f, 0f));
            Assert.That(swipe.LookDelta, Is.EqualTo(new Vector2(30f, 0f)));
            Assert.That(gesture.Tick(.5f).BeginPrimary, Is.False);
            Assert.That(gesture.End(new Vector2(40f, 0f), .6f).TapAction, Is.False);

            gesture.Begin(Vector2.zero, 1f, 20f);
            Assert.That(gesture.Tick(1.3f).BeginPrimary, Is.True);
            MobileGestureResult draggedHold = gesture.Move(new Vector2(25f, 0f));
            Assert.That(draggedHold.EndPrimary, Is.True);
            Assert.That(draggedHold.LookDelta, Is.EqualTo(new Vector2(25f, 0f)));
            Assert.That(gesture.End(new Vector2(30f, 0f), 1.4f).TapAction, Is.False);
        }

        [Test]
        public void UiInputCoordinator_ComposesOverlappingWindowsAndLifeGate()
        {
            var inputObject = new GameObject("ui-input-test");
            try
            {
                var input = inputObject.AddComponent<PlayerInputReader>();
                var coordinator = inputObject.AddComponent<UiInputCoordinator>();
                coordinator.Initialize(input, () => false);
                coordinator.Acquire("inventory");
                coordinator.Acquire("settings");
                coordinator.Release("inventory");
                Assert.That(coordinator.IsHeld("settings"), Is.True);
                Assert.That(coordinator.IsHeld("inventory"), Is.False);
                Assert.That(input.GameplayEnabled, Is.False, "One remaining window must keep gameplay blocked");
                coordinator.Release("settings");
                Assert.That(coordinator.IsHeld("settings"), Is.False);
                Assert.That(input.GameplayEnabled, Is.True);
                input.SetLifeReady(false);
                Assert.That(input.GameplayEnabled, Is.False, "UI release must not bypass the death gate");
            }
            finally { UnityEngine.Object.DestroyImmediate(inputObject); }
        }

        [Test]
        public void PlatformGameplayLifecycle_ComposesBootstrapReadinessAndPause()
        {
            Assert.That(PlatformGameplayLifecycle.ShouldBeActive(true, false, false), Is.False);
            Assert.That(PlatformGameplayLifecycle.ShouldBeActive(true, true, false), Is.True);
            Assert.That(PlatformGameplayLifecycle.ShouldBeActive(true, true, true), Is.False);
            Assert.That(PlatformGameplayLifecycle.ShouldBeActive(false, true, false), Is.False);
        }

        [Test]
        public void ViewDistance_UsesConservativeClampAndAppliesToWorld()
        {
            Assert.That(ProductSettings.ClampViewDistance(-1), Is.EqualTo(ProductSettings.MinimumViewDistance));
            Assert.That(ProductSettings.ClampViewDistance(99), Is.EqualTo(ProductSettings.MaximumViewDistance));
            var worldObject = new GameObject("world-distance-test");
            try
            {
                var world = worldObject.AddComponent<World>();
                world.SetViewDistance(99);
                Assert.That(world.ViewDistanceInChunks, Is.EqualTo(ProductSettings.MaximumViewDistance));
                world.SetViewDistance(0);
                Assert.That(world.ViewDistanceInChunks, Is.EqualTo(ProductSettings.MinimumViewDistance));
            }
            finally { UnityEngine.Object.DestroyImmediate(worldObject); }
        }

        [Test]
        public void CombatPackets_RoundTripAttackAndConfirmedDamage()
        {
            byte[] attack = NetworkProtocol.CreateAttackEntity(7, 42);
            Assert.That(NetworkProtocol.TryReadHeader(attack, out BinaryPacketHeader header), Is.True);
            Assert.That(header.Opcode, Is.EqualTo(BinaryOpcode.AttackEntity));

            byte[] damage = new byte[NetworkProtocol.BinaryHeaderSize + 23];
            damage[0] = NetworkProtocol.BinaryMagic; damage[1] = NetworkProtocol.Version;
            damage[2] = (byte)BinaryOpcode.EntityDamaged;
            WriteUInt32(damage, NetworkProtocol.BinaryHeaderSize, 3);
            WriteUInt32(damage, NetworkProtocol.BinaryHeaderSize + 4, 42);
            damage[NetworkProtocol.BinaryHeaderSize + 8] = 2;
            damage[NetworkProtocol.BinaryHeaderSize + 9] = 18;
            Assert.That(NetworkProtocol.TryReadEntityDamaged(damage, out EntityDamagedPacket confirmed), Is.True);
            Assert.That((confirmed.AttackerId, confirmed.TargetId, confirmed.Damage, confirmed.RemainingHealth),
                Is.EqualTo((3u, 42u, (byte)2, (ushort)18)));

            byte[] respawn = new byte[NetworkProtocol.BinaryHeaderSize + 18];
            respawn[0] = NetworkProtocol.BinaryMagic; respawn[1] = NetworkProtocol.Version;
            respawn[2] = (byte)BinaryOpcode.EntityRespawned;
            WriteUInt32(respawn, NetworkProtocol.BinaryHeaderSize, 42);
            Buffer.BlockCopy(BitConverter.GetBytes(40f), 0, respawn, NetworkProtocol.BinaryHeaderSize + 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(70f), 0, respawn, NetworkProtocol.BinaryHeaderSize + 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(40f), 0, respawn, NetworkProtocol.BinaryHeaderSize + 12, 4);
            respawn[NetworkProtocol.BinaryHeaderSize + 16] = 20;
            Assert.That(NetworkProtocol.TryReadEntityRespawned(respawn, out EntityRespawnedPacket revived), Is.True);
            Assert.That((revived.EntityId, revived.Position, revived.Health), Is.EqualTo((42u, new Vector3(40, 70, 40), (ushort)20)));

            byte[] authoritativePosition = new byte[NetworkProtocol.BinaryHeaderSize + NetworkProtocol.AuthoritativePositionPayloadSize];
            authoritativePosition[0] = NetworkProtocol.BinaryMagic; authoritativePosition[1] = NetworkProtocol.Version;
            authoritativePosition[2] = (byte)BinaryOpcode.AuthoritativePosition;
            WriteUInt32(authoritativePosition, NetworkProtocol.BinaryHeaderSize, 42);
            Buffer.BlockCopy(BitConverter.GetBytes(801f), 0, authoritativePosition, NetworkProtocol.BinaryHeaderSize + 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(100f), 0, authoritativePosition, NetworkProtocol.BinaryHeaderSize + 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(799f), 0, authoritativePosition, NetworkProtocol.BinaryHeaderSize + 12, 4);
            Assert.That(NetworkProtocol.TryReadAuthoritativePosition(authoritativePosition, out AuthoritativePositionPacket correction), Is.True);
            Assert.That((correction.EntityId, correction.Position), Is.EqualTo((42u, new Vector3(801, 100, 799))));

            byte[] equipment = new byte[NetworkProtocol.BinaryHeaderSize + 14];
            equipment[0] = NetworkProtocol.BinaryMagic; equipment[1] = NetworkProtocol.Version;
            equipment[2] = (byte)BinaryOpcode.EntityEquipment;
            WriteUInt32(equipment, NetworkProtocol.BinaryHeaderSize, 42);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)605), 0, equipment, NetworkProtocol.BinaryHeaderSize + 4, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)606), 0, equipment, NetworkProtocol.BinaryHeaderSize + 6, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)607), 0, equipment, NetworkProtocol.BinaryHeaderSize + 8, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)608), 0, equipment, NetworkProtocol.BinaryHeaderSize + 10, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)504), 0, equipment, NetworkProtocol.BinaryHeaderSize + 12, 2);
            Assert.That(NetworkProtocol.TryReadEntityEquipment(equipment, out EntityEquipmentPacket equipped), Is.True);
            Assert.That(equipped.EntityId, Is.EqualTo(42u));
            Assert.That(equipped.ItemIds, Is.EqualTo(new ushort[] { 605, 606, 607, 608 }));
            Assert.That(equipped.HeldItemId, Is.EqualTo((ushort)504));

            byte[] health = new byte[NetworkProtocol.BinaryHeaderSize + 6];
            health[0] = NetworkProtocol.BinaryMagic; health[1] = NetworkProtocol.Version;
            health[2] = (byte)BinaryOpcode.EntityHealth;
            WriteUInt32(health, NetworkProtocol.BinaryHeaderSize, 42);
            health[NetworkProtocol.BinaryHeaderSize + 4] = 19;
            Assert.That(NetworkProtocol.TryReadEntityHealth(health, out EntityHealthPacket regenerated), Is.True);
            Assert.That((regenerated.EntityId, regenerated.Health), Is.EqualTo((42u, (ushort)19)));

            byte[] startEating = NetworkProtocol.CreateFoodUse(BinaryOpcode.StartEating, 8, 1701);
            Assert.That(NetworkProtocol.TryReadHeader(startEating, out BinaryPacketHeader eatingHeader), Is.True);
            Assert.That(eatingHeader.Opcode, Is.EqualTo(BinaryOpcode.StartEating));
            Assert.That(startEating.Length, Is.EqualTo(NetworkProtocol.BinaryHeaderSize + 2));

            byte[] saturation = new byte[NetworkProtocol.BinaryHeaderSize + 8];
            saturation[0] = NetworkProtocol.BinaryMagic; saturation[1] = NetworkProtocol.Version;
            saturation[2] = (byte)BinaryOpcode.SaturationState;
            Buffer.BlockCopy(BitConverter.GetBytes(7.5f), 0, saturation, NetworkProtocol.BinaryHeaderSize, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(20f), 0, saturation, NetworkProtocol.BinaryHeaderSize + 4, 4);
            Assert.That(NetworkProtocol.TryReadSaturationState(saturation, out SaturationStatePacket foodState), Is.True);
            Assert.That((foodState.Current, foodState.Maximum), Is.EqualTo((7.5f, 20f)));
        }

        [Test]
        public void ChunkSnapshotCodec_PreservesRequestGeneration()
        {
            byte[] packet = new byte[NetworkProtocol.BinaryHeaderSize + NetworkProtocol.ChunkSnapshotHeaderSize + 4];
            packet[0] = NetworkProtocol.BinaryMagic;
            packet[1] = NetworkProtocol.Version;
            packet[2] = (byte)BinaryOpcode.ChunkSnapshot;
            packet[3] = 1;
            WriteUInt32(packet, 16, 3);
            WriteUInt32(packet, 20, 77);
            WriteUInt32(packet, 24, 1);
            packet[28] = 0;
            packet[29] = 128;

            Assert.That(NetworkProtocol.TryReadChunkSnapshot(packet, out ChunkSnapshotPacket snapshot), Is.True);
            Assert.That(snapshot.Revision, Is.EqualTo(3));
            Assert.That(snapshot.Generation, Is.EqualTo(77));
            Assert.That(snapshot.Voxels.Length, Is.EqualTo(32768));
        }

        private static void WriteUInt32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
            data[offset + 2] = (byte)(value >> 16);
            data[offset + 3] = (byte)(value >> 24);
        }

        [Test]
        public void ChunkVoxelStorage_MapsBoundariesAndRejectsInvalidCoordinates()
        {
            var storage = new ChunkVoxelStorage(16, 128);
            storage.Set(15, 127, 15, 42);
            int flat = storage.ToFlatIndex(15, 127, 15);
            storage.FromFlatIndex(flat, out int x, out int y, out int z);

            Assert.That(storage.Get(x, y, z), Is.EqualTo(42));
            Assert.That((x, y, z), Is.EqualTo((15, 127, 15)));
            Assert.Throws<ArgumentOutOfRangeException>(() => storage.Set(16, 0, 0, 1));
            Assert.Throws<ArgumentException>(() => storage.Replace(new ushort[8, 128, 8]));
        }

        [TestCase(0, 0, 0, 0)]
        [TestCase(15, 15, 0, 0)]
        [TestCase(16, 16, 1, 1)]
        [TestCase(-1, -1, -1, -1)]
        [TestCase(-16, -17, -1, -2)]
        public void ChunkPosition_UsesFloorDivisionAcrossWorldBoundaries(
            int blockX, int blockZ, int expectedX, int expectedZ)
        {
            ChunkPosition chunk = ChunkPosition.FromBlock(new BlockPosition(blockX, 0, blockZ), 16);
            Assert.That(chunk, Is.EqualTo(new ChunkPosition(expectedX, expectedZ)));
        }

        [Test]
        public void ChunkRequestLedger_RejectsSnapshotFromPreviousLoadGeneration()
        {
            var ledger = new ChunkRequestLedger();
            var position = new ChunkPosition(4, 7);
            uint oldGeneration = ledger.Begin(position);
            ledger.End(position);
            uint currentGeneration = ledger.Begin(position);

            Assert.That(currentGeneration, Is.Not.EqualTo(oldGeneration));
            Assert.That(ledger.IsCurrent(position, oldGeneration), Is.False);
            Assert.That(ledger.IsCurrent(position, currentGeneration), Is.True);
        }

        [Test]
        public void BlockInteractionRules_ApplyToolSpeedOnlyToEfficientTool()
        {
            Assert.That(BlockInteractionRules.EffectiveMiningDelta(0.5f, 4f, false), Is.EqualTo(0.5f));
            Assert.That(BlockInteractionRules.EffectiveMiningDelta(0.5f, 4f, true), Is.EqualTo(2f));
            Assert.That(BlockInteractionRules.ProgressStage(2.5f, 5f, 10), Is.EqualTo(5));
        }

        [Test]
        public void BlockInteractionRules_ReachUsesBlockCenter()
        {
            var block = new BlockPosition(4, 2, 0);
            Assert.That(BlockInteractionRules.IsWithinReach(0.5f, 2.5f, 0.5f, block, 4f), Is.True);
            Assert.That(BlockInteractionRules.IsWithinReach(0.5f, 2.5f, 0.5f, block, 3.9f), Is.False);
        }

        [Test]
        public void BlockTargetingRules_ResolveSolidFaceAndPlantSide()
        {
            var target = new Vector3Int(10, 4, 10);
            Assert.That(BlockTargetingRules.ResolvePlacement(target, Vector3.zero, Vector3.up, false),
                Is.EqualTo(new Vector3Int(10, 5, 10)));
            Assert.That(BlockTargetingRules.ResolvePlacement(target,
                    new Vector3(10.99f, 4.5f, 10.5f), Vector3.up, true),
                Is.EqualTo(new Vector3Int(11, 4, 10)));
        }

        [Test]
        public void BlockBreakState_CompletesAndCancelsWhenTargetChanges()
        {
            var state = new BlockBreakState();
            var target = new BlockPosition(2, 3, 4);
            state.Begin(target, 7, 2f);

            Assert.That(state.Advance(1f, target, true, 10), Is.EqualTo(BlockBreakTickStatus.StageChanged));
            Assert.That(state.Stage, Is.EqualTo(5));
            Assert.That(state.Advance(1f, target, true, 10), Is.EqualTo(BlockBreakTickStatus.Completed));
            Assert.That(state.IsActive, Is.False);

            state.Begin(target, 7, 2f);
            Assert.That(state.Advance(0.1f, new BlockPosition(3, 3, 4), true, 10),
                Is.EqualTo(BlockBreakTickStatus.TargetLost));
            Assert.That(state.Stage, Is.EqualTo(-1));
        }

        [TestCase("Game.Domain", new string[0])]
        [TestCase("Game.World", new[] { "Game.Domain" })]
        [TestCase("Game.Sessions", new[] { "Game.Domain" })]
        [TestCase("Game.Networking", new[] { "Game.Domain", "Game.World" })]
        [TestCase("Game.Presentation", new string[0])]
        public void BoundaryAssembly_OnlyReferencesAllowedGameLayers(string assemblyName, string[] allowedGameReferences)
        {
            Assembly assembly = Assembly.Load(assemblyName);
            string[] gameReferences = assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name)
                .Where(name => name.StartsWith("Game.", StringComparison.Ordinal))
                .OrderBy(name => name)
                .ToArray();

            string[] forbiddenReferences = gameReferences
                .Except(allowedGameReferences)
                .ToArray();

            Assert.That(forbiddenReferences, Is.Empty,
                $"{assemblyName} has an invalid architectural dependency");
        }

        [Test]
        public void DomainAssembly_DoesNotReferenceUnity()
        {
            string[] unityReferences = Assembly.Load("Game.Domain")
                .GetReferencedAssemblies()
                .Select(reference => reference.Name)
                .Where(name => name.StartsWith("Unity", StringComparison.Ordinal))
                .ToArray();

            Assert.That(unityReferences, Is.Empty, "Game.Domain must remain engine-independent");
        }

        [Test]
        public void SharedLootTables_ResolveBlockDropsOnClient()
        {
            LootTableCatalog.Stack[] stoneDrops = LootTableCatalog.Resolve(2, new System.Random(1)).ToArray();
            LootTableCatalog.Stack[] grassDrops = LootTableCatalog.Resolve(3, new System.Random(1)).ToArray();
            LootTableCatalog.Stack[] glassDrops = LootTableCatalog.Resolve(11, new System.Random(1)).ToArray();
            LootTableCatalog.Stack[] chestDrops = LootTableCatalog.Resolve(17, new System.Random(1)).ToArray();

            Assert.That(ContentCatalog.Document.lootTables.Length, Is.EqualTo(48));
            Assert.That(stoneDrops.Length, Is.EqualTo(1));
            Assert.That((int)stoneDrops[0].Item, Is.EqualTo(8));
            Assert.That(stoneDrops[0].Count, Is.EqualTo(1));
            Assert.That(grassDrops.Select(value => ((int)value.Item, value.Count)), Is.EqualTo(new[] { (4, 1) }));
            Assert.That(glassDrops, Is.Empty);
            Assert.That(chestDrops.Select(value => ((int)value.Item, value.Count)), Is.EqualTo(new[] { (17, 1) }));
        }

        [Test]
        public void OfflineBlockDrops_UseSharedLootAndMiningLevelRules()
        {
            ItemRegistry.Initialize();
            var stone = new BlockType
            {
                BreakTime = 1.5f,
                RequiredTool = ToolCategory.Pickaxe,
                EffecientTool = ToolCategory.Pickaxe,
                RequiredMiningLevel = 1
            };
            var obsidian = new BlockType
            {
                BreakTime = 10f,
                RequiredTool = ToolCategory.Pickaxe,
                EffecientTool = ToolCategory.Pickaxe,
                RequiredMiningLevel = 3
            };
            var glass = new BlockType { BreakTime = .3f };

            LootTableCatalog.Stack[] stoneDrops = BlockBreakingBehaviours
                .ResolveDrops(stone, (Items)2, Items.WoodenPickaxe).ToArray();
            LootTableCatalog.Stack[] glassDrops = BlockBreakingBehaviours
                .ResolveDrops(glass, (Items)11, Items.WoodenPickaxe).ToArray();
            LootTableCatalog.Stack[] weakToolDrops = BlockBreakingBehaviours
                .ResolveDrops(obsidian, (Items)16, Items.WoodenPickaxe).ToArray();

            Assert.That(stoneDrops.Select(value => ((int)value.Item, value.Count)),
                Is.EqualTo(new[] { (8, 1) }), "Stone must drop cobblestone offline as it does online");
            Assert.That(glassDrops, Is.Empty, "Glass must not duplicate itself offline");
            Assert.That(weakToolDrops, Is.Empty, "A tool below the required mining level must not yield loot");
        }

        [Test]
        public void MiningContent_DefinesToolStatsAndBlockRequirement()
        {
            ItemContentDefinition woodenPickaxe = ContentCatalog.Document.items
                .First(item => item.id == (int)Items.WoodenPickaxe);
            BlockContentDefinition ironOre = ContentCatalog.Document.blocks
                .First(block => block.id == (int)Items.IronOre);

            Assert.That((woodenPickaxe.tool, woodenPickaxe.miningSpeed, woodenPickaxe.miningLevel),
                Is.EqualTo(("Pickaxe", 2f, 1)));
            Assert.That((ironOre.requiredTool, ironOre.effectiveTool, ironOre.requiredMiningLevel),
                Is.EqualTo(("Pickaxe", "Pickaxe", 2)));

            ItemRegistry.Initialize();
            ItemType registeredPickaxe = ItemRegistry.Types[Items.WoodenPickaxe];
            Assert.That(registeredPickaxe.Attributes[AttributeKeys.ToolCategory], Is.EqualTo(ToolCategory.Pickaxe));
            Assert.That(registeredPickaxe.Attributes[AttributeKeys.MiningSpeed], Is.EqualTo(2f));
            Assert.That(registeredPickaxe.Attributes[AttributeKeys.MiningLevel], Is.EqualTo(1));
        }

        [Test]
        public void ExpandedContent_DefinesResourcesDecorationsAndIronProgression()
        {
            int[] blockIds = { 12, 13, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28,
                29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49 };
            int[] itemIds = { 609, 610, 611, 612, 1802, 1803, 1804, 1805, 1806 };
            Assert.That(blockIds.All(id => ContentCatalog.Document.blocks.Any(block => block.id == id)), Is.True);
            Assert.That(itemIds.All(id => ContentCatalog.Document.items.Any(item => item.id == id)), Is.True);

            Assert.That(LootTableCatalog.Resolve(12, new System.Random(1)).Single().Item, Is.EqualTo((Items)1802));
            Assert.That(LootTableCatalog.Resolve(13, new System.Random(1)).Single().Item, Is.EqualTo(Items.IronOre));
            Assert.That(LootTableCatalog.Resolve(18, new System.Random(1)).Single().Item, Is.EqualTo(Items.GoldOre));
            Assert.That(LootTableCatalog.Resolve(19, new System.Random(1)).Single().Item, Is.EqualTo((Items)1805));
            Assert.That(LootTableCatalog.Resolve(40, new System.Random(1)), Is.Empty);

            ItemContentDefinition stonePickaxe = ContentCatalog.Document.items.Single(item => item.id == 1102);
            ItemContentDefinition ironPickaxe = ContentCatalog.Document.items.Single(item => item.id == 1103);
            ItemContentDefinition ironSword = ContentCatalog.Document.items.Single(item => item.id == 503);
            ItemContentDefinition stoneSword = ContentCatalog.Document.items.Single(item => item.id == 502);
            Assert.That(ironPickaxe.miningLevel, Is.GreaterThan(stonePickaxe.miningLevel));
            Assert.That(ironPickaxe.miningSpeed, Is.GreaterThan(stonePickaxe.miningSpeed));
            Assert.That(ironSword.attackDamage, Is.GreaterThan(stoneSword.attackDamage));

            ItemContentDefinition[] ironArmor = ContentCatalog.Document.items
                .Where(item => item.id >= 609 && item.id <= 612).OrderBy(item => item.id).ToArray();
            Assert.That(ironArmor.Select(item => item.armorSlot),
                Is.EqualTo(new[] { "Helmet", "Chestplate", "Leggings", "Boots" }));
            Assert.That(ironArmor.All(item => item.armorMaterial == "iron"), Is.True);

            string[] recipeKeys = { "minecraft:spruce_planks_from_log", "minecraft:birch_planks_from_log",
                "minecraft:dark_oak_planks_from_log", "minecraft:iron_pickaxe", "minecraft:iron_axe",
                "minecraft:iron_shovel", "minecraft:iron_sword", "minecraft:iron_helmet",
                "minecraft:iron_chestplate", "minecraft:iron_leggings", "minecraft:iron_boots" };
            Assert.That(recipeKeys.All(key => ContentCatalog.Document.recipes.Any(recipe => recipe.key == key)), Is.True);
        }

        [Test]
        public void ContentCatalog_AllTextureReferencesResolve()
        {
            foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
            {
                foreach (string texture in block.textures.Where(texture => texture != "air"))
                    Assert.That(GameContent.Load<Texture2D>("Content/Textures/Block/" + texture), Is.Not.Null,
                        $"Missing block texture {texture} for {block.key}");
                foreach (string overlay in block.overlays ?? Array.Empty<string>())
                    if (!string.IsNullOrEmpty(overlay))
                        Assert.That(GameContent.Load<Texture2D>("Content/Textures/Block/" + overlay), Is.Not.Null,
                            $"Missing block overlay {overlay} for {block.key}");
                foreach (string upper in block.upperTextures ?? Array.Empty<string>())
                    if (!string.IsNullOrEmpty(upper))
                        Assert.That(GameContent.Load<Texture2D>("Content/Textures/Block/" + upper), Is.Not.Null,
                            $"Missing upper block texture {upper} for {block.key}");
                if (!string.IsNullOrEmpty(block.icon))
                    Assert.That(GameContent.Load<Texture2D>("Content/Textures/Item/" + block.icon), Is.Not.Null,
                        $"Missing block item icon {block.icon} for {block.key}");
            }
            foreach (ItemContentDefinition item in ContentCatalog.Document.items)
                Assert.That(GameContent.Load<Texture2D>("Content/Textures/Item/" + item.icon), Is.Not.Null,
                    $"Missing item icon {item.icon} for {item.key}");
            foreach (string material in ContentCatalog.Document.items.Select(item => item.armorMaterial)
                         .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct())
                for (int layer = 1; layer <= 2; layer++)
                    Assert.That(GameContent.Load<Texture2D>($"Content/Textures/Armor/{material}_layer_{layer}"), Is.Not.Null,
                        $"Missing armor texture {material}_layer_{layer}");
        }

        [Test]
        public void PlantRendering_UsesPlantCategoryAndRoutesBlockTextures()
        {
            BlockContentDefinition[] plants = ContentCatalog.Document.blocks
                .Where(block => block.id >= 40 && block.id <= 46).ToArray();
            Assert.That(plants.Length, Is.EqualTo(7));
            Assert.That(plants.All(block => block.category == "Plant"), Is.True);

            var method = typeof(MinecraftItemGraphic).GetMethod("OptionalTextureKey",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.That(method, Is.Not.Null);
            Assert.That(method.Invoke(null, new object[] { "minecraft:block/poppy", "block/" }), Is.EqualTo("poppy"));
            Assert.That(method.Invoke(null, new object[] { "minecraft:block/poppy", "item/" }), Is.EqualTo(""));
        }

        [Test]
        public void WorldgenCatalog_LoadsByteSafeOreAndTreeDefinitions()
        {
            Assert.That(ContentCatalog.IsVoxelEncodableBlockId(255), Is.True);
            Assert.That(ContentCatalog.IsVoxelEncodableBlockId(256), Is.False);
            RuntimeBiome[] biomes = WorldgenBiomeCatalog.Biomes;
            Assert.That(biomes.Length, Is.GreaterThan(0));
            Assert.That(biomes.All(biome => (int)biome.TopBlock <= byte.MaxValue && (int)biome.UnderBlock <= byte.MaxValue && (int)biome.BaseBlock <= byte.MaxValue), Is.True);
            Assert.That(biomes.SelectMany(biome => biome.Lodes).Select(lode => lode.Block), Does.Contain(Items.CoalOre));
            Assert.That(biomes.SelectMany(biome => biome.Lodes).Select(lode => lode.Block), Does.Contain(Items.IronOre));
            Assert.That(biomes.SelectMany(biome => biome.Lodes).Select(lode => lode.Block), Does.Contain(Items.GoldOre));
            Assert.That(biomes.SelectMany(biome => biome.Lodes).Select(lode => lode.Block), Does.Contain(Items.DiamondOre));
            Assert.That(biomes.All(biome => biome.Lodes.Any(lode => lode.Block == Items.GoldOre)), Is.True,
                "Gold ore must generate in every regular biome");
            Assert.That(biomes.All(biome => biome.Lodes.Any(lode => lode.Block == Items.DiamondOre)), Is.True,
                "Diamond ore must generate in every regular biome");
            Assert.That(biomes.All(biome => biome.Lodes.Single(lode => lode.Block == Items.CoalOre).AttemptsPerChunk == 40), Is.True);
            Assert.That(biomes.All(biome => biome.Lodes.Single(lode => lode.Block == Items.IronOre).VeinLength == 6), Is.True);
            foreach (RuntimeLode lode in biomes.SelectMany(biome => biome.Lodes)
                         .Where(lode => lode.Block == Items.GoldOre || lode.Block == Items.DiamondOre))
            {
                Assert.That((lode.MinHeight, lode.MaxHeight), Is.EqualTo((1, 20)),
                    "Gold and diamond ore must generate only from Y=1 through Y=20");
                Assert.That(lode.AttemptsPerChunk, Is.GreaterThan(0));
                Assert.That(lode.VeinLength, Is.GreaterThan(1));
            }
            Assert.That(biomes.SelectMany(biome => biome.Lodes).All(lode => (int)lode.Block <= byte.MaxValue), Is.True,
                "Ore IDs must not truncate into unrelated voxel blocks");
            Assert.That(biomes.SelectMany(biome => biome.Lodes).All(lode => ContentCatalog.Document.blocks
                .Single(block => block.id == (int)lode.Block).key.EndsWith("_ore", StringComparison.Ordinal)), Is.True,
                "Lodes must never resolve to leaves or another non-ore block");
            Assert.That(biomes.SelectMany(biome => biome.Trees).All(tree =>
                (int)tree.TrunkBlock <= byte.MaxValue && (int)tree.LeavesBlock <= byte.MaxValue), Is.True);
        }

        [Test]
        public void WorldPregeneratorPath_CreatesDataOnlyChunkFromJsonBiomes()
        {
            GameObject gameObject = new GameObject("WorldgenJsonTest");
            World world = null;
            try
            {
                world = gameObject.AddComponent<World>();
                world.PrepareDataOnlyGeneration(12389);
                Chunk chunk = world.CreateDataOnlyChunk(4, 4);
                byte voxel = world.GenerateVoxel(new Vector3(64f, 8f, 64f), chunk);

                Assert.That(chunk, Is.Not.Null);
                Assert.That(ContentCatalog.Document.blocks.Any(block => block.id == voxel), Is.True,
                    "Generated voxel must be a byte-safe block from the content catalog");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
                if (World.Instance == world) World.Instance = null;
            }
        }

        [Test]
        public void UndergroundOres_AreDeterministicAndFormAdjacentBlocks()
        {
            RuntimeBiome biome = WorldgenBiomeCatalog.Biomes[0];
            ushort[,,] first = new ushort[16, 128, 16];
            ushort[,,] second = new ushort[16, 128, 16];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 128; y++)
            for (int z = 0; z < 16; z++)
                first[x, y, z] = second[x, y, z] = (ushort)Items.Stone;

            UndergroundGenerator.ApplyOres(first, 4, 4, 12389, (x, z) => biome);
            UndergroundGenerator.ApplyOres(second, 4, 4, 12389, (x, z) => biome);
            CollectionAssert.AreEqual(first.Cast<ushort>(), second.Cast<ushort>());

            int oreBlocks = 0;
            bool hasJoinedOre = false;
            for (int x = 0; x < 16; x++)
            for (int y = 1; y < 127; y++)
            for (int z = 0; z < 16; z++)
            {
                ushort block = first[x, y, z];
                if (block == (ushort)Items.Stone) continue;
                oreBlocks++;
                hasJoinedOre |= x < 15 && first[x + 1, y, z] == block;
                hasJoinedOre |= z < 15 && first[x, y, z + 1] == block;
                hasJoinedOre |= first[x, y + 1, z] == block;
            }
            Assert.That(oreBlocks, Is.GreaterThan(0));
            Assert.That(hasJoinedOre, Is.True, "Ore should form connected veins instead of isolated noise pixels");
        }

        [Test]
        public void UndergroundCaves_AreDeterministicAndRespectWorldBounds()
        {
            var terrain = new float[16, 16];
            for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                terrain[x, z] = 80f;

            bool foundCave = false;
            for (int seed = 1; seed <= 32 && !foundCave; seed++)
            {
                ushort[,,] first = new ushort[16, 128, 16];
                ushort[,,] second = new ushort[16, 128, 16];
                for (int x = 0; x < 16; x++)
                for (int y = 0; y < 128; y++)
                for (int z = 0; z < 16; z++)
                    first[x, y, z] = second[x, y, z] = (ushort)Items.Stone;

                UndergroundGenerator.ApplyCaves(first, terrain, 2, 2, seed);
                UndergroundGenerator.ApplyCaves(second, terrain, 2, 2, seed);
                CollectionAssert.AreEqual(first.Cast<ushort>(), second.Cast<ushort>());
                for (int x = 0; x < 16; x++)
                for (int y = 0; y < 128; y++)
                for (int z = 0; z < 16; z++)
                {
                    if (first[x, y, z] != (ushort)Items.Empty) continue;
                    foundCave = true;
                    Assert.That(y, Is.GreaterThanOrEqualTo(3));
                    Assert.That(y, Is.LessThanOrEqualTo(80));
                }
            }
            Assert.That(foundCave, Is.True, "Cave paths should carve traversable underground space");
        }

        [Test]
        public void UndergroundCaves_CrossChunkBorders()
        {
            ushort[,,] left = new ushort[16, 128, 16];
            ushort[,,] right = new ushort[16, 128, 16];
            var terrain = new float[16, 16];
            for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
            {
                terrain[x, z] = 70f;
                for (int y = 0; y < 128; y++)
                    left[x, y, z] = right[x, y, z] = (ushort)Items.Stone;
            }

            UndergroundGenerator.ApplyCaves(left, terrain, 2, 2, 1);
            UndergroundGenerator.ApplyCaves(right, terrain, 3, 2, 1);
            bool crossed = false;
            for (int y = 3; y <= 70; y++)
            for (int z = 0; z < 16; z++)
                crossed |= left[15, y, z] == (ushort)Items.Empty && right[0, y, z] == (ushort)Items.Empty;
            Assert.That(crossed, Is.True, "One cave should continue across the shared chunk border");
        }

        [Test]
        public void MiningRules_MatchSharedFixtures()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..",
                "server", "test", "fixtures", "mining-rules.json"));
            MiningFixtureDocument fixtures = JsonUtility.FromJson<MiningFixtureDocument>(File.ReadAllText(path));

            foreach (MiningFixture fixture in fixtures.cases)
            {
                Enum.TryParse(fixture.block.requiredTool, true, out ToolCategory requiredTool);
                Enum.TryParse(fixture.block.effectiveTool, true, out ToolCategory effectiveTool);
                Enum.TryParse(fixture.item.tool, true, out ToolCategory itemTool);
                MiningRuleResult actual = MiningRules.Resolve(
                    new MiningBlockDefinition(fixture.block.breakTime, requiredTool, effectiveTool,
                        fixture.block.requiredMiningLevel),
                    new MiningItemDefinition(itemTool, fixture.item.miningSpeed, fixture.item.miningLevel,
                        fixture.item.efficiencyLevel));

                Assert.That(actual.CanHarvestLoot, Is.EqualTo(fixture.expected.canHarvestLoot), fixture.name);
                Assert.That(actual.IsEffectiveTool, Is.EqualTo(fixture.expected.isEffectiveTool), fixture.name);
                if (fixture.expected.requiredBreakDuration < 0f)
                    Assert.That(float.IsPositiveInfinity(actual.RequiredBreakDuration), Is.True, fixture.name);
                else
                    Assert.That(actual.RequiredBreakDuration,
                        Is.EqualTo(fixture.expected.requiredBreakDuration).Within(0.0001f), fixture.name);
            }
        }

        [Test]
        public void MiningTiming_RejectsObviousInstantCompletion()
        {
            Assert.That(MiningRules.MinimumAcceptedDuration(4f), Is.EqualTo(2f));
            Assert.That(.01f, Is.LessThan(MiningRules.MinimumAcceptedDuration(4f)));
            Assert.That(MiningRules.MinimumAcceptedDuration(float.PositiveInfinity), Is.EqualTo(float.PositiveInfinity));
        }

        [Serializable] private sealed class MiningFixtureDocument { public MiningFixture[] cases; }
        [Serializable] private sealed class MiningFixture
        {
            public string name; public MiningFixtureBlock block; public MiningFixtureItem item; public MiningFixtureExpected expected;
        }
        [Serializable] private sealed class MiningFixtureBlock
        {
            public float breakTime; public string requiredTool; public string effectiveTool; public int requiredMiningLevel;
        }
        [Serializable] private sealed class MiningFixtureItem
        {
            public string tool; public float miningSpeed; public int miningLevel; public int efficiencyLevel;
        }
        [Serializable] private sealed class MiningFixtureExpected
        {
            public bool canHarvestLoot; public bool isEffectiveTool; public float requiredBreakDuration;
        }
    }
}
