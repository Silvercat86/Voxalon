import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { loadTutorialPack } from "./tutorial-pack";
import { createServer } from "node:http";
import { dirname, join } from "node:path";
import { WebSocket, WebSocketServer } from "ws";
import {
  BINARY_HEADER_SIZE,
  BinaryOpcode,
  JoinPayload,
  JsonEnvelope,
  PROTOCOL_VERSION,
  SERVER_CAPABILITIES,
  CLIENT_REQUIREMENTS,
  WelcomePayload,
  PlayerTransformData,
  BlockPositionData,
  createBlockChangedBatchPacket,
  createPlayerStateBatchPacket,
  createPlayerStatePacket,
  createPlayerDespawnPacket,
  createBinaryPacket,
  parseJsonEnvelope,
  readPlayerTransform,
  readBinaryHeader,
  readBlockPosition,
  readBlockChange,
  readChunkRequest,
  createChunkSnapshotPacket,
  encodeChunkVoxels,
  EncodedChunkVoxels,
  createContainerSlotChangedPacket,
  readSelectedHotbarSlot,
  readDropSelectedItem,
  readContainerMove,
  createPlayerInventorySnapshotPacket,
  createContainerSnapshotPacket,
  readAttackEntity,
  createEntityDamagedPacket,
  createEntityRespawnedPacket,
  createAuthoritativePositionPacket,
  createEntityEquipmentPacket,
  createEntityHealthPacket,
  readFoodUseItem,
  createSaturationStatePacket,
  createDropSpawnedPacket,
  createDropMotionBatchPacket,
  createDropDespawnedPacket,
  createDropPickedUpPacket,
  createDropChangeBatchPacket,
  type DropChange,
} from "./protocol";
import { WorldState } from "./world-state";
import { SpatialIndex } from "./spatial-index";
import { monitorEventLoopDelay } from "node:perf_hooks";
import { InventoryStore } from "./inventory-store";
import { INVENTORY_SLOT_COUNT, InventorySlotChange, InventorySlotData, PlayerInventory } from "./player-inventory";
import { blockIntersectsAnyPlayer, isNewerSequence } from "./block-action-rules";
import { resolveBlockLoot } from "./block-loot";
import { MovementTimeBudget } from "./movement-rules";
import { GuestCredentials, GuestIdentityStore } from "./guest-identity-store";
import { PlayerLifeState, PlayerStateStore } from "./player-state-store";
import { applyDeath } from "./death-service";
import { deathDropPolicy } from "./death-drop-policy";
import { applyRespawnIfEligible } from "./respawn-service";
import { canPerformLivingAction } from "./life-state-rules";
import { applyRegenerationIfEligible } from "./health-rules";
import { persistOwnershipHandoff } from "./ownership-handoff";
import { applyPersistentPlayer, capturePersistentPlayer, restorePersistentPlayer, savePersistentPlayer, schedulePersistentPlayer } from "./application/player-runtime-service";
import { canDamage, canModifyBlock, canPlaceClaim, isBlockProtectedAtSpawn, isInSafeZone, isInSpawnTraderZone, isWithinWorldBorder, worldPolicy } from "./anarchy-policy";
import { resolveRandomSurfaceDestination, validateExactSpawn } from "./spawn-validation";
import { loadTriggerZones, ZoneEntryTracker, type TriggerZone } from "./trigger-zones";
import { AutoMineSystem, containsAutoMineBlock, intersectsAutoMinePlayer, loadAutoMines,
  planAutoMineFill, formatAutoMineRemaining, type AutoMineDefinition } from "./auto-mine";
import { playerSpawn } from "./player-spawn";
import { ClaimStore, ClaimTier, claimRadius, claimsOverlap, REGION_CORE_MAX_HP } from "./claim-store";
import { calculateExplosion, calculateExplosionImpact, isRegionCoreHit, ExplosionWorld } from "./explosion-rules";
import { dynamiteTier, EXPLOSION_PROFILES } from "./dynamite-profile";
import { DynamiteEntity, DynamiteService } from "./dynamite-service";
import { doorState, pairedDoorPosition, toggledDoorState, validDoorPair } from "./door-rules";
import { defaultStarterItems, defaultTestLoadout } from "./starter-loadout";
import { isChatRateLimited, normalizeChatMessage } from "./chat-rules";
import { ModerationStore } from "./moderation-store";
import { readTransportPolicy } from "./transport-policy";
import { DropEntityStore } from "./drop-entity-store";
import { dropThrowFromPose } from "./drop-throw";
import { withinDropPickupBox } from "./drop-pickup";
import { performMeleeAttack } from "./application/combat-service";
import { calculateMeleeDamage, hasVoxelLineOfSight } from "./combat-rules";
import { enchantmentLevel } from "./enchantments";
import { performCraft } from "./application/crafting-service";
import { shopCatalog, shopListingsById, meteorShardTraderListing } from "./shop-catalog";
import { isMeteorScrap } from "./meteor-scrap";
import { isRegionCore, regionCoreTier, GOLD_BLOCK_ID, DIAMOND_BLOCK_ID, REGION_CORE_BLOCK_ID } from "./region-core-item";
import { createServerUiState, performServerUiAction, type ServerUiStatePayload } from "./application/server-ui-service";
import { diffServerUi } from "./application/server-ui-delta";
import { PrimitiveUiPackStore, compatiblePrimitiveUiPack, resolvePrimitiveUiAction } from "./application/primitive-ui-pack";
import type { PrimitiveUiPack } from "./application/server-ui-service";
import { regionUiPackForPlayer } from "./application/region-ui";
import { regionUiV2PackForPlayer, type RegionUiSessionState } from "./application/region-ui-v2";
import { chestUiPack, chestWindowId } from "./application/chest-ui";
import { furnaceUiPack, furnaceWindowId } from "./application/furnace-ui";
import { performRegionUiV2Action } from "./application/region-ui-v2-actions";
import { KnownPlayerStore } from "./application/known-player-store";
import { EventUiRegistry } from "./application/event-ui-registry";
import { WorldDisplayRegistry, type WorldDisplayChange } from "./world-displays";
import { OnlineAdSession } from "./application/online-ad-session";
import { issueRewardedAdOffer, loadRewardedAdCampaigns, redeemRewardedAdOffer,
  type RewardedAdOffers } from "./application/rewarded-ad-rewards";
import { localizeServerError } from "./application/error-localization";
import { WorldEventSystem } from "./application/world-event-system";
import { BlockActionDependencies, applyPreparedBreak, cancelBreaking, prepareBreaking, placeBlock, startBreaking } from "./application/block-service";
import { baseContentHash, blocksById, contentDocument, contentHash, fuelsByItem, furnaceRecipesByInput, itemsById, recipesByKey } from "./content-registry";
import { ChestBlockEntity, FurnaceBlockEntity } from "./block-entity-store";
import { FurnaceTickService } from "./furnace-service";
import { FurnaceOperationQueue } from "./furnace-operation-queue";
import { BlockContainerHandles } from "./block-container-handles";
import { verifySignedToken } from "./signed-token";
import { ServerTelemetry } from "./server-telemetry";
import { SessionInteractionAnalytics } from "./session-interaction-analytics";
import { MeteorParticipationAnalytics } from "./meteor-participation-analytics";
import { deathAnalyticsPayload } from "./death-analytics";
import { estimatedRaidLootValue, raidLootContext } from "./raid-loot-analytics";
import { ServerOperationalLogger } from "./server-logging";
import { ActionBudgetClass, ConnectionActionBudget } from "./connection-action-budget";
import { DurableItemJournal, type DurableItemTransaction } from "./durable-item-journal";
import { beginDurableMutation, completeDurableChest, completeDurableDeath, completeDurableFurnace, completeDurableFurnaceDestroy, finalizeDurableFurnace, completeDurablePickup, recoverAllDurableFurnaces, recoverDurableChestsForPlayer, recoverDurableItemsForPlayer, type DurableChestParticipant, type DurableChestPayload, type DurableDeathPayload, type DurableFurnaceDestroyParticipant, type DurableFurnaceDestroyPayload, type DurableFurnaceParticipant, type DurableFurnacePayload, type DurableItemParticipant, type DurablePickupPayload, type GlobalDurableFurnaceParticipant } from "./durable-item-recovery";
import { authenticateMonitoringRequest, isLoopbackAddress, parseMonitoringTokenHashes } from "./monitoring-auth";
import { FixedWindowRateLimiter } from "./fixed-window-rate-limiter";
import { CentralAnalyticsEmitter } from "./central-analytics-emitter";
import { CentralCommerceCatalog } from "./central-commerce-catalog";
import { CentralAccountClient, CentralGameServerAccountSnapshot } from "./central-account-client";
import { CentralAccountProjection } from "./central-account-projection";
import { MeteorEvent } from "./meteor-event";
import { hasEnchantmentGlint, itemComponentsEqual } from "./item-tags";

function positiveEnvironmentInteger(value: string | undefined, fallback: number): number {
  const parsed = Number.parseInt(value ?? "", 10);
  return Number.isSafeInteger(parsed) && parsed > 0 ? parsed : fallback;
}
const port = Number.parseInt(process.env.PORT ?? "3000", 10);
const transportPolicy = readTransportPolicy();
const identityIssuer = process.env.IDENTITY_ISSUER ?? "voxalon-identity";
const gameServerId = process.env.GAME_SERVER_ID ?? "voxalon-survival-1";
const clusterId = process.env.CLUSTER_ID ?? "local";
const analyticsLabel = (value: unknown, fallback = "unknown"): string =>
  typeof value === "string" && /^[a-zA-Z0-9._-]{1,96}$/.test(value) ? value : fallback;
const analyticsEmitter = new CentralAnalyticsEmitter({
  baseUrl: process.env.CONTROL_PLANE_URL,
  serviceToken: process.env.CONTROL_PLANE_GAME_SERVICE_TOKEN,
  outboxPath: process.env.CONTROL_PLANE_ANALYTICS_OUTBOX_PATH ?? "/app/data/central-analytics-outbox.json",
  localArchivePath: process.env.GAME_ANALYTICS_ARCHIVE_PATH ?? "data/game-analytics",
  maxEvents: positiveEnvironmentInteger(process.env.CONTROL_PLANE_ANALYTICS_OUTBOX_MAX_EVENTS, 10_000),
  flushIntervalMs: positiveEnvironmentInteger(process.env.CONTROL_PLANE_ANALYTICS_FLUSH_INTERVAL_MS, 5_000),
  requestTimeoutMs: positiveEnvironmentInteger(process.env.CONTROL_PLANE_REQUEST_TIMEOUT_MS, 2_000),
  onError: (event, fields) => operationalLog.error(event, new Error(event), fields),
});
const centralCommerceCatalog = new CentralCommerceCatalog({
  baseUrl: process.env.CONTROL_PLANE_URL,
  serviceToken: process.env.CONTROL_PLANE_GAME_SERVICE_TOKEN,
  provider: "yandex-games",
  refreshIntervalMs: positiveEnvironmentInteger(process.env.CONTROL_PLANE_COMMERCE_CATALOG_REFRESH_INTERVAL_MS, 60_000),
  requestTimeoutMs: positiveEnvironmentInteger(process.env.CONTROL_PLANE_REQUEST_TIMEOUT_MS, 2_000),
  onError: (event, fields) => operationalLog.error(event, new Error(event), fields),
});
const controlPlaneUrl = process.env.CONTROL_PLANE_URL;
const controlPlaneGameServiceToken = process.env.CONTROL_PLANE_GAME_SERVICE_TOKEN;
if (Boolean(controlPlaneUrl) !== Boolean(controlPlaneGameServiceToken))
  throw new Error("CONTROL_PLANE_URL and CONTROL_PLANE_GAME_SERVICE_TOKEN must be configured together");
const centralAccountProjection = new CentralAccountProjection(
  controlPlaneUrl && controlPlaneGameServiceToken
    ? new CentralAccountClient(controlPlaneUrl, controlPlaneGameServiceToken,
      positiveEnvironmentInteger(process.env.CONTROL_PLANE_REQUEST_TIMEOUT_MS, 2_000))
    : undefined,
  {
    cacheTtlMs: positiveEnvironmentInteger(process.env.CONTROL_PLANE_ACCOUNT_SNAPSHOT_CACHE_SECONDS, 30) * 1_000,
    onError: (event, fields) => operationalLog.error(event, new Error(event), fields),
  },
);
const sessionTicketRequired = process.env.SESSION_TICKET_REQUIRED === "1";
const identityPublicKeyPath = process.env.IDENTITY_PUBLIC_KEY_PATH;
if (sessionTicketRequired && !identityPublicKeyPath)
  throw new Error("IDENTITY_PUBLIC_KEY_PATH is required when SESSION_TICKET_REQUIRED=1");
const identityPublicKey = identityPublicKeyPath ? readFileSync(identityPublicKeyPath) : undefined;
const monitoringTokens = parseMonitoringTokenHashes(process.env.MONITORING_TOKEN_HASHES);
if (process.env.NODE_ENV === "production" && monitoringTokens.length === 0)
  throw new Error("MONITORING_TOKEN_HASHES is required in production");
const monitoringRequestsPerMinute = Number.parseInt(process.env.MONITORING_REQUESTS_PER_MINUTE ?? "60", 10);
const monitoringRateLimiter = new FixedWindowRateLimiter(monitoringRequestsPerMinute, 60_000, 10_000);
let acceptingPlayers = false;
let readinessFailure = false;
let readinessFailureReason: string | undefined;
const httpServer = createServer((request, response) => {
  const path = request.url?.split("?", 1)[0];
  if (request.method === "GET" && path === "/internal/readyz" && isLoopbackAddress(request.socket.remoteAddress)) {
    const ready = acceptingPlayers && !readinessFailure;
    response.writeHead(ready ? 200 : 503, { "content-type": "application/json", "cache-control": "no-store" });
    response.end(JSON.stringify({
      status: ready ? "ready" : readinessFailure ? "initialization_failed" : "initializing",
      ...(readinessFailureReason === undefined ? {} : { reason: readinessFailureReason }),
    }));
    return;
  }
  if (request.method === "GET" && path === "/world-zones") {
    response.writeHead(200, { "content-type": "application/json", "cache-control": "no-store" });
    response.end(JSON.stringify({
      version: 3,
      shape: "square",
      centerX: worldPolicy.spawnX, centerZ: worldPolicy.spawnZ,
      playerSpawnX: playerSpawn.x, playerSpawnY: playerSpawn.y, playerSpawnZ: playerSpawn.z,
      safeRadius: worldPolicy.safeRadius,
      blockProtectionRadius: worldPolicy.blockProtectionRadius ?? worldPolicy.safeRadius,
    }));
    return;
  }
  const isMonitoringEndpoint = path === "/healthz" || path === "/readyz" || path === "/versionz";
  if (request.method === "GET" && isMonitoringEndpoint) {
    const remoteAddress = request.socket.remoteAddress;
    const rateLimit = monitoringRateLimiter.consume(remoteAddress ?? "unknown");
    if (!rateLimit.allowed) {
      response.writeHead(429, {
        "content-type": "application/json", "cache-control": "no-store",
        "retry-after": String(rateLimit.retryAfterSeconds),
      });
      response.end(JSON.stringify({ error: "rate_limited" }));
      return;
    }
    const principal = authenticateMonitoringRequest(request.headers.authorization, monitoringTokens);
    if (principal === undefined) {
      response.writeHead(401, {
        "content-type": "application/json", "cache-control": "no-store",
        "www-authenticate": "Bearer realm=\"voxalon-monitoring\"",
      });
      response.end(JSON.stringify({ error: "unauthorized" }));
      return;
    }
  }
  if (request.method === "GET" && path === "/healthz") {
    response.writeHead(200, { "content-type": "application/json", "cache-control": "no-store" });
    response.end(JSON.stringify({ status: "alive", ready: acceptingPlayers && !readinessFailure }));
    return;
  }
  if (request.method === "GET" && path === "/readyz") {
    const ready = acceptingPlayers && !readinessFailure;
    response.writeHead(ready ? 200 : 503, { "content-type": "application/json", "cache-control": "no-store" });
    response.end(JSON.stringify({
      status: ready ? "ready" : readinessFailure ? "initialization_failed" : "initializing",
      ...(readinessFailureReason === undefined ? {} : { reason: readinessFailureReason }),
    }));
    return;
  }
  if (request.method === "GET" && path === "/versionz") {
    const ready = acceptingPlayers && !readinessFailure;
    response.writeHead(ready ? 200 : 503, { "content-type": "application/json", "cache-control": "no-store" });
    response.end(JSON.stringify({
      status: ready ? "ready" : "not_ready",
      service: "voxalon-game-server",
      serverId: gameServerId,
      clusterId,
      build: {
        commit: process.env.BUILD_COMMIT ?? "unknown",
        builtAt: process.env.BUILD_TIME ?? "unknown",
      },
      protocolVersion: PROTOCOL_VERSION,
      content: {
        id: contentDocument.id,
        version: contentDocument.version,
        sha256: contentHash,
      },
      world: {
        id: process.env.WORLD_ID ?? "unknown",
        sha256: process.env.WORLD_PACKAGE_SHA256 ?? "unknown",
      },
    }));
    return;
  }
  response.writeHead(404, { "content-type": "application/json", "cache-control": "no-store" });
  response.end(JSON.stringify({ error: "not_found" }));
});
const server = new WebSocketServer({
  server: httpServer,
  maxPayload: transportPolicy.maximumMessageBytes,
});
let nextEntityId = 1;
const verboseGameplayLogs = process.env.LOAD_TEST_MODE !== "1";

interface ClientSession {
  entityId: number;
  sessionId: string;
  interactionAnalytics: SessionInteractionAnalytics;
  meteorAnalytics: MeteorParticipationAnalytics;
  playerId?: string;
  nickname?: string;
  joined: boolean;
  gameplayReady?: boolean;
  supportsEquipmentGlint?: boolean;
  supportsDropMotion?: boolean;
  supportsDropChangeBatch?: boolean;
  supportsOnlineAds?: boolean;
  supportsWorldDisplays?: boolean;
  supportsPrimitiveUi?: boolean;
  supportsPrimitiveUiV2?: boolean;
  supportsPrimitiveUiV3?: boolean;
  supportsPrimitiveUiV4?: boolean;
  supportsPrimitiveUiV5?: boolean;
  supportsPrimitiveUiV6?: boolean;
  supportsPrimitiveUiV7?: boolean;
  supportsPrimitiveUiV8?: boolean;
  supportsPrimitiveHudV1?: boolean;
  supportsUiPatch?: boolean;
  lastSentUiState?: ServerUiStatePayload;
  selectedShopItemKey?: string;
  selectedSellItemKey?: string;
  regionUi: RegionUiSessionState;
  onlineAds: OnlineAdSession;
  rewardedAdOffers?: RewardedAdOffers;
  rewardStateBusy?: boolean;
  adProtectionActive?: boolean;
  handoffFrozen?: boolean;
  activeChunks: Map<string, number>;
  displayReadyChunks: Map<string, number>;
  visibleEntities: Set<number>;
  visibleDrops: Set<number>;
  sentTransformVersions: Map<number, number>;
  lastAcceptedTransform?: PlayerTransformData;
  lastAcceptedTransformAt?: number;
  movementBudget?: MovementTimeBudget;
  zoneEntries: ZoneEntryTracker;
  pendingTeleport?: { x: number; y: number; z: number; until: number };
  transformVersion: number;
  urgentTransformVersion: number;
  inventory: PlayerInventory;
  activeBreak?: {
    position: BlockPositionData;
    startedAt: number;
    expectedVoxel: number;
    requiredDurationAtStart: number;
  };
  lastBreakStartAt: number;
  lastPlaceAt: number;
  lastBlockActionSequence?: number;
  lastAttackAt: number;
  lastCraftAt: number;
  lastShopAt: number;
  lastChatAt: number;
  lastDynamiteAt: number;
  lastDamagedAt: number;
  lastRegeneratedAt: number;
  health: number;
  saturation: number;
  coins: number;
  rubies: number;
  uiRevision: number;
  lastPrimitiveUiActionAt?: number;
  accountSnapshot?: CentralGameServerAccountSnapshot;
  centralAccountEligible?: boolean;
  lastAccountRefreshAt?: number;
  activeFoodUse?: { itemId: number; slot: number; startedAt: number };
  lifeState: PlayerLifeState;
  respawnAt?: number;
  equipment: InventorySlotData[];
  equipmentRevision: number;
  openContainers: Map<number, { position: BlockPositionData; kind: number }>;
  actionBudget: ConnectionActionBudget;
  actionBudgetStrikes: number;
  analyticsJoinRecorded?: boolean;
  analyticsLeaveRecorded?: boolean;
  meteorBuyerItemVisible?: boolean;
}

const sessions = new Map<WebSocket, ClientSession>();
const triggerZones = loadTriggerZones(process.env.WORLD_ZONES_PATH ??
  join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "world-zones.json"));
console.log(`Loaded ${triggerZones.length} trigger zones: ${triggerZones.map(zone => zone.id).join(", ")}`);
const worldDisplays = WorldDisplayRegistry.fromFile(
  process.env.WORLD_DISPLAYS_PATH ?? join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "world-displays.json"),
  (change: WorldDisplayChange) => {
    const key = chunkKey(change.chunkX, change.chunkZ);
    for (const [client, session] of sessions) {
      if (!session.joined || !session.supportsWorldDisplays || client.readyState !== WebSocket.OPEN) continue;
      const generation = session.displayReadyChunks.get(key);
      if (generation === undefined) continue;
      if (change.kind === "upsert")
        sendJson(client, "world_display_upsert", { chunkX: change.chunkX, chunkZ: change.chunkZ,
          generation, display: change.display });
      else sendJson(client, "world_display_remove", { chunkX: change.chunkX, chunkZ: change.chunkZ,
        generation, id: change.id, revision: change.revision });
    }
  },
);
const playerNoticeTimes = new WeakMap<WebSocket, Map<string, number>>();
const sessionSockets = new Map<ClientSession, WebSocket>();
const furnaceViewers = new Map<number, Set<WebSocket>>();
const activePlayerSessions = new Map<string, { socket: WebSocket; session: ClientSession }>();
const joiningPlayerSessions = new Map<string, { socket: WebSocket; session: ClientSession }>();
function recordAnalyticsLeave(session: ClientSession): void {
  if (session.playerId === undefined || !session.analyticsJoinRecorded || session.analyticsLeaveRecorded) return;
  session.analyticsLeaveRecorded = true;
  analyticsEmitter.record("session_leave", session.playerId, session.sessionId);
}
const worldState = new WorldState(process.env.WORLD_PATH ?? "data/world.json");
let startupWorldError = worldState.startupError;
if (startupWorldError === undefined && process.env.SURVIVAL_WORLD_REQUIRED !== "0") {
  try {
    const spawnSearchPolicy = { ...worldPolicy, spawnX: playerSpawn.x, spawnZ: playerSpawn.z };
    validateExactSpawn(worldState, { ...spawnSearchPolicy, spawnY: playerSpawn.y }, blockId => {
      const block = blocksById.get(blockId);
      return block?.category === "Solid" && !block.key.endsWith("_leaves");
    });
    console.log(`Validated exact spawn ${playerSpawn.x},${playerSpawn.y},${playerSpawn.z}`);
  } catch (error) {
    startupWorldError = error instanceof Error ? error : new Error(String(error));
    console.error(`Spawn validation failed; startup is blocked: ${startupWorldError.message}`);
  }
}
if (startupWorldError !== undefined) {
  readinessFailure = true;
  readinessFailureReason = startupWorldError.message;
}
const claimStore = new ClaimStore(process.env.CLAIM_PATH ?? join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "claims.json"));
const autoMineSystem = new AutoMineSystem(
  loadAutoMines(process.env.AUTO_MINES_PATH ?? join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "auto-mines.json")),
  process.env.AUTO_MINES_STATE_PATH ?? join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "auto-mines-state.json"),
);
for (const mine of autoMineSystem.mines) {
  const b = mine.bounds;
  if (!isWithinWorldBorder({ x: b.minX, y: b.bottomY, z: b.minZ }) ||
      !isWithinWorldBorder({ x: b.maxX, y: b.bottomY + b.height - 1, z: b.maxZ }))
    throw new Error(`Auto mine ${mine.id} is outside the world border`);
  for (const part of mine.composition) {
    const block = blocksById.get(part.blockId);
    if (block?.category !== "Solid" || block.interaction !== undefined || block.placement !== undefined)
      throw new Error(`Auto mine ${mine.id} has an unsupported block ${part.blockId}`);
  }
}
console.log(`Loaded ${autoMineSystem.mines.length} auto mines: ${autoMineSystem.mines.map(mine => mine.id).join(", ")}`);
function updateAutoMineDisplays(now: number): void {
  for (const mine of autoMineSystem.mines) {
    const nextAt = autoMineSystem.nextRefreshAt(mine.id);
    const display = worldDisplays.get(mine.id);
    if (nextAt === undefined || display === undefined) continue;
    const remaining = formatAutoMineRemaining(nextAt, now);
    const timer = display.texts.find(text => text.role === "auto_mine_timer");
    if (timer === undefined || timer.text === remaining) continue;
    const { chunkX: _chunkX, chunkZ: _chunkZ, revision: _revision, ...definition } = display;
    worldDisplays.upsert({ ...definition, texts: display.texts.map(text =>
      text.role === "auto_mine_timer" ? { ...text, text: remaining } : text) });
  }
}
const eventUi = new EventUiRegistry(snapshot => {
  for (const [client, session] of sessions)
    if (session.joined && !session.supportsPrimitiveHudV1 && client.readyState === WebSocket.OPEN)
      sendJson(client, "event_ui_state", snapshot);
});
function showMeteorUi(payload: Record<string, unknown>): void {
  eventUi.upsert({ id: `meteor:${String(payload.eventId)}`, kind: "meteor", title: "Метеор",
    template: "event_card_v1", zone: "top_center_events", width: 560, height: 128,
    background: "button_pressed", backgroundTint: "#FFFFFFFF", primitives: [
      { kind: "title", x: 24, y: 14, width: 128, height: 48, fontSize: 28, minFontSize: 28,
        bold: true, italic: false, underline: false, color: "#FFFFFFFF", align: "left",
        characterSpacing: 0, lineSpacing: 0, autoSize: false, wrap: false },
      { kind: "timer", x: 160, y: 14, width: 140, height: 48, fontSize: 28, minFontSize: 28,
        bold: true, italic: false, underline: false, color: "#FFFFFFFF", align: "left",
        characterSpacing: 0, lineSpacing: 0, autoSize: false, wrap: false },
      { kind: "status", x: 24, y: 67, width: 410, height: 44, fontSize: 28, minFontSize: 22,
        bold: false, italic: false, underline: false, color: "#FFFFFFFF", align: "left",
        characterSpacing: 0, lineSpacing: 0, autoSize: true, wrap: true },
      { kind: "compass", x: 476, y: 19, width: 44, height: 44, color: "#FFFFFFFF" },
      { kind: "distance", x: 443, y: 79, width: 110, height: 30, fontSize: 26, minFontSize: 20,
        bold: true, italic: false, underline: false, color: "#FFFFFFFF", align: "center",
        characterSpacing: 0, lineSpacing: 0, autoSize: true, wrap: false },
    ],
    titleI18n: { ru: "Метеор", en: "Meteor" },
    description: "Ценный лут в сундуках",
    descriptionI18n: { ru: "Ценный лут в сундуках", en: "Valuable loot in chests" }, hasLocation: true,
    x: Number(payload.x), y: Number(payload.y), z: Number(payload.z),
    hasTarget: true, targetX: Number(payload.x), targetY: Number(payload.y), targetZ: Number(payload.z),
    hasDeadline: true, endsAt: Number(payload.endsAt), order: 0 });
}
const meteorEnabled = process.env.METEOR_ENABLED === "1" ||
  (process.env.METEOR_ENABLED !== "0" && process.env.SURVIVAL_WORLD_REQUIRED !== "0" && process.env.LOAD_TEST_MODE !== "1");
const fixedMeteorX = process.env.METEOR_FIXED_X?.trim() || undefined;
const fixedMeteorZ = process.env.METEOR_FIXED_Z?.trim() || undefined;
const meteorRingMin = process.env.METEOR_SPAWN_RING_MIN?.trim() || undefined;
const meteorRingMax = process.env.METEOR_SPAWN_RING_MAX?.trim() || undefined;
if ((fixedMeteorX === undefined) !== (fixedMeteorZ === undefined))
  throw new Error("METEOR_FIXED_X and METEOR_FIXED_Z must be configured together");
if ((meteorRingMin === undefined) !== (meteorRingMax === undefined))
  throw new Error("METEOR_SPAWN_RING_MIN and METEOR_SPAWN_RING_MAX must be configured together");
const meteorEvent: MeteorEvent | undefined = meteorEnabled ? new MeteorEvent(
  process.env.METEOR_STATE_PATH ?? join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "meteor-event.json"),
  worldState, claimStore, (position, voxel) => queueBlockChanged(position, voxel),
  (type, payload) => {
    if (type === "meteor_spawn_skipped") {
      operationalLog.warn("meteor_spawn_skipped", payload);
      return;
    }
    if (type === "meteor_ended") {
      const chests = payload.chests as BlockPositionData[];
      for (const position of chests) {
        const containerId = blockContainerId(position);
        for (const [client, session] of sessions) {
          if (!session.openContainers.delete(containerId) || client.readyState !== WebSocket.OPEN) continue;
          sendJson(client, "container_closed", { containerKind: 3, containerId });
          pushChestUiUpdate(client, session);
        }
      }
    }
    if (type === "meteor_state") showMeteorUi(payload);
    if (type === "meteor_ended") {
      eventUi.remove(`meteor:${String(payload.eventId)}`);
    }
    for (const [client, session] of sessions) {
      if (!session.joined || client.readyState !== WebSocket.OPEN) continue;
      if (session.playerId !== undefined && type === "meteor_state") {
        const exposure = session.meteorAnalytics.expose(String(payload.eventId),
          [...sessions.values()].filter(value => value.joined).length);
        if (exposure) analyticsEmitter.record("meteor_exposed", session.playerId, session.sessionId, exposure);
      }
      if (session.playerId !== undefined && type === "meteor_ended")
        analyticsEmitter.record("meteor_ended", session.playerId, session.sessionId,
          { meteor_event_id: String(payload.eventId) });
      if (session.supportsPrimitiveHudV1 && (type === "meteor_state" || type === "meteor_ended")) {
        session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
        sendUiUpdate(client, session);
      }
    }
    audit(type === "meteor_state" ? "meteor_started" : type, { eventId: payload.eventId, x: payload.x, z: payload.z });
  }, {
    intervalMs: positiveEnvironmentInteger(process.env.METEOR_INTERVAL_MS, 120_000),
    durationMs: positiveEnvironmentInteger(process.env.METEOR_DURATION_MS, 480_000),
    firstDelayMs: positiveEnvironmentInteger(process.env.METEOR_FIRST_DELAY_MS, 600_000),
    fixedSite: fixedMeteorX === undefined ? undefined : { x: Number(fixedMeteorX), z: Number(fixedMeteorZ) },
    spawnRing: meteorRingMin === undefined ? undefined :
      { minDistance: Number(meteorRingMin), maxDistance: Number(meteorRingMax) },
    beforeEnd: async () => {
      await furnaceOperations.drain();
      return durableItemJournal.all("chest").every(transaction => !meteorEvent?.ownsChest((transaction.payload as DurableChestPayload).position));
    },
  }) : undefined;
const worldEvents = new WorldEventSystem((id, error) =>
  operationalLog.error("world_event_tick_failed", error, { eventType: id }));
if (meteorEvent !== undefined)
  worldEvents.register({ id: "meteor", recover: () => meteorEvent.recover(),
    tick: now => meteorEvent.tick(now) });
const dynamiteService = new DynamiteService();
const raidCooldownMs = positiveEnvironmentInteger(process.env.REGION_ANTI_RAID_MS, 3_600_000);
const regionBreachMs = positiveEnvironmentInteger(process.env.REGION_BREACH_MS, 300_000);
const regionCoreDamage = positiveEnvironmentInteger(process.env.REGION_CORE_TNT_DAMAGE, 25);
const regionCoreRecoveryMs = positiveEnvironmentInteger(process.env.REGION_CORE_RECOVERY_MS, 600_000);
// The placed block has no item NBT, so persisted claims identify their tier by core block ID.
const claimCoreTier = (blockId: number): ClaimTier | undefined =>
  blockId === GOLD_BLOCK_ID ? "gold" : blockId === DIAMOND_BLOCK_ID ? "diamond" : blockId === REGION_CORE_BLOCK_ID ? "netherite" : undefined;
if (startupWorldError === undefined) {
  for (const claim of claimStore.all()) {
    const expectedBlockId = claim.tier === "gold" ? GOLD_BLOCK_ID : claim.tier === "diamond" ? DIAMOND_BLOCK_ID : REGION_CORE_BLOCK_ID;
    if (((worldState.getResolvedVoxel(claim.center) ?? 0) & 0xff) !== expectedBlockId)
      claimStore.remove(claim.ownerId, claim.center);
  }
}
const dropStore = new DropEntityStore(process.env.DROP_PATH ?? "data/drops.json");
const guestIdentityStore = new GuestIdentityStore(process.env.GUEST_IDENTITY_PATH ?? "data/guest-identities.json");
const guestIdentityStoreReady = guestIdentityStore.load();
const moderationStore = new ModerationStore();
const adminPlayerIds = new Set((process.env.ADMIN_PLAYER_IDS ?? "").split(",").filter(Boolean));
const chatHistory: Array<{ playerId: string; nickname?: string; entityId: number; text: string; sentAt: number }> = [];
const telemetry = new ServerTelemetry();
const operationalLog = new ServerOperationalLogger();
const rewardedAdCampaigns = loadRewardedAdCampaigns(
  process.env.REWARDED_AD_CATALOG_PATH ?? join(process.cwd(), "content/RewardedAds/catalog.json"));
const primitiveUiPack = new PrimitiveUiPackStore(
  process.env.SERVER_UI_PACK_PATH ?? join(process.cwd(), "content/ServerUi/pack.json"),
  error => operationalLog.warn("primitive_ui_pack_reload_failed", { message: error.message }),
);
const knownPlayers = new KnownPlayerStore(process.env.KNOWN_PLAYERS_PATH ??
  join(dirname(process.env.WORLD_PATH ?? "data/world.json"), "known-players.json"));
let knownPlayersChanged = false;
const furnaceTicks = new FurnaceTickService();
const furnaceOperations = new FurnaceOperationQueue();
const blockContainerHandles = new BlockContainerHandles();
const quarantinedFurnaces = new Map<string, string>();
// Explicit test-only fault seam. It is intentionally opt-in and lives around
// the real durable participant, so integration tests exercise handlers,
// journal and stores instead of mocking the operation queue.
let injectedFurnacePersistenceFailures = Math.max(0, Number.parseInt(process.env.FURNACE_TEST_PERSIST_FAILS ?? "0", 10) || 0);
const injectedFurnacePersistenceDelayMs = Math.max(0, Number.parseInt(process.env.FURNACE_TEST_PERSIST_DELAY_MS ?? "0", 10) || 0);
let injectedStartupFurnaceRecoveryFailures = Math.max(0, Number.parseInt(process.env.FURNACE_TEST_STARTUP_RECOVERY_FAILS ?? "0", 10) || 0);
function furnaceKey(position: BlockPositionData): string { return `${position.x}:${position.y}:${position.z}`; }
function quarantineFurnace(position: BlockPositionData, reason: string): void {
  const key = furnaceKey(position);
  if (quarantinedFurnaces.has(key)) return;
  quarantinedFurnaces.set(key, reason);
  const furnace = worldState.blockEntities.getFurnace(position);
  if (furnace !== undefined) furnaceTicks.deactivate(furnace);
  furnaceProgressPersistedAt.delete(key);
  const containerId = blockContainerId(position);
  // Fail closed means existing users lose the container immediately. Leaving a
  // stale window alive would invite retries against an unresolved durability
  // intent and retain socket references in furnaceViewers.
  for (const [client, session] of sessions) {
    const open = session.openContainers.get(containerId);
    if (open?.kind !== 4) continue;
    session.openContainers.delete(containerId);
    unsubscribeFurnaceViewer(client, containerId);
    if (client.readyState === WebSocket.OPEN) {
      sendJson(client, "container_closed", { containerKind: 4, containerId, reason: "persistence_failed" });
      pushFurnaceUiUpdate(client, session);
    }
  }
  telemetry.recordFurnaceQuarantined();
  operationalLog.error("furnace_quarantined", new Error(reason), { position });
}
function isFurnaceQuarantined(position: BlockPositionData): boolean { return quarantinedFurnaces.has(furnaceKey(position)); }

function audit(event: string, fields: Record<string, unknown> = {}): void {
  operationalLog.info(event, fields);
}

function requireLivingAction(socket: WebSocket, session: ClientSession, opcode?: BinaryOpcode, requestId?: number): boolean {
  if (canPerformLivingAction(session.lifeState)) return true;
  sendJson(socket, "error", { code: "invalid_state", message: "Player is waiting to respawn", ...(opcode === undefined ? {} : { opcode }) }, requestId);
  return false;
}

function captureSessionMutationCheckpoint(session: ClientSession) {
  return {
    state: capturePersistentPlayer(session),
    activeBreak: session.activeBreak === undefined ? undefined : {
      position: { ...session.activeBreak.position }, startedAt: session.activeBreak.startedAt,
      expectedVoxel: session.activeBreak.expectedVoxel,
      requiredDurationAtStart: session.activeBreak.requiredDurationAtStart,
    },
    openContainers: new Map([...session.openContainers].map(([id, value]) => [id, { kind: value.kind, position: { ...value.position } }])),
  };
}

function restoreSessionMutationCheckpoint(session: ClientSession,
    checkpoint: ReturnType<typeof captureSessionMutationCheckpoint>): void {
  applyPersistentPlayer(session, checkpoint.state);
  session.activeBreak = checkpoint.activeBreak;
  session.openContainers = checkpoint.openContainers;
}

function broadcastDropSpawned(drop: { id: number; itemId: number; count: number; x: number; y: number; z: number;
    vx?: number; vy?: number; vz?: number; resting?: boolean }): void {
  let motionPacket: Buffer | undefined;
  let legacyPacket: Buffer | undefined;
  playerSpatialIndex.forEachWithinRadius(drop.x, drop.z, dropVisibilityRadius, recipient => {
    const client = sessionSockets.get(recipient);
    if (!recipient.joined || recipient.lastAcceptedTransform === undefined || client?.readyState !== WebSocket.OPEN)
      return;
    const dx = recipient.lastAcceptedTransform.x - drop.x, dz = recipient.lastAcceptedTransform.z - drop.z;
    if (dx * dx + dz * dz > dropVisibilityRadius * dropVisibilityRadius) return;
    if (recipient.supportsDropChangeBatch) {
      queueDropChange(recipient, { kind: "spawn", drop });
      recipient.visibleDrops.add(drop.id);
      return;
    }
    const packet = recipient.supportsDropMotion
      ? motionPacket ??= createDropSpawnedPacket(++serverSequence, drop, true)
      : legacyPacket ??= createDropSpawnedPacket(++serverSequence, drop, false);
    client.send(packet, { binary: true });
    recipient.visibleDrops.add(drop.id);
  });
}
function broadcastDropRemoved(id: number): void {
  const packet = createDropDespawnedPacket(++serverSequence, id);
  for (const [client, recipient] of sessions)
    if (recipient.visibleDrops.delete(id) && recipient.joined && client.readyState === WebSocket.OPEN) {
      if (recipient.supportsDropChangeBatch) queueDropChange(recipient, { kind: "remove", id });
      else client.send(packet, { binary: true });
    }
}
function broadcastDropPickedUp(id: number, pickerEntityId: number,
    position: { x: number; y: number; z: number }): void {
  const packet = createDropPickedUpPacket(++serverSequence, pickerEntityId, position);
  for (const [client, recipient] of sessions)
    if (recipient.joined && client.readyState === WebSocket.OPEN &&
        (recipient.entityId === pickerEntityId || recipient.visibleDrops.has(id)))
      client.send(packet, { binary: true });
}
const pendingDropChanges = new Map<ClientSession, Map<number, DropChange>>();
function queueDropChange(recipient: ClientSession, change: DropChange): void {
  let changes = pendingDropChanges.get(recipient);
  if (changes === undefined) pendingDropChanges.set(recipient, changes = new Map());
  const id = change.kind === "spawn" ? change.drop.id : change.id;
  // The final state of one ID is sufficient for a recipient within this tick.
  changes.set(id, change);
}
function flushDropChanges(): void {
  for (const [recipient, changes] of pendingDropChanges) {
    const socket = sessionSockets.get(recipient);
    if (socket?.readyState !== WebSocket.OPEN || !recipient.joined) continue;
    const values = [...changes.values()];
    for (let index = 0; index < values.length; index += 64)
      socket.send(createDropChangeBatchPacket(++serverSequence, values.slice(index, index + 64)), { binary: true });
  }
  pendingDropChanges.clear();
}
function spawnDrop(itemId: number, count: number, position: BlockPositionData, components?: InventorySlotData["components"],
    ownerEntityId?: number, launch?: { vx: number; vy: number; vz: number }): void {
  if (itemId <= 0 || count <= 0) return;
  const started = performance.now();
  const jitter = launch === undefined ? .5 : 0;
  const result = dropStore.spawn(itemId, count, position.x + 0.5 + (Math.random() - 0.5) * jitter,
    position.y + 0.5 + (launch === undefined ? (Math.random() - .5) * jitter : 0),
    position.z + 0.5 + (Math.random() - 0.5) * jitter,
    components, launch === undefined ? 500 : 2000, ownerEntityId, launch);
  for (const id of result.removedIds) broadcastDropRemoved(id);
  for (const changed of result.updated) {
    broadcastDropRemoved(changed.id);
    broadcastDropSpawned(changed);
  }
  broadcastDropSpawned(result.drop);
  telemetry.recordDropSpawn(performance.now() - started);
}

function blockContainerId(position: BlockPositionData): number {
  return blockContainerHandles.handle(position);
}
function parseStarterItems(value: string): Array<{ itemId: number; count: number }> {
  return value.split(",").filter(Boolean).map(entry => {
    const [itemId, count] = entry.split(":").map(Number);
    if (!Number.isInteger(itemId) || itemId <= 1 || itemId > 0xffff ||
        !Number.isInteger(count) || count <= 0 || count > 99) {
      throw new Error(`Invalid STARTER_ITEMS entry: ${entry}`);
    }
    return { itemId, count };
  });
}

const starterItems = process.env.STARTER_ITEMS
  ? parseStarterItems(process.env.STARTER_ITEMS)
  : process.env.TEST_MODE === "1"
    ? process.env.DEV_LOADOUT_ITEMS ? parseStarterItems(process.env.DEV_LOADOUT_ITEMS) : defaultTestLoadout
    : defaultStarterItems;
const inventoryStore = new InventoryStore(process.env.INVENTORY_PATH ?? "data/players", starterItems);
const playerStateStore = new PlayerStateStore(process.env.PLAYER_STATE_PATH ?? "data/player-states",
  inventoryStore, undefined, process.env.TEST_MODE === "1" ? 9_999_999 : 0);
const durableItemJournal = new DurableItemJournal(process.env.ITEM_JOURNAL_PATH ?? "data/item-transactions.json");
function durableFurnaceDestroyParticipant(): DurableFurnaceDestroyParticipant {
  return {
    destroyFurnace: position => {
      worldState.set(position, 0); dropStore.wakeNear(position.x, position.y, position.z);
      const furnace = worldState.blockEntities.getFurnace(position);
      if (furnace !== undefined) furnaceTicks.deactivate(furnace);
      worldState.blockEntities.remove(position);
      furnaceProgressPersistedAt.delete(furnaceKey(position));
      quarantinedFurnaces.delete(furnaceKey(position));
    },
    ensureDrop: drop => {
      const result = dropStore.ensureDurableDrop(drop);
      if (result.created) broadcastDropSpawned(result.drop);
    },
    flushWorld: async () => { await worldState.flushWriteAheadLog(); await worldState.flushBlockEntities(); },
    flushDrops: () => dropStore.flush(),
  };
}
function globalDurableFurnaceParticipant(): GlobalDurableFurnaceParticipant {
  return {
    async persistPlayerState(playerId, state) {
      if (injectedStartupFurnaceRecoveryFailures > 0) {
        injectedStartupFurnaceRecoveryFailures--;
        throw new Error("injected startup furnace recovery persistence failure");
      }
      await playerStateStore.save(playerId, {
        inventory: new PlayerInventory(state.inventory), equipment: state.equipment.map(value => ({ ...value })),
        equipmentRevision: state.equipmentRevision, transform: { ...state.transform }, health: state.health, saturation: state.saturation ?? 20,
        coins: state.coins, rubies: state.rubies,
        lifeState: state.lifeState, ...(state.respawnAt === undefined ? {} : { respawnAt: state.respawnAt }),
      });
    },
    applyFurnace(position, snapshot, processing) {
      // A persisted furnace block may not have materialized its block entity
      // yet when global recovery runs before any player opens it. Materialize
      // only when the authoritative voxel is still a furnace; a missing or
      // replaced block remains a corrupt move-after-destroy and is skipped.
      const furnace = worldState.blockEntities.getFurnace(position) ??
        (((worldState.getResolvedVoxel(position) ?? 0) & 0xff) === 15 ? worldState.blockEntities.ensureFurnace(position) : undefined);
      if (furnace === undefined) return false;
      furnace.restoreSnapshot(snapshot, processing);
      worldState.blockEntities.markChanged(position);
      return true;
    },
    flushFurnaces: () => worldState.flushBlockEntities(),
    ...durableFurnaceDestroyParticipant(),
    anomaly(message, transaction) { operationalLog.error("durable_furnace_recovery_anomaly", new Error(message), { transactionId: transaction.id, sequence: transaction.sequence }); },
  };
}
// Nothing can open a container or tick a furnace before this globally ordered
// replay completes. Player-login recovery is intentionally not used for moves.
void Promise.all([guestIdentityStoreReady]).then(async () => {
  if (startupWorldError !== undefined) throw startupWorldError;
  const started = performance.now();
  const pendingMoves = durableItemJournal.all("furnace").length;
  const pendingDestroys = durableItemJournal.all("furnace_destroy").length;
  audit("durable_recovery_begin", { pendingMoves, pendingDestroys });
  const recovered = await recoverAllDurableFurnaces(durableItemJournal, globalDurableFurnaceParticipant());
  for (let index = 0; index < recovered.moves; index++) telemetry.recordFurnaceRecovery(true);
  for (let index = 0; index < recovered.destroys; index++) telemetry.recordFurnaceRecovery(true, true);
  if (durableItemJournal.all("furnace").length !== 0 || durableItemJournal.all("furnace_destroy").length !== 0)
    throw new Error("Unresolved furnace durable transaction after startup recovery");
  await centralCommerceCatalog.refresh();
  await worldEvents.recover();
  await autoMineSystem.tick(Date.now(), refreshAutoMine);
  updateAutoMineDisplays(Date.now());
  const recoveredMeteor = meteorEvent?.activePayload();
  if (recoveredMeteor !== undefined) showMeteorUi(recoveredMeteor);
  if (durableItemJournal.all<DurableChestPayload>("chest").some(transaction => meteorEvent?.ownsChest(transaction.payload.position)))
    meteorEvent?.suspend();
  centralCommerceCatalog.start();
  acceptingPlayers = true;
  audit("durable_recovery_complete", { ...recovered, durationMs: performance.now() - started });
  audit("server_ready", { port });
}).catch(error => {
  telemetry.recordFurnaceRecovery(false);
  readinessFailure = true;
  readinessFailureReason = error instanceof Error ? error.message : String(error);
  operationalLog.error("server_initialization_failed", error, { readiness: "failed" });
});
const maximumActiveChunksPerClient = 1024;
const playerVisibilityDiameterChunks = Number.parseInt(process.env.PLAYER_VISIBILITY_DIAMETER_CHUNKS ?? "10", 10);
const playerSpatialRegionChunks = 10;
const playerSpatialIndex = new SpatialIndex<ClientSession>(playerSpatialRegionChunks * 16);
const dropVisibilityRadius = playerVisibilityDiameterChunks * 8;
const serverTicksPerSecond = 20;
const maximumSocketBacklogBytes = Math.max(16 * 1024, Number.parseInt(process.env.MAX_SOCKET_BACKLOG_BYTES ?? "262144", 10));
const closeReplicationDistance = 32;
const mediumReplicationDistance = 64;
const networkTickBudgetMs = Math.max(5, Number.parseFloat(process.env.NETWORK_TICK_BUDGET_MS ?? "40"));
let serverSequence = 0;
let recipientCursor = 0;
const pendingBlockChanges = new Map<string, { position: BlockPositionData; voxel: number; chunk: string }>();
let networkMetrics = {
  batchesSent: 0,
  statesSent: 0,
  backpressureSkips: 0,
  cadenceDeferrals: 0,
  maximumBufferedBytes: 0,
  recipientsProcessed: 0,
  budgetExhaustions: 0,
  maximumTickDurationMs: 0,
  sharedBatchHits: 0,
  sharedBatchMisses: 0,
  blockChangeBatchesSent: 0,
  blockChangesSent: 0,
  sharedBlockBatchHits: 0,
  sharedBlockBatchMisses: 0,
};
const encodedChunkCache = new Map<string, { revision: number; encoded: EncodedChunkVoxels }>();
const maximumEncodedChunkCache = 512;

function cacheEncodedChunk(key: string, revision: number, encoded: EncodedChunkVoxels): void {
  encodedChunkCache.delete(key);
  encodedChunkCache.set(key, { revision, encoded });
  while (encodedChunkCache.size > maximumEncodedChunkCache) {
    const oldest = encodedChunkCache.keys().next().value as string | undefined;
    if (oldest === undefined) break;
    encodedChunkCache.delete(oldest);
  }
}

function sendJson<T>(socket: WebSocket, type: string, payload?: T, requestId?: number): void {
  let wirePayload: T | undefined = payload;
  if (type === "error") {
    const error = payload as { code?: unknown; message?: unknown } | undefined;
    const code = error?.code;
    telemetry.recordActionRejected(code);
    operationalLog.warn("action_rejected", { code: typeof code === "string" ? code : "unknown", requestId });
    if (error && typeof error.message === "string")
      wirePayload = { ...error, messageI18n: localizeServerError(error.message) } as T;
  }
  const message: JsonEnvelope<T> = { v: PROTOCOL_VERSION, type, payload: wirePayload, requestId };
  socket.send(JSON.stringify(message));
}

function sendPlayerNotice(socket: WebSocket, key: string, text: string, textEn: string, now = Date.now()): void {
  let noticeTimes = playerNoticeTimes.get(socket);
  if (noticeTimes === undefined) { noticeTimes = new Map<string, number>(); playerNoticeTimes.set(socket, noticeTimes); }
  if (now - (noticeTimes.get(key) ?? 0) < 4_000) return;
  noticeTimes.set(key, now);
  sendJson(socket, "chat_message", { playerId: "server", entityId: 0, text,
    textI18n: { ru: text, en: textEn }, sentAt: now });
}

function furnaceStatePayload(furnace: FurnaceBlockEntity) {
  return { position: furnace.position, containerId: blockContainerId(furnace.position), revision: furnace.revision,
    burnRemainingMs: furnace.state.burnRemainingMs,
    burnTotalMs: furnace.state.burnTotalMs, cookProgressMs: furnace.state.cookProgressMs,
    cookTotalMs: furnace.state.cookTotalMs, isBurning: furnace.isBurning, isCooking: furnace.isCooking };
}

const furnaceProgressPersistedAt = new Map<string, number>();
const furnaceUiPhases = new Map<number, string>();
function broadcastFurnaceUpdate(furnace: FurnaceBlockEntity, slotsChanged = true): void {
  const persistKey = furnaceKey(furnace.position);
  const now = Date.now();
  if (slotsChanged || now - (furnaceProgressPersistedAt.get(persistKey) ?? 0) >= 5000) {
    worldState.blockEntities.markChanged(furnace.position);
    furnaceProgressPersistedAt.set(persistKey, now);
  }
  const containerId = blockContainerId(furnace.position);
  const snapshot = slotsChanged ? createContainerSnapshotPacket(serverSequence, furnace.snapshot(), 4, containerId) : undefined;
  const viewers = furnaceViewers.get(containerId);
  if (viewers === undefined) return;
  const phase = `${furnace.isBurning}:${furnace.state.cookTotalMs > 0}:` +
    `${furnace.state.burnTotalMs}:${furnace.state.cookTotalMs}`;
  const phaseChanged = furnaceUiPhases.get(containerId) !== phase;
  furnaceUiPhases.set(containerId, phase);
  for (const client of [...viewers]) {
    const recipient = sessions.get(client);
    if (recipient?.openContainers.get(containerId)?.kind !== 4 || client.readyState !== WebSocket.OPEN) {
      unsubscribeFurnaceViewer(client, containerId);
      continue;
    }
    if (snapshot !== undefined) client.send(snapshot, { binary: true });
    sendJson(client, "furnace_state", furnaceStatePayload(furnace));
    if (slotsChanged || phaseChanged && recipient.supportsPrimitiveUiV8)
      pushFurnaceUiUpdate(client, recipient);
  }
}

function subscribeFurnaceViewer(socket: WebSocket, containerId: number): void {
  let viewers = furnaceViewers.get(containerId);
  if (viewers === undefined) { viewers = new Set<WebSocket>(); furnaceViewers.set(containerId, viewers); }
  viewers.add(socket);
}

function unsubscribeFurnaceViewer(socket: WebSocket, containerId: number): void {
  const viewers = furnaceViewers.get(containerId);
  if (viewers === undefined) return;
  viewers.delete(socket);
  if (viewers.size === 0) {
    furnaceViewers.delete(containerId);
    furnaceUiPhases.delete(containerId);
  }
}

function unsubscribeAllFurnaceViewers(socket: WebSocket, session: ClientSession): void {
  for (const [containerId, open] of session.openContainers)
    if (open.kind === 4) unsubscribeFurnaceViewer(socket, containerId);
}

/** Reconciles a client with the transform accepted by the authoritative server. */
function sendAuthoritativePosition(socket: WebSocket, session: ClientSession): void {
  const transform = session.lastAcceptedTransform;
  if (transform === undefined || socket.readyState !== WebSocket.OPEN) return;
  socket.send(createAuthoritativePositionPacket(++serverSequence, session.entityId, transform.x, transform.y, transform.z), { binary: true });
}

function teleportPlayer(socket: WebSocket, session: ClientSession,
  destination: { x: number; y: number; z: number }, now: number): void {
  const current = session.lastAcceptedTransform ?? { clientTick: 0, yaw: 0, pitch: 0, flags: 0 };
  session.lastAcceptedTransform = { ...current, x: destination.x, y: destination.y, z: destination.z,
    velocityX: 0, velocityY: 0, velocityZ: 0 };
  session.lastAcceptedTransformAt = now;
  session.movementBudget?.reset(now);
  session.pendingTeleport = { x: destination.x, y: destination.y, z: destination.z, until: now + 5_000 };
  session.activeBreak = undefined;
  session.activeFoodUse = undefined;
  session.transformVersion++;
  session.urgentTransformVersion = session.transformVersion;
  session.zoneEntries.update(destination);
  playerSpatialIndex.update(session, destination.x, destination.z);
  updateMeteorBuyerItem(socket, session);
  sendAuthoritativePosition(socket, session);
  void savePlayerState(session);
}

async function refreshAutoMine(mine: AutoMineDefinition, now: number): Promise<void> {
  validateExactSpawn(worldState, { ...worldPolicy, spawnX: mine.exit.x, spawnY: mine.exit.y, spawnZ: mine.exit.z },
    id => blocksById.get(id)?.category === "Solid");
  const plan = planAutoMineFill(mine);
  let movedPlayers = 0;
  for (const [socket, session] of sessions) {
    if (!session.joined || session.lifeState !== "alive" || session.lastAcceptedTransform === undefined ||
        !intersectsAutoMinePlayer(mine, session.lastAcceptedTransform)) continue;
    teleportPlayer(socket, session, mine.exit, now);
    sendPlayerNotice(socket, `auto-mine-refresh:${mine.id}`,
      "Автошахта обновилась. Вы перенесены на поверхность.",
      "The auto mine refreshed. You were moved to the surface.", now);
    movedPlayers++;
  }
  for (const session of sessions.values())
    if (session.activeBreak !== undefined && containsAutoMineBlock(mine, session.activeBreak.position))
      session.activeBreak = undefined;
  let removedDrops = 0;
  for (const drop of dropStore.all()) {
    if (drop.durableTransactionId !== undefined) continue;
    if (!containsAutoMineBlock(mine,
      { x: Math.floor(drop.x), y: Math.floor(drop.y), z: Math.floor(drop.z) })) continue;
    if (dropStore.remove(drop.id) !== undefined) { broadcastDropRemoved(drop.id); removedDrops++; }
  }
  let changedBlocks = 0;
  for (const change of plan) {
    if (worldState.getResolvedVoxel(change.position) === change.voxel) continue;
    worldState.set(change.position, change.voxel);
    queueBlockChanged(change.position, change.voxel);
    changedBlocks++;
  }
  await worldState.flushWriteAheadLog();
  console.log(`[auto-mine] Refreshed ${mine.id}: ${plan.length} blocks, ${changedBlocks} changed, ` +
    `${movedPlayers} players moved, ${removedDrops} drops removed; next in ${mine.refreshIntervalSeconds}s`);
}

function handleZoneEntry(socket: WebSocket, session: ClientSession, zone: TriggerZone, now: number): boolean {
  let destination;
  try {
    if (zone.action.type === "fixed_teleport") {
      destination = zone.action.destination;
      validateExactSpawn(worldState,
        { ...worldPolicy, spawnX: destination.x, spawnY: destination.y, spawnZ: destination.z },
        blockId => blocksById.get(blockId)?.category === "Solid");
    } else {
      destination = resolveRandomSurfaceDestination(worldState, worldPolicy, blockId => {
        const block = blocksById.get(blockId);
        return block?.category === "Solid" && block.key !== "minecraft:cactus" &&
          !block.key.endsWith("_leaves");
      }, playerSpawn, zone.action.minRadius, zone.action.maxRadius, Math.random, 256,
      position => claimStore.at(position) === undefined);
    }
  } catch (error) {
    operationalLog.error("zone_teleport_failed", error, { zoneId: zone.id, playerId: session.playerId });
    sendPlayerNotice(socket, `zone-failed:${zone.id}`,
      "Не удалось найти безопасное место для телепортации.",
      "Could not find a safe teleport destination.", now);
    return false;
  }
  teleportPlayer(socket, session, destination, now);
  sendPlayerNotice(socket, `zone-teleport:${zone.id}`,
    `Телепортировано на координаты X ${destination.x.toFixed(1)}, Y ${destination.y.toFixed(1)}, Z ${destination.z.toFixed(1)}.`,
    `Teleported to X ${destination.x.toFixed(1)}, Y ${destination.y.toFixed(1)}, Z ${destination.z.toFixed(1)}.`, now);
  console.log(`Zone ${zone.id} teleported player ${session.playerId ?? session.entityId} to ` +
    `${destination.x.toFixed(1)},${destination.y.toFixed(1)},${destination.z.toFixed(1)}`);
  return true;
}

/** Replaces the owner's complete inventory UI after an authoritative mutation. */
function sendAuthoritativeInventorySnapshot(socket: WebSocket, session: ClientSession): void {
  if (socket.readyState !== WebSocket.OPEN) return;
  socket.send(createPlayerInventorySnapshotPacket(++serverSequence, session.inventory.snapshot()), { binary: true });
  socket.send(createContainerSnapshotPacket(++serverSequence,
    { revision: session.equipmentRevision, selectedHotbarSlot: 0, slots: session.equipment }, 2, 0), { binary: true });
}

function budgetClass(isBinary: boolean, data: Buffer | string): ActionBudgetClass {
  if (!isBinary) return "control";
  const opcode = data.length >= 3 ? data[2] : 0;
  if (opcode === BinaryOpcode.PlayerTransform) return "movement";
  if (opcode === BinaryOpcode.ChunkRequest || opcode === BinaryOpcode.ChunkRelease) return "chunks";
  if (opcode === BinaryOpcode.SelectHotbarSlot || opcode === BinaryOpcode.ContainerMove) return "inventory";
  return "gameplay";
}

/** The browser can request only its own account refresh; it cannot select an account or server. */
function isAccountRefreshUiAction(session: ClientSession, payload: unknown): boolean {
  const request = payload as { windowId?: unknown; revision?: unknown; actionId?: unknown; selection?: unknown } | undefined;
  return realMoneyPurchasesEnabled && request?.windowId === "commerce.donate" && request.revision === session.uiRevision &&
    request.actionId === "refresh" && request.selection === "account.snapshot";
}

const realMoneyPurchasesEnabled = process.env.REAL_MONEY_PURCHASES_ENABLED === "true" ||
  process.env.REAL_MONEY_PURCHASES_ENABLED === "1";
function serverUiState(session: ClientSession) {
  return createServerUiState(serverUiRuntime(session), shopCatalog,
    realMoneyPurchasesEnabled ? centralCommerceCatalog.current() : [],
    primitiveUiPackForSession(session));
}

function sendUiManifest(socket: WebSocket, session: ClientSession): void {
  const state = serverUiState(session);
  session.lastSentUiState = state;
  sendJson(socket, "ui_manifest", state);
}

function sendUiUpdate(socket: WebSocket, session: ClientSession, requestId?: number,
  openWindowId?: string): void {
  const state: ServerUiStatePayload = { ...serverUiState(session),
    ...(openWindowId ? { openWindowId } : {}) };
  const previous = session.lastSentUiState;
  session.lastSentUiState = state;
  if (!session.supportsUiPatch || previous === undefined) {
    sendJson(socket, "ui_state", state, requestId);
    return;
  }
  const patch = diffServerUi(previous, state);
  if (JSON.stringify(patch).length >= JSON.stringify(state).length)
    sendJson(socket, "ui_state", state, requestId);
  else
    sendJson(socket, "ui_patch", patch, requestId);
}

function rewardedAdUiPackForPlayer(pack: PrimitiveUiPack, session: ClientSession): PrimitiveUiPack {
  const visible = onlineAdsEnabled && session.supportsOnlineAds;
  const windows = pack.windows.flatMap(window => {
    if (!window.id.startsWith("server.ad.")) return [window];
    const campaignId = window.id.slice("server.ad.".length);
    if (!visible || !rewardedAdCampaigns.has(campaignId)) return [];
    const offer = session.rewardedAdOffers?.[campaignId];
    if (offer === undefined || offer.redeemedAt !== undefined) return [];
    const hasSpace = session.inventory.canAdd(offer.itemId, offer.count);
    const enabled = hasSpace && session.lifeState === "alive" &&
      !session.rewardStateBusy && session.onlineAds.canOffer("rewarded", Date.now());
    const statusRu = hasSpace ? "Предложение доступно" : "Освободите место в инвентаре";
    const statusEn = hasSpace ? "Offer available" : "Free an inventory slot";
    return [{ ...window, primitives: window.primitives?.map(primitive => {
      if (primitive.id === "reward.status") return { ...primitive, text: statusRu,
        textI18n: { ru: statusRu, en: statusEn } };
      if (primitive.id === "reward.icon") return { ...primitive, itemId: offer.itemId, count: offer.count };
      if (primitive.id === "reward.watch") return { ...primitive, enabled };
      return primitive;
    }) }];
  });
  const ids = new Set(windows.map(window => window.id));
  return { ...pack, windows, entryPoints: pack.entryPoints.filter(entry => ids.has(entry.targetWindowId)) };
}

function hudUiPackForPlayer(pack: PrimitiveUiPack, session: ClientSession): PrimitiveUiPack {
  if (!session.supportsPrimitiveHudV1) return { ...pack, hudWidgets: [] };
  const active = meteorEvent?.activePayload();
  if (active === undefined) return pack;
  const x = Number(active.x), z = Number(active.z), endsAt = Number(active.endsAt);
  return { ...pack, hudWidgets: [...(pack.hudWidgets ?? []), {
    id: "event.meteor", zone: "top_center_events", order: 0, priority: 100,
    width: 560, height: 128, frameAsset: "button_pressed", primitives: [
      { id: "meteor.title", kind: "text", x: 24, y: 14, width: 128, height: 48,
        text: "Метеор", textI18n: { ru: "Метеор", en: "Meteor" },
        fontSize: 28, fontRole: "body", fontStyle: "bold", color: "#FFFFFFFF", align: "left" },
      { id: "meteor.timer", kind: "timer", x: 160, y: 14, width: 140, height: 48,
        text: "", endsAt, fontSize: 28, fontRole: "body", fontStyle: "bold",
        color: "#FFFFFFFF", align: "left" },
      { id: "meteor.status", kind: "text", x: 24, y: 67, width: 410, height: 44,
        text: "Ценный лут в сундуках", textI18n: { ru: "Ценный лут в сундуках",
          en: "Valuable loot in chests" }, fontSize: 28, autoSize: true,
        minFontSize: 22, color: "#FFFFFFFF", align: "left" },
      { id: "meteor.compass", kind: "compass", x: 472, y: 15, width: 52, height: 52,
        text: "", targetX: x, targetZ: z, fontSize: 0, color: "#FFFFFFFF" },
      { id: "meteor.distance", kind: "distance", x: 443, y: 79, width: 110, height: 30,
        text: "",
        targetX: x, targetZ: z, fontSize: 26, autoSize: true,
        minFontSize: 20, fontRole: "body", fontStyle: "bold",
        color: "#FFFFFFFF", align: "center" },
    ],
  }] };
}

function primitiveUiPackForSession(session: ClientSession) {
  if (!session.supportsPrimitiveUi) return undefined;
  const claims = claimStore.all();
  const pack = compatiblePrimitiveUiPack(primitiveUiPack.current(),
    session.supportsPrimitiveUiV8 ? 8 : session.supportsPrimitiveUiV7 ? 7 :
      session.supportsPrimitiveUiV6 ? 6 :
      session.supportsPrimitiveUiV5 ? 5 : session.supportsPrimitiveUiV4 ? 4 :
      session.supportsPrimitiveUiV3 ? 3 :
      session.supportsPrimitiveUiV2 ? 2 : 1);
  const playerPack = session.supportsPrimitiveUiV2
    ? regionUiV2PackForPlayer(pack, session.playerId, claims,
      knownPlayers.all(), session.regionUi)
    : regionUiPackForPlayer(pack, session.playerId, claims);
  const rewardPack = hudUiPackForPlayer(rewardedAdUiPackForPlayer(playerPack, session), session);
  if (!session.supportsPrimitiveUiV4) return rewardPack;
  const openedContainer = [...session.openContainers].reverse().find(([, value]) => value.kind === 3 || value.kind === 4);
  if (openedContainer === undefined) return rewardPack;
  if (openedContainer[1].kind === 3) {
    const chest = worldState.blockEntities.getChest(openedContainer[1].position);
    return chest === undefined ? rewardPack : chestUiPack(rewardPack, openedContainer[0],
      chest.slots.length, session.supportsPrimitiveUiV5, session.supportsPrimitiveUiV7);
  }
  const furnace = worldState.blockEntities.getFurnace(openedContainer[1].position);
  return furnace === undefined ? rewardPack : furnaceUiPack(rewardPack, openedContainer[0],
    furnace, session.supportsPrimitiveUiV5, session.supportsPrimitiveUiV7,
    session.supportsPrimitiveUiV8);
}

function pushChestUiUpdate(socket: WebSocket, session: ClientSession, open = false): void {
  if (!session.supportsPrimitiveUiV4 || socket.readyState !== WebSocket.OPEN) return;
  session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
  sendUiUpdate(socket, session, undefined, open ? chestWindowId : undefined);
}

function pushFurnaceUiUpdate(socket: WebSocket, session: ClientSession, open = false): void {
  if (!session.supportsPrimitiveUiV4 || socket.readyState !== WebSocket.OPEN) return;
  session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
  sendUiUpdate(socket, session, undefined, open ? furnaceWindowId : undefined);
}

function pushRegionUiUpdate(playerId: string): void {
  for (const [socket, session] of sessions) {
    if (!session.joined || !session.supportsPrimitiveUi || session.playerId !== playerId ||
        socket.readyState !== WebSocket.OPEN) continue;
    session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
    sendUiUpdate(socket, session);
  }
}
function serverUiRuntime(session: ClientSession) {
  const transform = session.lastAcceptedTransform;
  return { ...session,
    selectedShopItemKey: session.selectedShopItemKey,
    selectedSellItemKey: session.selectedSellItemKey,
    inventoryCountForListing: (listingId: string) => {
      const listing = shopListingsById.get(listingId);
      return listing === undefined ? 0 : session.inventory.count(listing.itemId, listing.components);
    },
    position: transform === undefined ? undefined : { x: transform.x, z: transform.z },
    realMoneyPurchasesEnabled,
  };
}
function updateMeteorBuyerItem(socket: WebSocket, session: ClientSession): void {
  const transform = session.lastAcceptedTransform;
  const visible = transform !== undefined && isInSpawnTraderZone(transform);
  if (session.meteorBuyerItemVisible === visible) return;
  session.meteorBuyerItemVisible = visible;
  if (session.joined && socket.readyState === WebSocket.OPEN)
    sendUiUpdate(socket, session);
}

async function handleJson(socket: WebSocket, session: ClientSession, text: string): Promise<void> {
  const message = parseJsonEnvelope(text);
  if (session.rewardStateBusy) {
    sendJson(socket, "error", { code: "invalid_state", message: "Reward state is being saved" }, message.requestId);
    return;
  }
  if (session.onlineAds.isProtected(Date.now()) && message.type !== "ad_finished") {
    sendJson(socket, "error", { code: "invalid_state", message: "Gameplay is paused during an advertisement" },
      message.requestId);
    return;
  }

  switch (message.type) {
    case "tutorial_pack_request": {
      if (!session.joined) { socket.close(1008, "Join is required"); return; }
      try {
        const pack = loadTutorialPack();
        sendJson(socket, "tutorial_pack", { packId: pack.id, packVersion: pack.version,
          tutorialHintI18n: pack.tutorialHintI18n,
          tutorialHintMobileI18n: pack.tutorialHintMobileI18n,
          steps: pack.steps }, message.requestId);
      } catch (error) {
        operationalLog.warn("tutorial_pack_unavailable", { message: String(error) });
        sendJson(socket, "error", { code: "tutorial_unavailable", message: "Tutorial pack is unavailable" }, message.requestId);
      }
      break;
    }
    case "rewarded_ad_request": {
      const id = randomUUID();
      if (!onlineAdsEnabled || !session.joined || !session.gameplayReady || !session.supportsOnlineAds || session.lifeState !== "alive" ||
          (message.payload as { placementId?: unknown } | undefined)?.placementId !== "development-o-key" ||
          !session.onlineAds.offer("rewarded", id, Date.now())) {
        sendJson(socket, "error", { code: "invalid_state", message: "Rewarded ad is unavailable" }, message.requestId);
        return;
      }
      sendJson(socket, "ad_offer", { id, placement: "rewarded", placementId: "development-o-key" });
      if (session.playerId) analyticsEmitter.record("ad_offer_shown", session.playerId,
        session.sessionId, { placement: "rewarded", campaign_id: "development_o_key" });
      break;
    }
    case "gameplay_ready": {
      if (!session.joined) { socket.close(1008, "Join is required"); return; }
      session.gameplayReady = true;
      break;
    }
    case "ui_opened": {
      const payload = message.payload as { windowId?: unknown; openId?: unknown } | undefined;
      const windowId = payload?.windowId;
      const openId = payload?.openId;
      if (!onlineAdsEnabled || !acceptingPlayers || !session.joined || !session.gameplayReady ||
          !session.supportsOnlineAds || session.lifeState !== "alive" ||
          typeof windowId !== "string" || !interstitialWindowIds.has(windowId) ||
          !session.lastSentUiState?.windows.some(window => window.id === windowId) ||
          typeof openId !== "string" || !/^[0-9a-f]{32}$/.test(openId) ||
          socket.readyState !== WebSocket.OPEN) break;
      const now = Date.now();
      const id = randomUUID();
      if (!session.onlineAds.offer("interstitial", id, now)) break;
      sendJson(socket, "ad_offer", { id, placement: "interstitial", placementId: "menu-open",
        windowId, openId });
      if (session.playerId) analyticsEmitter.record("ad_offer_shown", session.playerId,
        session.sessionId, { placement: "interstitial", window_id: windowId });
      break;
    }
    case "ad_started": {
      const id = (message.payload as { id?: unknown } | undefined)?.id;
      if (!session.joined || typeof id !== "string" || !session.onlineAds.start(id, Date.now()))
        sendJson(socket, "error", { code: "invalid_state", message: "Ad offer expired" }, message.requestId);
      else {
        session.adProtectionActive = true;
        if (session.playerId) analyticsEmitter.record("ad_started", session.playerId,
          session.sessionId, { placement: "online" });
      }
      break;
    }
    case "ad_finished": {
      const payload = message.payload as { id?: unknown; result?: unknown } | undefined;
      if (!session.joined || typeof payload?.id !== "string" ||
          !["completed", "unavailable", "failed"].includes(String(payload.result))) {
        sendJson(socket, "error", { code: "invalid_state", message: "Ad session is not active" }, message.requestId);
        break;
      }
      const finished = session.onlineAds.finish(payload.id, Date.now(), payload.result === "completed");
      if (finished === undefined) {
        sendJson(socket, "error", { code: "invalid_state", message: "Ad session is not active" }, message.requestId);
        break;
      }
      session.adProtectionActive = false;
      if (session.playerId) analyticsEmitter.record("ad_finished_reported", session.playerId,
        session.sessionId, { result: String(payload.result), placement: finished.placement });
      if (session.lastAcceptedTransformAt !== undefined) {
        session.lastAcceptedTransformAt = Date.now();
        session.movementBudget?.reset(session.lastAcceptedTransformAt);
      }
      if (payload.result === "completed" && finished.campaignId !== undefined) {
        const offer = session.rewardedAdOffers?.[finished.campaignId];
        const redeemed = redeemRewardedAdOffer(session.rewardedAdOffers ?? {},
          finished.campaignId, finished.id, Date.now());
        if (offer === undefined || redeemed === undefined || session.playerId === undefined) {
          sendJson(socket, "error", { code: "invalid_state", message: "Reward offer is no longer valid" }, message.requestId);
          break;
        }
        const inventory = new PlayerInventory(session.inventory.snapshot());
        const changes = inventory.add(offer.itemId, offer.count);
        if (changes === null) {
          sendJson(socket, "error", { code: "inventory_full", message: "Free an inventory slot and retry the offer" },
            message.requestId);
          break;
        }
        session.rewardStateBusy = true;
        try {
          await playerStateStore.save(session.playerId, { ...session, inventory,
            rewardedAdOffers: redeemed, transform: session.lastAcceptedTransform! });
          session.inventory = inventory;
          session.rewardedAdOffers = redeemed;
          sendInventoryChanges(socket, session.inventory.Revision, changes);
          session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
          sendUiUpdate(socket, session, message.requestId);
          audit("rewarded_ad_granted", { playerId: session.playerId, campaignId: finished.campaignId,
            offerId: finished.id, itemId: offer.itemId, count: offer.count });
          analyticsEmitter.record("ad_reward_granted", session.playerId, session.sessionId,
            { campaign_id: finished.campaignId, item_id: offer.itemId, count: offer.count });
        } catch (error) {
          operationalLog.error("rewarded_ad_persist_failed", error, { playerId: session.playerId,
            campaignId: finished.campaignId });
          sendJson(socket, "error", { code: "persist_failed", message: "Reward could not be saved; retry the offer" },
            message.requestId);
        } finally {
          session.rewardStateBusy = false;
          schedulePlayerState(session);
        }
      } else if (session.supportsPrimitiveUi) {
        session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
        sendUiUpdate(socket, session);
      }
      break;
    }
    case "join": {
      if (session.joined) {
        sendJson(socket, "error", { code: "invalid_state", message: "Session has already joined" }, message.requestId);
        return;
      }
      if (!acceptingPlayers) {
        sendJson(socket, "error", { code: readinessFailure ? "initialization_failed" : "initializing", message: "Server is not ready for gameplay" }, message.requestId);
        return;
      }
      const payload = (message.payload ?? {}) as JoinPayload;
      const loadTestSpawn = process.env.LOAD_TEST_MODE === "1"
        ? (payload as JoinPayload & { loadTestSpawn?: Partial<PlayerTransformData> }).loadTestSpawn
        : undefined;
      const capabilities = Array.isArray(payload.capabilities) ? payload.capabilities : [];
      session.supportsEquipmentGlint = capabilities.includes("equipment-glint-v1");
      session.supportsDropMotion = capabilities.includes("drop-motion-v1");
      session.supportsDropChangeBatch = capabilities.includes("drop-change-batch-v1");
      session.supportsOnlineAds = capabilities.includes("online-ads-v1");
      session.supportsWorldDisplays = capabilities.includes("world-displays-v1");
      session.supportsPrimitiveUi = capabilities.includes("primitive-ui-v1");
      session.supportsPrimitiveUiV2 = session.supportsPrimitiveUi && capabilities.includes("primitive-ui-v2");
      session.supportsPrimitiveUiV3 = session.supportsPrimitiveUiV2 && capabilities.includes("primitive-ui-v3");
      session.supportsPrimitiveUiV4 = session.supportsPrimitiveUiV3 && capabilities.includes("primitive-ui-v4");
      session.supportsPrimitiveUiV5 = session.supportsPrimitiveUiV4 && capabilities.includes("primitive-ui-v5");
      session.supportsPrimitiveUiV6 = session.supportsPrimitiveUiV5 && capabilities.includes("primitive-ui-v6");
      session.supportsPrimitiveUiV7 = session.supportsPrimitiveUiV6 && capabilities.includes("primitive-ui-v7");
      session.supportsPrimitiveUiV8 = session.supportsPrimitiveUiV7 && capabilities.includes("primitive-ui-v8");
      session.supportsPrimitiveHudV1 = session.supportsPrimitiveUiV8 && capabilities.includes("primitive-hud-v1");
      session.supportsUiPatch = session.supportsPrimitiveUiV8 && capabilities.includes("server-ui-patch-v1");
      const missingCapabilities = CLIENT_REQUIREMENTS.filter(capability => !capabilities.includes(capability));
      if (missingCapabilities.length > 0) {
        sendJson(socket, "error", {
          code: "missing_capability",
          message: `Client is missing required capabilities: ${missingCapabilities.join(", ")}`,
          requirements: CLIENT_REQUIREMENTS,
        }, message.requestId);
        socket.close(1008, "Missing required capability");
        return;
      }
      const hasGuestPlayerId = typeof payload.guestPlayerId === "string" && payload.guestPlayerId.length > 0;
      const hasGuestToken = typeof payload.guestToken === "string" && payload.guestToken.length > 0;
      let credentials: GuestCredentials;
      const sessionTicket = typeof payload.sessionTicket === "string" ? payload.sessionTicket : "";
      let authenticatedWithSessionTicket = false;
      let authenticatedNickname: string | undefined;
      let analyticsTicketIds: { launchId?: string; attemptId?: string; installation?: string } = {};
      if (sessionTicket && identityPublicKey !== undefined) {
        try {
          const claims = verifySignedToken(sessionTicket, identityPublicKey, {
            issuer: identityIssuer, audience: "voxalon-game", type: "session", serverId: gameServerId, clusterId,
          });
          credentials = { playerId: claims.sub, guestToken: "" };
          authenticatedNickname = claims.nickname;
          analyticsTicketIds = { launchId: claims.launchId, attemptId: claims.attemptId,
            installation: claims.installation };
          authenticatedWithSessionTicket = true;
        } catch (error) {
          sendJson(socket, "error", { code: "authentication_failed", message: "Session ticket is invalid or expired" }, message.requestId);
          socket.close(1008, "Invalid session ticket");
          return;
        }
      } else if (sessionTicketRequired) {
        sendJson(socket, "error", { code: "authentication_required", message: "A signed session ticket is required" }, message.requestId);
        socket.close(1008, "Session ticket required");
        return;
      } else {
        await guestIdentityStoreReady;
        if (!hasGuestPlayerId && !hasGuestToken) {
          credentials = await guestIdentityStore.create();
        } else if (hasGuestPlayerId && hasGuestToken && guestIdentityStore.authenticate({
          playerId: payload.guestPlayerId!, guestToken: payload.guestToken!,
        })) {
          credentials = { playerId: payload.guestPlayerId!, guestToken: payload.guestToken! };
        } else {
          sendJson(socket, "error", { code: "authentication_failed", message: "Guest credentials are invalid" }, message.requestId);
          socket.close(1008, "Invalid guest credentials");
          return;
        }
      }
      if (moderationStore.isBanned(credentials.playerId)) {
        sendJson(socket, "error", { code: "unauthorized", message: "Player is banned" }, message.requestId);
        socket.close(1008, "Banned"); return;
      }

      const existing = activePlayerSessions.get(credentials.playerId);
      const joining = joiningPlayerSessions.get(credentials.playerId);
      session.playerId = credentials.playerId;
      session.nickname = authenticatedNickname ?? `Player_${credentials.playerId.slice(0, 8)}`;
      if (joining !== undefined && joining.socket !== socket) joining.socket.close(4001, "Superseded by a newer login");
      joiningPlayerSessions.set(credentials.playerId, { socket, session });
      if (authenticatedWithSessionTicket || (hasGuestPlayerId && hasGuestToken)) telemetry.recordReconnect();
      if (existing !== undefined && existing.socket !== socket) {
        if (existing.session.rewardStateBusy) {
          joiningPlayerSessions.delete(credentials.playerId);
          sendJson(socket, "error", { code: "handoff_temporarily_unavailable",
            message: "Reward state is being saved; please retry shortly" }, message.requestId);
          return;
        }
        // This is a critical ownership boundary, not a best-effort disconnect save.
        // Freeze the old owner first so it cannot mutate while its latest state is
        // persisted. A failed save restores that owner and rejects the new claimant.
        const handoff = await persistOwnershipHandoff(existing.session, () => persistPlayerState(existing.session));
        if (!handoff.ok) {
          activePlayerSessions.set(credentials.playerId, existing);
          if (joiningPlayerSessions.get(credentials.playerId)?.session === session)
            joiningPlayerSessions.delete(credentials.playerId);
          operationalLog.error("duplicate_login_handoff_persist_failed", handoff.error, { playerId: credentials.playerId });
          sendJson(socket, "error", {
            code: "handoff_temporarily_unavailable",
            message: "Existing session could not be saved; please retry shortly",
          }, message.requestId);
          socket.close(1013, "Existing session persistence failed");
          return;
        }
        existing.session.joined = false;
        existing.session.activeBreak = undefined;
        unsubscribeAllFurnaceViewers(existing.socket, existing.session);
        existing.session.openContainers.clear();
        existing.socket.close(4001, "Superseded by a newer login");
        await restorePersistentPlayer(playerStateStore, credentials.playerId, session);
        session.lastAcceptedTransformAt = Date.now();
        session.movementBudget = new MovementTimeBudget(session.lastAcceptedTransformAt);
      } else {
        await restorePersistentPlayer(playerStateStore, credentials.playerId, session);
        session.lastAcceptedTransformAt = Date.now();
        session.movementBudget = new MovementTimeBudget(session.lastAcceptedTransformAt);
      }
      const inventoryMigrationDrops = session.inventory.takeMigrationOverflow();
      if (inventoryMigrationDrops.length > 0) {
        const position = session.lastAcceptedTransform ?? { x: playerSpawn.x, y: playerSpawn.y, z: playerSpawn.z };
        for (const item of inventoryMigrationDrops)
          spawnDrop(item.itemId, item.count, position, item.components, session.entityId);
        await persistPlayerState(session);
      }
      await recoverDurableItemsForPlayer(durableItemJournal, credentials.playerId, session, durableParticipant());
      await recoverDurableChestsForPlayer(durableItemJournal, credentials.playerId, session, durableChestParticipant());
      await issueRewardedOffersForSession(socket, session);
      if (durableItemJournal.all<DurableChestPayload>("chest").every(transaction => !meteorEvent?.ownsChest(transaction.payload.position)))
        meteorEvent?.resume();
      // C6 account state is supplementary to local player persistence. A
      // control-plane outage therefore cannot block inventory/world recovery.
      session.centralAccountEligible = authenticatedWithSessionTicket;
      session.accountSnapshot = authenticatedWithSessionTicket
        ? await centralAccountProjection.resolve(credentials.playerId)
        : undefined;
      if (joiningPlayerSessions.get(credentials.playerId)?.session !== session || socket.readyState !== WebSocket.OPEN) return;
      const loadTestX = loadTestSpawn?.x;
      const loadTestY = loadTestSpawn?.y;
      const loadTestZ = loadTestSpawn?.z;
      if (Number.isFinite(loadTestX) && Number.isFinite(loadTestY) && Number.isFinite(loadTestZ) &&
          isWithinWorldBorder({ x: loadTestX as number, z: loadTestZ as number })) {
        // Synthetic bots must start from a server-known location to exercise replication.
        // This branch is unavailable unless the process was explicitly started in load-test mode.
        session.lastAcceptedTransform = {
          clientTick: 0, x: loadTestX as number, y: loadTestY as number, z: loadTestZ as number,
          velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0,
        };
      }
      activePlayerSessions.set(credentials.playerId, { socket, session });
      joiningPlayerSessions.delete(credentials.playerId);
      const welcome: WelcomePayload = {
        sessionId: session.sessionId,
        playerId: credentials.playerId,
        nickname: session.nickname,
        ...(credentials.guestToken ? { guestToken: credentials.guestToken } : {}),
        entityId: session.entityId,
        serverTime: Date.now(),
        capabilities: [...SERVER_CAPABILITIES],
        requirements: [...CLIENT_REQUIREMENTS],
      };
      if (socket.readyState !== WebSocket.OPEN) return;
      session.joined = true;
      if (session.playerId !== undefined && session.nickname !== undefined &&
          knownPlayers.observe(session.playerId, session.nickname))
        knownPlayersChanged ||= [...sessions.values()].some(peer =>
          peer !== session && peer.joined && peer.supportsPrimitiveUiV2);
      if (session.lastAcceptedTransform !== undefined)
        playerSpatialIndex.update(session, session.lastAcceptedTransform.x, session.lastAcceptedTransform.z);
      sendJson(socket, "content_manifest", {
        id: contentDocument.id,
        version: contentDocument.version,
        minecraftVersion: contentDocument.minecraftVersion,
        sha256: contentHash,
        baseSha256: baseContentHash,
      });
      sendJson(socket, "recipe_catalog", { recipes: contentDocument.recipes });
      sendJson(socket, "welcome", welcome, message.requestId);
      sendJson(socket, "region_rules", { goldRadius: claimRadius("gold"),
        diamondRadius: claimRadius("diamond"), netheriteRadius: claimRadius("netherite") });
      sendUiManifest(socket, session);
      updateMeteorBuyerItem(socket, session);
      if (!session.supportsPrimitiveHudV1) sendJson(socket, "event_ui_state", eventUi.snapshot());
      const joinedMeteor = meteorEvent?.activePayload();
      if (joinedMeteor && session.playerId !== undefined) {
        const exposure = session.meteorAnalytics.expose(String(joinedMeteor.eventId),
          [...sessions.values()].filter(value => value.joined).length);
        if (exposure) analyticsEmitter.record("meteor_exposed", session.playerId, session.sessionId, exposure);
      }
      sendJson(socket, "chat_history", { messages: chatHistory });
      socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
      socket.send(createSaturationStatePacket(++serverSequence, session.saturation), { binary: true });
      if (session.lastAcceptedTransform !== undefined)
        socket.send(createPlayerStatePacket(++serverSequence, session.entityId, session.lastAcceptedTransform), { binary: true });
      sendAuthoritativePosition(socket, session);
      if (session.lifeState === "alive" && session.lastAcceptedTransform !== undefined) {
        socket.send(createEntityRespawnedPacket(++serverSequence, session.entityId, session.lastAcceptedTransform.x,
          session.lastAcceptedTransform.y, session.lastAcceptedTransform.z, session.health), { binary: true });
      } else if (session.lifeState === "dead") {
        socket.send(createEntityDamagedPacket(++serverSequence, 0, session.entityId, 0, 0, 0, 0, 0), { binary: true });
      }
      syncVisibleDrops(socket, session);
      for (const known of sessions.values())
        if (known.joined) socket.send(equipmentPacketFor(known, session), { binary: true });
      for (const [client, recipient] of sessions)
        if (recipient.joined && client !== socket && client.readyState === WebSocket.OPEN)
          client.send(equipmentPacketFor(session, recipient), { binary: true });
      for (const entity of dynamiteService.all())
        sendJson(socket, "dynamite_state", { dynamiteId: entity.id, positionX: entity.position.x,
          positionY: entity.position.y, positionZ: entity.position.z, fuseAt: entity.fuseAt,
          fuseDurationMs: entity.fuseDurationMs, serverTime: Date.now() });
      audit("join", { playerId: session.playerId, entityId: session.entityId });
      session.analyticsJoinRecorded = true;
      session.interactionAnalytics.markReady(Date.now());
      analyticsEmitter.record("session_join", session.playerId!, session.sessionId, {
        platform: analyticsLabel(payload.platform),
        client_build: analyticsLabel(payload.clientBuild),
        server_build: analyticsLabel(process.env.BUILD_COMMIT),
        content_version: `${contentDocument.version}:${contentHash}`,
        world_id: analyticsLabel(process.env.WORLD_ID),
        device_type: analyticsLabel(payload.deviceType),
        language: analyticsLabel(payload.language),
        experiment_variant: analyticsLabel(process.env.EXPERIMENT_VARIANT, "control"),
        ...(analyticsTicketIds.attemptId ? { attempt_id: analyticsTicketIds.attemptId } : {}),
        ...(analyticsTicketIds.launchId ? { launch_id: analyticsTicketIds.launchId } : {}),
        ...(analyticsTicketIds.installation ? { installation: analyticsTicketIds.installation } : {}),
      });
      break;
    }
    case "craft": {
      const result = performCraft(session, message.payload, Date.now(), recipesByKey);
      if (result.kind === "rejected") {
        sendJson(socket, "error", { code: result.code, message: result.message }, message.requestId);
        if (!session.joined) socket.close(1008, "Join is required");
        return;
      }
      inventoryChanged(socket, session, result.changes);
      audit("craft", { playerId: session.playerId, recipeId: result.recipeId, count: result.count, revision: session.inventory.Revision });
      analyticsEmitter.record("craft", session.playerId!, session.sessionId, { recipe_id: result.recipeId, count: result.count });
      sendJson(socket, "craft_applied", { recipeId: result.recipeId, count: result.count, revision: session.inventory.Revision }, message.requestId);
      break;
    }
    case "chat": {
      if (!session.joined || session.playerId === undefined) { socket.close(1008, "Join is required"); return; }
      const text = normalizeChatMessage((message.payload as { text?: unknown } | undefined)?.text);
      const now = Date.now();
      if (text === undefined || isChatRateLimited(session.lastChatAt, now)) {
        sendJson(socket, "error", { code: "rate_limited", message: "Rejected chat message" }, message.requestId); return;
      }
      session.lastChatAt = now;
      if (text === "/spawn") {
        if (session.lifeState !== "alive" || session.onlineAds.isProtected(now)) {
          sendPlayerNotice(socket, "spawn-command-unavailable",
            "Сейчас нельзя телепортироваться на спаун.",
            "You cannot teleport to spawn right now.", now);
          return;
        }
        teleportPlayer(socket, session, playerSpawn, now);
        sendPlayerNotice(socket, "spawn-command",
          "Вы телепортированы на спаун.", "Teleported to spawn.", now);
        return;
      }
      if (moderationStore.isMuted(session.playerId)) {
        sendJson(socket, "error", { code: "rate_limited", message: "Rejected chat message" }, message.requestId);
        return;
      }
      if (text.startsWith("/claim ")) {
        const match = /^\/claim (add|remove) ([^\s]+)$/.exec(text);
        const transform = session.lastAcceptedTransform;
        const claim = transform === undefined ? undefined : claimStore.at({
          x: Math.floor(transform.x), y: Math.floor(transform.y), z: Math.floor(transform.z),
        });
        if (match === null || claim === undefined || claim.ownerId !== session.playerId) {
          sendJson(socket, "error", { code: "unauthorized", message: "Stand inside your claim and use /claim add|remove <playerId>" }, message.requestId);
          return;
        }
        const changed = match[1] === "add"
          ? claimStore.addMember(session.playerId, claim.center, match[2])
          : claimStore.removeMember(session.playerId, claim.center, match[2]);
        if (!changed) {
          sendJson(socket, "error", { code: "invalid_state", message: "Claim membership was not changed" }, message.requestId);
          return;
        }
        pushRegionUiUpdate(session.playerId);
        sendJson(socket, "claim_member_changed", { action: match[1], playerId: match[2] }, message.requestId);
        sendJson(socket, "chat_message", { playerId: "server", entityId: 0,
          text: match[1] === "add" ? `Участник ${match[2]} добавлен` : `Участник ${match[2]} удалён`,
          textI18n: { ru: match[1] === "add" ? `Участник ${match[2]} добавлен` : `Участник ${match[2]} удалён`,
            en: match[1] === "add" ? `Member ${match[2]} added` : `Member ${match[2]} removed` }, sentAt: now });
        audit("claim_member_changed", { ownerId: session.playerId, memberId: match[2], action: match[1] });
        return;
      }
      chatHistory.push({ playerId: session.playerId, nickname: session.nickname, entityId: session.entityId, text, sentAt: now });
      while (chatHistory.length > 100) chatHistory.shift();
      for (const [client, recipient] of sessions)
        if (recipient.joined && client.readyState === WebSocket.OPEN)
          sendJson(client, "chat_message", { playerId: session.playerId, nickname: session.nickname, entityId: session.entityId, text, sentAt: now });
      break;
    }
    case "player_list": {
      if (!session.joined) { socket.close(1008, "Join is required"); return; }
      sendJson(socket, "player_list", { players: [...sessions.values()].filter(value => value.joined && value.playerId !== undefined)
        .map(value => ({ playerId: value.playerId, nickname: value.nickname, entityId: value.entityId })) }, message.requestId);
      break;
    }
    case "moderate": {
      if (!session.joined || session.playerId === undefined || !adminPlayerIds.has(session.playerId)) {
        sendJson(socket, "error", { code: "unauthorized", message: "Admin authorization required" }, message.requestId); return;
      }
      const payload = message.payload as { playerId?: unknown; action?: unknown } | undefined;
      const playerId = typeof payload?.playerId === "string" ? payload.playerId : "";
      const action = payload?.action;
      if (!playerId || (action !== "mute" && action !== "unmute" && action !== "ban" && action !== "unban" && action !== "kick")) {
        sendJson(socket, "error", { code: "invalid_state", message: "Invalid moderation request" }, message.requestId); return;
      }
      if (action !== "kick") moderationStore.set(playerId, action);
      for (const [client, target] of sessions) if (target.playerId === playerId && client.readyState === WebSocket.OPEN && (action === "kick" || action === "ban")) client.close(4003, "Moderated");
      audit("moderation", { actor: session.playerId, playerId, action });
      break;
    }
    case "open_container": {
      if (!session.joined) { socket.close(1008, "Join is required"); return; }
      if (!requireLivingAction(socket, session, undefined, message.requestId)) return;
      const payload = (message.payload ?? {}) as { x?: unknown; y?: unknown; z?: unknown };
      if (![payload.x, payload.y, payload.z].every(Number.isInteger)) {
        sendJson(socket, "error", { code: "invalid_position", message: "Invalid container position" }, message.requestId); return;
      }
      const position = { x: payload.x as number, y: payload.y as number, z: payload.z as number };
      const blockId = (worldState.getResolvedVoxel(position) ?? 0) & 0xff;
      if (meteorEvent?.ownsChest(position) && !meteorEvent.canOpen(position)) {
        sendJson(socket, "error", { code: "invalid_state", message: "Meteor chest is unavailable" }, message.requestId); return;
      }
      if ((blockId !== 17 && blockId !== 15) || !isBlockInReach(session, position) ||
          !claimStore.canUse(session.playerId ?? "", position)) {
        sendJson(socket, "error", { code: "out_of_range", message: "Container is missing or out of reach" }, message.requestId); return;
      }
      const kind = blockId === 17 ? 3 : 4;
      if (kind === 4 && isFurnaceQuarantined(position)) {
        sendJson(socket, "error", { code: "persistence_failed", message: "Furnace is temporarily unavailable" }, message.requestId);
        return;
      }
      const container = kind === 3 ? worldState.blockEntities.ensureChest(position) : worldState.blockEntities.ensureFurnace(position);
      if (container instanceof ChestBlockEntity) {
        const overflow = container.takeMigrationOverflow();
        if (overflow.length > 0) {
          for (const item of overflow) spawnDrop(item.itemId, item.count, position, item.components);
          worldState.blockEntities.markChanged(position);
          await worldState.flushBlockEntities();
        }
      }
      const containerId = blockContainerId(position);
      session.openContainers.set(containerId, { position, kind });
      if (kind === 4) subscribeFurnaceViewer(socket, containerId);
      if (container instanceof FurnaceBlockEntity) furnaceTicks.activate(container);
      socket.send(createContainerSnapshotPacket(serverSequence, container.snapshot(), kind, containerId), { binary: true });
      if (container instanceof FurnaceBlockEntity) sendJson(socket, "furnace_state", furnaceStatePayload(container));
      sendJson(socket, "container_opened", { kind, id: containerId }, message.requestId);
      if (kind === 3) pushChestUiUpdate(socket, session, true);
      if (kind === 4) pushFurnaceUiUpdate(socket, session, true);
      if (kind === 3 && session.playerId !== undefined) {
        const raid = raidLootContext(claimStore.at(position), session.playerId, Date.now(), regionBreachMs);
        if (raid) analyticsEmitter.record("breached_container_opened", session.playerId, session.sessionId,
          { ...raid, container_id: containerId });
      }
      if (meteorEvent?.ownsChest(position) && session.playerId !== undefined) {
        const opened = session.meteorAnalytics.open(String(meteorEvent.activePayload()?.eventId ?? ""));
        if (opened) analyticsEmitter.record("meteor_chest_opened", session.playerId, session.sessionId, opened);
      }
      break;
    }
    case "use_door": {
      if (!session.joined || session.playerId === undefined) { socket.close(1008, "Join is required"); return; }
      if (!requireLivingAction(socket, session, undefined, message.requestId)) return;
      const payload = (message.payload ?? {}) as { x?: unknown; y?: unknown; z?: unknown };
      if (![payload.x, payload.y, payload.z].every(Number.isInteger)) {
        sendJson(socket, "error", { code: "invalid_position", message: "Invalid door position" }, message.requestId); return;
      }
      const position = { x: payload.x as number, y: payload.y as number, z: payload.z as number };
      const voxel = worldState.getResolvedVoxel(position) ?? 0;
      const state = doorState(voxel);
      const other = state === undefined ? undefined : pairedDoorPosition(position, state);
      const otherVoxel = other === undefined ? 0 : worldState.getResolvedVoxel(other) ?? 0;
      if (state === undefined || other === undefined || !validDoorPair(voxel, otherVoxel) ||
          !isBlockInReach(session, position) || !claimStore.canUse(session.playerId, position) ||
          !claimStore.canUse(session.playerId, other) || !canModifyBlock(session.lastAcceptedTransform!, position)) {
        sendJson(socket, "error", { code: "out_of_range", message: "Door cannot be used" }, message.requestId); return;
      }
      const changedVoxel = 49 | (toggledDoorState(state) << 8);
      const changedOther = 49 | (toggledDoorState(doorState(otherVoxel)!) << 8);
      worldState.set(position, changedVoxel);
      worldState.set(other, changedOther);
      dropStore.wakeNear(position.x, position.y, position.z);
      dropStore.wakeNear(other.x, other.y, other.z);
      queueBlockChanged(position, changedVoxel);
      queueBlockChanged(other, changedOther);
      sendJson(socket, "door_used", {}, message.requestId);
      break;
    }
    case "ui_resync": {
      if (!session.joined || !session.supportsPrimitiveUi) {
        sendJson(socket, "error", { code: "invalid_state", message: "UI is unavailable" }, message.requestId);
        break;
      }
      const state = serverUiState(session);
      session.lastSentUiState = state;
      sendJson(socket, "ui_state", state, message.requestId);
      break;
    }
    case "ui_action": {
      let actionPayload = message.payload;
      // Validate against the exact UI revision sent to this player. Domain handlers still
      // check current permissions and state before applying any action.
      const currentUiState = session.supportsPrimitiveUi
        ? session.lastSentUiState ?? serverUiState(session) : undefined;
      let primitiveAction = currentUiState
        ? resolvePrimitiveUiAction({
          windows: currentUiState.windows.filter(window => window.template === "primitive_canvas"),
          entryPoints: currentUiState.entryPoints,
          hudWidgets: currentUiState.hudWidgets,
        }, actionPayload, session.uiRevision) : undefined;
      const primitiveRequest = actionPayload as { windowId?: unknown } | undefined;
      if (primitiveRequest?.windowId === "shop.buy" && primitiveAction !== undefined &&
          primitiveAction !== "rejected") {
        if (primitiveAction.actionId === `shop.select.${primitiveAction.selection}`) {
          session.selectedShopItemKey = primitiveAction.selection;
          session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
          sendUiUpdate(socket, session, message.requestId);
          break;
        }
        if (primitiveAction.actionId === "shop.buy") {
          actionPayload = { windowId: "shop.buy", revision: session.uiRevision,
            actionId: "primary", selection: primitiveAction.selection };
          primitiveAction = undefined;
        }
      }
      if (primitiveRequest?.windowId === "shop.sell" && primitiveAction !== undefined &&
          primitiveAction !== "rejected") {
        if (primitiveAction.actionId === `buyer.select.${primitiveAction.selection}`) {
          session.selectedSellItemKey = primitiveAction.selection;
          session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
          sendUiUpdate(socket, session, message.requestId);
          break;
        }
        const transactionAction = primitiveAction.actionId === "buyer.sell_one" ? "primary"
          : primitiveAction.actionId === "buyer.sell_64" ? "secondary"
          : primitiveAction.actionId === "buyer.sell_all" ? "tertiary" : undefined;
        if (transactionAction !== undefined) {
          actionPayload = { windowId: "shop.sell", revision: session.uiRevision,
            actionId: transactionAction, selection: primitiveAction.selection };
          primitiveAction = undefined;
        }
      }
      if (primitiveAction !== undefined) {
        if (!session.joined || !session.gameplayReady || primitiveAction === "rejected") {
          sendJson(socket, "error", { code: "invalid_state", message: "Invalid or stale UI action" }, message.requestId);
          break;
        }
        const actionAt = Date.now();
        const minimumInterval = session.supportsPrimitiveUiV2 ? 150 : 500;
        if (session.lastPrimitiveUiActionAt !== undefined && actionAt - session.lastPrimitiveUiActionAt < minimumInterval) {
          sendJson(socket, "error", { code: "rate_limited", message: "UI action is rate limited" }, message.requestId);
          break;
        }
        session.lastPrimitiveUiActionAt = actionAt;
        if (primitiveAction.actionId.startsWith("rewarded.watch.")) {
          const campaignId = primitiveAction.actionId.slice("rewarded.watch.".length);
          const offer = session.rewardedAdOffers?.[campaignId];
          if (!onlineAdsEnabled || !session.supportsOnlineAds || session.lifeState !== "alive" ||
              primitiveRequest?.windowId !== "server.ad." + campaignId ||
              !rewardedAdCampaigns.has(campaignId) || offer === undefined ||
              offer.redeemedAt !== undefined || !session.inventory.canAdd(offer.itemId, offer.count) ||
              !session.onlineAds.offer("rewarded", offer.offerId, actionAt, campaignId)) {
            sendJson(socket, "error", { code: "invalid_state", message: "Reward offer is unavailable" }, message.requestId);
            break;
          }
          sendJson(socket, "ad_offer", { id: offer.offerId, placement: "rewarded",
            placementId: offer.placementId });
          if (session.playerId) analyticsEmitter.record("ad_offer_shown", session.playerId,
            session.sessionId, { placement: "rewarded", campaign_id: campaignId });
          session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
          sendUiUpdate(socket, session, message.requestId);
          break;
        }
        if (session.supportsPrimitiveUiV2) {
          const regionResult = performRegionUiV2Action(session.regionUi, session.playerId,
            primitiveAction.actionId, primitiveAction.selection, claimStore, knownPlayers.all());
          if (regionResult.kind === "rejected") {
            sendJson(socket, "error", { code: "invalid_state", message: "Region UI action is unavailable" }, message.requestId);
            break;
          }
          if (regionResult.kind === "handled") {
            session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
            sendUiUpdate(socket, session, message.requestId, regionResult.openWindowId);
            break;
          }
        }
        switch (primitiveAction.actionId) {
          case "refresh": break;
          case "shop.select":
            sendJson(socket, "error", { code: "invalid_state", message: "Shop selection is unavailable" }, message.requestId);
            break;
          case "region.status": {
            const owned = claimStore.all().filter(claim => claim.ownerId === session.playerId);
            const count = owned.length;
            sendPlayerNotice(socket, "region-status", `Ваших регионов: ${count}`,
              `Your regions: ${count}`);
            break;
          }
          default:
            sendJson(socket, "error", { code: "invalid_state", message: "UI action is not implemented" }, message.requestId);
            break;
        }
        if (primitiveAction.actionId === "refresh" || primitiveAction.actionId === "region.status") {
          session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
          sendUiUpdate(socket, session, message.requestId);
        }
        break;
      }
      if (isAccountRefreshUiAction(session, actionPayload)) {
        if (!session.centralAccountEligible || session.playerId === undefined) {
          sendJson(socket, "error", { code: "invalid_state", message: "Central account is unavailable for this session" }, message.requestId);
          return;
        }
        const now = Date.now();
        if (session.lastAccountRefreshAt !== undefined && now - session.lastAccountRefreshAt < 2_000) {
          sendJson(socket, "error", { code: "rate_limited", message: "Account refresh is rate limited" }, message.requestId);
          return;
        }
        session.lastAccountRefreshAt = now;
        session.accountSnapshot = await centralAccountProjection.resolve(session.playerId, true);
        session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
        sendUiUpdate(socket, session, message.requestId);
        break;
      }
      const actionWindow = (actionPayload as { windowId?: unknown } | undefined)?.windowId;
      const balanceBefore = session.coins;
      const selectionBefore = (actionPayload as { selection?: unknown } | undefined)?.selection;
      const listingBefore = typeof selectionBefore === "string" ? shopListingsById.get(selectionBefore) : undefined;
      const itemCountBefore = listingBefore === undefined ? 0 : session.inventory.count(listingBefore.itemId);
      const uiRuntime = serverUiRuntime(session);
      const result = performServerUiAction(uiRuntime, actionPayload, Date.now(), shopListingsById);
      if (result.kind === "rejected") {
        sendJson(socket, "error", { code: result.code, message: result.message }, message.requestId);
        return;
      }
      // The UI runtime is a snapshot; commit its currency before scheduling the player save.
      session.coins = result.coins;
      session.rubies = result.rubies;
      session.lastShopAt = uiRuntime.lastShopAt;
      inventoryChanged(socket, session, result.changes);
      session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
      sendUiUpdate(socket, session, message.requestId);
      audit("server_ui_action", { playerId: session.playerId, windowId: (actionPayload as { windowId?: unknown })?.windowId,
        listingId: result.listingId, mode: result.mode,
        coins: result.coins, rubies: result.rubies });
      if (session.playerId !== undefined) {
        if (result.mode === "sell") {
          const amount = listingBefore === undefined ? 0 : itemCountBefore - session.inventory.count(listingBefore.itemId);
          const earned = session.coins - balanceBefore;
          const event = result.listingId === "meteor_shard" ? "meteor_shard_sold" : "resource_sold";
          analyticsEmitter.record(event, session.playerId, session.sessionId,
            { resource_type: result.listingId, amount, money_received: earned });
        } else {
          const listing = shopListingsById.get(result.listingId);
          analyticsEmitter.record("item_bought", session.playerId, session.sessionId,
            { item_type: result.listingId, amount: listing?.count ?? 1, money_spent: balanceBefore - session.coins });
          if (result.listingId.startsWith("region_core")) analyticsEmitter.record("region_core_bought", session.playerId,
            session.sessionId, { price: balanceBefore - session.coins,
              tier: listing === undefined ? "unknown" : regionCoreTier(listing.itemId, listing.components) ?? "unknown" });
        }
      }
      break;
    }
    case "close_container": {
      if (!session.joined) { socket.close(1008, "Join is required"); return; }
      const payload = (message.payload ?? {}) as { id?: unknown };
      const containerId = Number.isInteger(payload.id) ? payload.id as number : 0;
      const closed = containerId === 0 ? undefined : session.openContainers.get(containerId);
      if (containerId !== 0) {
        session.openContainers.delete(containerId);
        if (closed?.kind === 4) unsubscribeFurnaceViewer(socket, containerId);
      }
      sendJson(socket, "container_closed", { containerKind: closed?.kind ?? 0, containerId }, message.requestId);
      if (closed?.kind === 3) pushChestUiUpdate(socket, session);
      if (closed?.kind === 4) pushFurnaceUiUpdate(socket, session);
      break;
    }
    default:
      sendJson(socket, "error", { message: `Unknown JSON message: ${message.type}` }, message.requestId);
      break;
  }
}

function sendInventoryChanges(socket: WebSocket, revision: number, changes: InventorySlotChange[]): void {
  for (const change of changes) {
    socket.send(createContainerSlotChangedPacket(
      serverSequence, revision, change.slot, change.itemId, change.count, change.components,
    ), { binary: true });
  }
}

async function issueRewardedOffersForSession(socket: WebSocket, session: ClientSession): Promise<void> {
  if (!onlineAdsEnabled || !session.supportsOnlineAds || session.playerId === undefined ||
      session.rewardStateBusy || socket.readyState !== WebSocket.OPEN) return;
  const previous = session.rewardedAdOffers ?? {};
  let proposed = previous;
  const now = Date.now();
  for (const campaign of rewardedAdCampaigns.values())
    proposed = issueRewardedAdOffer(proposed, campaign, now);
  if (proposed === previous) return;
  session.rewardStateBusy = true;
  try {
    await playerStateStore.save(session.playerId, { ...session, rewardedAdOffers: proposed,
      transform: session.lastAcceptedTransform! });
    session.rewardedAdOffers = proposed;
    if (session.joined && session.supportsPrimitiveUi && socket.readyState === WebSocket.OPEN) {
      session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
      sendUiUpdate(socket, session);
    }
  } finally {
    session.rewardStateBusy = false;
    if (session.joined) schedulePlayerState(session);
  }
}

async function persistPlayerState(session: ClientSession): Promise<void> {
  const started = performance.now();
  try {
    await savePersistentPlayer(playerStateStore, session);
    telemetry.recordPlayerSave(performance.now() - started, true);
  } catch (error) {
    telemetry.recordPlayerSave(performance.now() - started, false);
    throw error;
  }
}

async function persistFurnacePlayerState(session: ClientSession): Promise<void> {
  if (injectedFurnacePersistenceDelayMs > 0)
    await new Promise<void>(resolve => setTimeout(resolve, injectedFurnacePersistenceDelayMs));
  if (injectedFurnacePersistenceFailures > 0) {
    injectedFurnacePersistenceFailures--;
    throw new Error("injected furnace persistence failure");
  }
  await persistPlayerState(session);
}

async function savePlayerState(session: ClientSession): Promise<void> {
  if (session.rewardStateBusy) return;
  try { await persistPlayerState(session); }
  catch (error) { operationalLog.error("player_state_persist_failed", error, { playerId: session.playerId }); }
}

function inventoryChanged(socket: WebSocket, session: ClientSession, changes: InventorySlotChange[]): void {
  sendInventoryChanges(socket, session.inventory.Revision, changes);
  broadcastEntityEquipment(session);
  schedulePlayerState(session);
}

function schedulePlayerState(session: ClientSession): void {
  if (session.playerId === undefined || session.rewardStateBusy) return;
  const started = performance.now();
  const scheduled = schedulePersistentPlayer(playerStateStore, session);
  if (scheduled === undefined) return;
  void scheduled.then(
    () => telemetry.recordPlayerSave(performance.now() - started, true),
    error => {
      telemetry.recordPlayerSave(performance.now() - started, false);
      operationalLog.error("scheduled_player_state_persist_failed", error, { playerId: session.playerId });
    },
  );
}

function equipmentPacketFor(source: ClientSession, recipient: ClientSession): Buffer {
  const selected = source.inventory.selected();
  let glintFlags = 0;
  for (let slot = 0; slot < 4; slot++)
    if (hasEnchantmentGlint(source.equipment[slot]?.components)) glintFlags |= 1 << slot;
  if (hasEnchantmentGlint(selected.components)) glintFlags |= 1 << 4;
  return createEntityEquipmentPacket(++serverSequence, source.entityId, source.equipment,
    selected.itemId, recipient.supportsEquipmentGlint ? glintFlags : undefined);
}

const lastBroadcastEquipment = new WeakMap<ClientSession, string>();
function equipmentVisualSignature(session: ClientSession): string {
  const selected = session.inventory.selected();
  let glintFlags = 0;
  const armorIds: number[] = [];
  for (let slot = 0; slot < 4; slot++) {
    const armor = session.equipment[slot];
    armorIds.push(armor?.itemId ?? 0);
    if (hasEnchantmentGlint(armor?.components)) glintFlags |= 1 << slot;
  }
  if (hasEnchantmentGlint(selected.components)) glintFlags |= 1 << 4;
  return `${armorIds.join(",")}:${selected.itemId}:${glintFlags}`;
}

function broadcastEntityEquipment(session: ClientSession): void {
  const signature = equipmentVisualSignature(session);
  if (lastBroadcastEquipment.get(session) === signature) return;
  lastBroadcastEquipment.set(session, signature);
  let glintPacket: Buffer | undefined;
  let legacyPacket: Buffer | undefined;
  for (const [client, recipient] of sessions) {
    if (!recipient.joined || client.readyState !== WebSocket.OPEN) continue;
    const packet = recipient.supportsEquipmentGlint
      ? glintPacket ??= equipmentPacketFor(session, recipient)
      : legacyPacket ??= equipmentPacketFor(session, recipient);
    client.send(packet, { binary: true });
  }
}

function durableParticipant(): DurableItemParticipant<ClientSession> {
  return {
    applyPlayerState: applyPersistentPlayer,
    persistPlayer: persistPlayerState,
    ensureDrop: drop => {
      const result = dropStore.ensureDurableDrop(drop);
      if (result.created) broadcastDropSpawned(result.drop);
    },
    removeDrop: id => {
      if (dropStore.remove(id) !== undefined) broadcastDropRemoved(id);
    },
    flushDrops: () => dropStore.flush(),
  };
}

function durableChestParticipant(): DurableChestParticipant<ClientSession> {
  return {
    applyPlayerState: applyPersistentPlayer,
    persistPlayer: persistPlayerState,
    applyChest: (position, snapshot) => {
      const chest = worldState.blockEntities.ensureChest(position);
      chest.restoreSnapshot(snapshot);
      worldState.blockEntities.markChanged(position);
    },
    flushChests: () => worldState.flushBlockEntities(),
  };
}

function durableFurnaceParticipant(): DurableFurnaceParticipant<ClientSession> {
  return {
    applyPlayerState: applyPersistentPlayer,
    persistPlayer: persistFurnacePlayerState,
    applyFurnace: (position, snapshot, processing) => {
      const furnace = worldState.blockEntities.ensureFurnace(position);
      furnace.restoreSnapshot(snapshot, processing);
      worldState.blockEntities.markChanged(position);
    },
    flushFurnaces: () => worldState.flushBlockEntities(),
  };
}

function handleDeath(session: ClientSession, cause: "pvp" | "tnt", killerId?: string): void {
  if (session.lifeState !== "alive" || session.playerId === undefined) return;
  const now = Date.now(), position = session.lastAcceptedTransform ?? {
    x: playerSpawn.x, y: playerSpawn.y, z: playerSpawn.z,
  };
  const hadMeteorShard = session.inventory.snapshot().slots.some(item => isMeteorScrap(item.itemId, item.components));
  const checkpoint = captureSessionMutationCheckpoint(session);
  let transaction: DurableItemTransaction<DurableDeathPayload>;
  try {
    transaction = beginDurableMutation(durableItemJournal, () => {
      const result = applyDeath(session, now, 3000, deathDropPolicy);
      if (result === undefined) throw new Error("Death was no longer applicable");
      return { transaction: {
        id: randomUUID(), kind: "death", playerId: session.playerId!, createdAt: now,
        payload: {
          state: capturePersistentPlayer(session),
          drops: result.drops.map((drop, index) => ({
            itemId: drop.itemId, count: drop.count, components: drop.components,
            x: position.x + 0.5 + Math.sin(index * 2.4) * 0.15, y: position.y + 0.5,
            z: position.z + 0.5 + Math.cos(index * 2.4) * 0.15,
            createdAt: now, expiresAt: now + 300_000, pickupAllowedAt: now + 500, ownerEntityId: session.entityId,
            durableTransactionId: `${session.playerId}:${index}:${now}`,
          })),
        },
      }, result: undefined };
    }, () => restoreSessionMutationCheckpoint(session, checkpoint)).transaction;
  } catch (error) {
    operationalLog.error("durable_death_intent_failed", error, { playerId: session.playerId });
    return;
  }
  for (const drop of transaction.payload.drops) {
    const spawned = dropStore.ensureDurableDrop(drop);
    if (spawned.created) broadcastDropSpawned(spawned.drop);
  }
  void completeDurableDeath(durableItemJournal, transaction, session, durableParticipant()).catch(error =>
    operationalLog.error("durable_death_transaction_failed", error, { playerId: session.playerId, transactionId: transaction.id }));
  for (const [socket, owner] of sessions)
    if (owner === session) sendAuthoritativeInventorySnapshot(socket, session);
  broadcastEntityEquipment(session);
  const activeMeteor = meteorEvent?.activePayload();
  const meteorDistance = activeMeteor === undefined ? Number.POSITIVE_INFINITY :
    Math.hypot(position.x - Number(activeMeteor.x), position.z - Number(activeMeteor.z));
  const zone = isInSafeZone(position) ? "spawn_safe" : meteorDistance <= 64 ? "meteor" :
    claimStore.at({ x: Math.floor(position.x), y: Math.floor(position.y), z: Math.floor(position.z) }) ? "claim" : "wilderness";
  analyticsEmitter.record("death", session.playerId, session.sessionId, deathAnalyticsPayload({
    cause, killerId, victimId: session.playerId, hadMeteorShard,
    drops: transaction.payload.drops,
    sellPrice: drop => isMeteorScrap(drop.itemId, drop.components) ? meteorShardTraderListing.sellCoins :
      shopCatalog.find(listing => listing.itemId === drop.itemId && listing.sellCoins > 0)?.sellCoins ?? 0,
    zone, position, timeSinceJoinMs: session.interactionAnalytics.elapsedSinceReady(now),
  }));
  const shardDrops = transaction.payload.drops.filter(drop => isMeteorScrap(drop.itemId, drop.components));
  if (shardDrops.length > 0) analyticsEmitter.record("meteor_shard_dropped", session.playerId, session.sessionId,
    { amount: shardDrops.reduce((sum, drop) => sum + drop.count, 0) });
}

function chunkKey(x: number, z: number): string {
  return `${x},${z}`;
}

function queueBlockChanged(position: BlockPositionData, voxel: number): void {
  pendingBlockChanges.set(blockKey(position), {
    position: { ...position },
    voxel,
    chunk: chunkKey(Math.floor(position.x / 16), Math.floor(position.z / 16)),
  });
}

function broadcastDynamiteState(entity: DynamiteEntity): void {
  for (const [client, recipient] of sessions)
    if (recipient.joined && client.readyState === WebSocket.OPEN)
      sendJson(client, "dynamite_state", { dynamiteId: entity.id, positionX: entity.position.x,
        positionY: entity.position.y, positionZ: entity.position.z, fuseAt: entity.fuseAt,
        fuseDurationMs: entity.fuseDurationMs, serverTime: Date.now() });
}

function explodeDynamite(entity: DynamiteEntity, now: number): void {
  const center = entity.position;
  // Resolve every target against the same pre-destruction world snapshot.
  const explosionWorld: ExplosionWorld = {
    voxelAt: (position: BlockPositionData) => worldState.getResolvedVoxel(position),
    blockById: (id: number) => blocksById.get(id),
    isActiveClaimCore: (position: BlockPositionData) => claimStore.atCore(position) !== undefined,
  };
  const directlyDestroyed = calculateExplosion(explosionWorld, center, EXPLOSION_PROFILES[entity.tier]);
  for (const claim of claimStore.all()) {
    if (!isRegionCoreHit(explosionWorld, center, claim.center)) continue;
    const attacker = [...sessions.values()].find(value => value.entityId === entity.ownerEntityId);
    if (attacker?.playerId !== undefined &&
        (attacker.playerId === claim.ownerId || claim.memberIds.includes(attacker.playerId))) continue;
    const result = claimStore.damageCore(claim.center, attacker?.playerId,
      regionCoreDamage, now, regionBreachMs, raidCooldownMs);
    if (result.rejected || result.claim === undefined) {
      const raidWait = Math.max(0, (result.claim?.antiRaidUntil ?? now) - now);
      const message = result.claim?.breachedUntil && result.claim.breachedUntil > now
        ? "Регион уже прорван" : raidWait > 0
          ? `Ядро защищено от повторного рейда: ещё ${Math.ceil(raidWait / 60_000)} мин.`
          : "Ядро защищено от повторного рейда";
      const messageEn = result.claim?.breachedUntil && result.claim.breachedUntil > now
        ? "Region already breached" : raidWait > 0
          ? `Core is protected from another raid for ${Math.ceil(raidWait / 60_000)} more min.`
          : "Core is protected from another raid";
      for (const [client, session] of sessions)
        if (session.entityId === entity.ownerEntityId && client.readyState === WebSocket.OPEN)
          sendJson(client, "chat_message", { playerId: "server", entityId: 0, text: message,
            textI18n: { ru: message, en: messageEn }, sentAt: now });
      continue;
    }
    const remainingHp = result.claim.coreHp ?? 100;
    if (attacker?.playerId !== undefined) {
      analyticsEmitter.record("region_core_damaged", attacker.playerId, attacker.sessionId,
        { region_x: claim.center.x, region_y: claim.center.y, region_z: claim.center.z,
          target_owner: result.claim.ownerId, damage: regionCoreDamage, remaining_hp: remainingHp });
      if ((claim.coreHp ?? 100) >= REGION_CORE_MAX_HP)
        analyticsEmitter.record("raid_started", attacker.playerId, attacker.sessionId,
          { region_x: claim.center.x, region_z: claim.center.z, target_owner: result.claim.ownerId });
    }
    if (result.breached && attacker?.playerId !== undefined)
      analyticsEmitter.record("region_breached", attacker.playerId, attacker.sessionId,
        { region_x: claim.center.x, region_z: claim.center.z, owner_id: result.claim.ownerId });
    const breachMinutes = Math.ceil(regionBreachMs / 60_000);
    const damageText = `Ядро региона: ${remainingHp}/${REGION_CORE_MAX_HP} HP`;
    const damageTextEn = `Region Core: ${remainingHp}/${REGION_CORE_MAX_HP} HP`;
    const breachText = `Успех! Регион пробит, защита отключена на ${breachMinutes} минут.`;
    const breachTextEn = `Success! Region breached; protection is disabled for ${breachMinutes} minutes.`;
    for (const [client, session] of sessions)
      if ((session.playerId === result.claim.ownerId || session.entityId === entity.ownerEntityId) && client.readyState === WebSocket.OPEN)
        sendJson(client, "chat_message", result.breached
          ? { playerId: "server", entityId: 0, text: breachText, textI18n: { ru: breachText, en: breachTextEn },
            textColor: "#00FF00", sentAt: now }
          : { playerId: "server", entityId: 0, text: damageText, textI18n: { ru: damageText, en: damageTextEn },
            highlightText: `${remainingHp}/${REGION_CORE_MAX_HP} HP`, highlightColor: "#00FF00", sentAt: now });
  }
  for (const target of sessions.values()) {
    const transform = target.lastAcceptedTransform;
    if (!target.joined || target.lifeState !== "alive" || transform === undefined ||
        target.onlineAds.isProtected(now) || isInSafeZone(transform)) continue;
    const body = { x: transform.x, y: transform.y + 1, z: transform.z };
    const impact = calculateExplosionImpact(center, body, hasVoxelLineOfSight(center, body,
      (x, y, z) => (worldState.getResolvedVoxel({ x, y, z }) ?? 0) > 1));
    if (impact === undefined) continue;
    const armor = target.equipment.reduce((sum, slot) => sum + (itemsById.get(slot.itemId)?.armor ?? 0), 0);
    const protection = target.equipment.reduce((sum, slot) => sum +
      (itemsById.get(slot.itemId)?.armor !== undefined ?
        enchantmentLevel(slot.components, "minecraft:protection") : 0), 0);
    const damage = calculateMeleeDamage(impact.damage, armor, protection);
    target.health = Math.max(0, target.health - damage);
    target.lastDamagedAt = now;
    target.lastRegeneratedAt = now;
    const packet = createEntityDamagedPacket(++serverSequence, entity.ownerEntityId, target.entityId, damage,
      target.health, impact.knockbackX, impact.knockbackY, impact.knockbackZ);
    for (const [client, recipient] of sessions)
      if (recipient.joined && client.readyState === WebSocket.OPEN) client.send(packet, { binary: true });
    if (target.health === 0) handleDeath(target, "tnt",
      [...sessions.values()].find(value => value.entityId === entity.ownerEntityId)?.playerId);
  }
  const targets = new Map<string, BlockPositionData>();
  for (const position of directlyDestroyed) {
    if (!isWithinWorldBorder(position) || isBlockProtectedAtSpawn(position) || meteorEvent?.ownsStructure(position)) continue;
    targets.set(blockKey(position), position);
    const voxel = worldState.getResolvedVoxel(position) ?? 0;
    const state = doorState(voxel);
    if (state === undefined) continue;
    const paired = pairedDoorPosition(position, state);
    if (validDoorPair(voxel, worldState.getResolvedVoxel(paired) ?? 0))
      targets.set(blockKey(paired), paired);
  }
  const destroyed = [...targets.values()];
  for (const position of destroyed) {
    const protectedClaim = claimStore.at(position);
    if (protectedClaim !== undefined && !claimStore.canUse("", position)) continue;
    const blockId = (worldState.getResolvedVoxel(position) ?? 0) & 0xff;
    if (blockId <= 1) continue;
    const container = blockId === 17 ? worldState.blockEntities.getChest(position) :
      blockId === 15 ? worldState.blockEntities.getFurnace(position) : undefined;
    const contents = container?.slots.map(slot => ({ ...slot })) ?? [];
    if (claimCoreTier(blockId) !== undefined && claimStore.atCore(position) !== undefined) continue;
    worldState.set(position, 0); dropStore.wakeNear(position.x, position.y, position.z);
    if (blockId === 17 || blockId === 15) {
      if (container instanceof FurnaceBlockEntity) furnaceTicks.deactivate(container);
      worldState.blockEntities.remove(position);
      const containerId = blockContainerId(position);
      for (const [client, session] of sessions) {
        const open = session.openContainers.get(containerId);
        if (open === undefined || !session.openContainers.delete(containerId)) continue;
        if (open.kind === 4) unsubscribeFurnaceViewer(client, containerId);
        if (client.readyState === WebSocket.OPEN)
          sendJson(client, "container_closed", { containerKind: open.kind, containerId });
        if (open.kind === 3) pushChestUiUpdate(client, session);
        if (open.kind === 4) pushFurnaceUiUpdate(client, session);
      }
      for (const slot of contents) spawnDrop(slot.itemId, slot.count, position, slot.components);
    }
    queueBlockChanged(position, 0);
  }
  for (const [client, recipient] of sessions)
    if (recipient.joined && client.readyState === WebSocket.OPEN)
      sendJson(client, "dynamite_exploded", { dynamiteId: entity.id, positionX: center.x,
        positionY: center.y, positionZ: center.z });
  audit("dynamite_exploded", { entityId: entity.id, destroyedBlocks: destroyed.length });
}

function flushBlockChanges(): void {
  if (pendingBlockChanges.size === 0) return;
  const changes = [...pendingBlockChanges.values()];
  pendingBlockChanges.clear();
  const packets = new Map<string, Buffer>();
  for (const [socket, session] of sessions) {
    if (!session.joined || socket.readyState !== WebSocket.OPEN) continue;
    const selected: Array<{ position: BlockPositionData; voxel: number }> = [];
    let signature = "";
    for (let index = 0; index < changes.length; index++) {
      const change = changes[index];
      if (!session.activeChunks.has(change.chunk)) continue;
      selected.push(change);
      signature += `${index},`;
    }
    if (selected.length === 0) continue;
    let packet = packets.get(signature);
    if (packet === undefined) {
      packet = createBlockChangedBatchPacket(serverSequence, selected);
      packets.set(signature, packet);
      networkMetrics.sharedBlockBatchMisses++;
    } else networkMetrics.sharedBlockBatchHits++;
    socket.send(packet, { binary: true });
    networkMetrics.blockChangeBatchesSent++;
    networkMetrics.blockChangesSent += selected.length;
  }
}

function isPlayerVisibleTo(source: ClientSession, recipient: ClientSession): boolean {
  if (source.lastAcceptedTransform === undefined || recipient.lastAcceptedTransform === undefined) return false;

  const halfSizeBlocks = playerVisibilityDiameterChunks * 16 / 2;
  return Math.abs(source.lastAcceptedTransform.x - recipient.lastAcceptedTransform.x) <= halfSizeBlocks &&
    Math.abs(source.lastAcceptedTransform.z - recipient.lastAcceptedTransform.z) <= halfSizeBlocks;
}

const lastDropVisibilityScan = new WeakMap<ClientSession, { x: number; y: number; z: number; at: number }>();
function syncVisibleDrops(socket: WebSocket, session: ClientSession, force = false): void {
  const transform = session.lastAcceptedTransform;
  if (transform === undefined || socket.readyState !== WebSocket.OPEN) return;
  if (dropStore.size === 0 && session.visibleDrops.size === 0) return;
  const now = Date.now();
  const previous = lastDropVisibilityScan.get(session);
  if (!force && previous !== undefined && now - previous.at < 250 &&
      (transform.x - previous.x) ** 2 + (transform.y - previous.y) ** 2 +
      (transform.z - previous.z) ** 2 < 4) return;
  const started = performance.now();
  const next = new Set<number>();
  dropStore.forEachNearby(transform.x, transform.y, transform.z, dropVisibilityRadius, drop => {
    next.add(drop.id);
    if (session.visibleDrops.has(drop.id)) return;
    if (session.supportsDropChangeBatch) queueDropChange(session, { kind: "spawn", drop });
    else socket.send(createDropSpawnedPacket(++serverSequence, drop, session.supportsDropMotion), { binary: true });
  });
  for (const id of session.visibleDrops) {
    if (next.has(id)) continue;
    if (session.supportsDropChangeBatch) queueDropChange(session, { kind: "remove", id });
    else socket.send(createDropDespawnedPacket(++serverSequence, id), { binary: true });
  }
  session.visibleDrops = next;
  lastDropVisibilityScan.set(session, { x: transform.x, y: transform.y, z: transform.z, at: now });
  telemetry.recordDropVisibilityScan(performance.now() - started);
}

function densityReplicationDivisor(visiblePlayers: number): number {
  if (visiblePlayers > 100) return 5;
  if (visiblePlayers > 50) return 4;
  if (visiblePlayers > 20) return 3;
  return 1;
}

function replicationDivisor(source: ClientSession, recipient: ClientSession, visiblePlayers: number): number {
  const dx = source.lastAcceptedTransform!.x - recipient.lastAcceptedTransform!.x;
  const dz = source.lastAcceptedTransform!.z - recipient.lastAcceptedTransform!.z;
  const distanceSquared = dx * dx + dz * dz;
  const distanceDivisor = distanceSquared <= closeReplicationDistance * closeReplicationDistance ? 1 :
    distanceSquared <= mediumReplicationDistance * mediumReplicationDistance ? 2 : 4;
  return Math.max(distanceDivisor, densityReplicationDivisor(visiblePlayers));
}

function runNetworkTick(): void {
  const tickStarted = performance.now();
  serverSequence = (serverSequence + 1) >>> 0;
  flushDropChanges();
  flushBlockChanges();
  const recipients = [...sessions.entries()];
  const batchPackets = new Map<string, Buffer>();
  if (recipients.length === 0) {
    telemetry.recordNetworkTick(performance.now() - tickStarted);
    return;
  }
  if (recipientCursor >= recipients.length) recipientCursor = 0;
  let processed = 0;
  for (; processed < recipients.length; processed++) {
    const [recipientSocket, recipient] = recipients[(recipientCursor + processed) % recipients.length];
    if (!recipient.joined || recipient.lastAcceptedTransform === undefined || recipientSocket.readyState !== WebSocket.OPEN) continue;
    const activeMeteor = meteorEvent?.activePayload();
    if (activeMeteor && recipient.playerId) {
      const distance = Math.hypot(recipient.lastAcceptedTransform.x - Number(activeMeteor.x),
        recipient.lastAcceptedTransform.z - Number(activeMeteor.z));
      const arrived = recipient.meteorAnalytics.arrive(String(activeMeteor.eventId), distance,
        recipient.interactionAnalytics.elapsedSinceReady(Date.now()));
      if (arrived) analyticsEmitter.record("meteor_arrived", recipient.playerId, recipient.sessionId, arrived);
    }
    const states: Array<{ entityId: number; transform: PlayerTransformData }> = [];
    const stateVersions: Array<{ entityId: number; version: number }> = [];
    let firstEncounterSource: ClientSession | undefined;
    const candidates = new Set<number>();
    const bufferedBytes = recipientSocket.bufferedAmount;
    const visiblePlayerEstimate = recipient.visibleEntities.size;
    networkMetrics.maximumBufferedBytes = Math.max(networkMetrics.maximumBufferedBytes, bufferedBytes);
    const congested = bufferedBytes >= maximumSocketBacklogBytes;
    if (congested) networkMetrics.backpressureSkips++;
    playerSpatialIndex.forEachNearby(recipient.lastAcceptedTransform.x, recipient.lastAcceptedTransform.z, source => {
      if (!source.joined || source.lastAcceptedTransform === undefined) return;
      if (source === recipient) {
        const ownLastSentVersion = recipient.sentTransformVersions.get(source.entityId) ?? -1;
        if (!congested && ownLastSentVersion !== source.transformVersion) {
          const ownUrgent = source.urgentTransformVersion === source.transformVersion;
          const ownDivisor = densityReplicationDivisor(visiblePlayerEstimate);
          if (ownLastSentVersion < 0 || ownUrgent || serverSequence % ownDivisor === 0) {
            states.push({ entityId: source.entityId, transform: source.lastAcceptedTransform });
            stateVersions.push({ entityId: source.entityId, version: source.transformVersion });
          } else networkMetrics.cadenceDeferrals++;
        }
        return;
      }
      candidates.add(source.entityId);
      const wasVisible = recipient.visibleEntities.has(source.entityId);
      if (isPlayerVisibleTo(source, recipient)) {
        recipient.visibleEntities.add(source.entityId);
        const lastSentVersion = recipient.sentTransformVersions.get(source.entityId) ?? -1;
        if (lastSentVersion === source.transformVersion || congested) return;
        const divisor = replicationDivisor(source, recipient, visiblePlayerEstimate);
        const urgent = source.urgentTransformVersion === source.transformVersion;
        if (wasVisible && !urgent && serverSequence % divisor !== 0) {
          networkMetrics.cadenceDeferrals++;
          return;
        }
        states.push({ entityId: source.entityId, transform: source.lastAcceptedTransform });
        stateVersions.push({ entityId: source.entityId, version: source.transformVersion });
        if (lastSentVersion < 0 && firstEncounterSource === undefined &&
            source.lifeState === "alive" && recipient.lifeState === "alive") firstEncounterSource = source;
      } else if (recipient.visibleEntities.delete(source.entityId)) {
        recipient.sentTransformVersions.delete(source.entityId);
        recipientSocket.send(createPlayerDespawnPacket(serverSequence, source.entityId), { binary: true });
      }
    });
    for (const entityId of [...recipient.visibleEntities]) {
      if (candidates.has(entityId)) continue;
      recipient.visibleEntities.delete(entityId);
      recipient.sentTransformVersions.delete(entityId);
      recipientSocket.send(createPlayerDespawnPacket(serverSequence, entityId), { binary: true });
    }
    if (states.length > 0) {
      let signature = "";
      for (let index = 0; index < states.length; index++)
        signature += `${states[index].entityId}:${stateVersions[index].version},`;
      let packet = batchPackets.get(signature);
      if (packet === undefined) {
        packet = createPlayerStateBatchPacket(serverSequence, states);
        batchPackets.set(signature, packet);
        networkMetrics.sharedBatchMisses++;
      } else networkMetrics.sharedBatchHits++;
      recipientSocket.send(packet, { binary: true });
      if (firstEncounterSource?.playerId && recipient.playerId &&
          firstEncounterSource.lastAcceptedTransform && recipient.lastAcceptedTransform) {
        const sourcePosition = firstEncounterSource.lastAcceptedTransform;
        const recipientPosition = recipient.lastAcceptedTransform;
        const distance = Math.hypot(sourcePosition.x - recipientPosition.x,
          sourcePosition.y - recipientPosition.y, sourcePosition.z - recipientPosition.z);
        const ccu = [...sessions.values()].filter(value => value.joined && value.lifeState === "alive").length;
        const payload = recipient.interactionAnalytics.firstEncounter(firstEncounterSource.playerId, distance, ccu, Date.now());
        if (payload) analyticsEmitter.record("player_encountered", recipient.playerId, recipient.sessionId, payload);
      }
      for (const state of stateVersions) recipient.sentTransformVersions.set(state.entityId, state.version);
      networkMetrics.batchesSent++;
      networkMetrics.statesSent += states.length;
    }
    if (performance.now() - tickStarted >= networkTickBudgetMs && processed + 1 < recipients.length) {
      processed++;
      networkMetrics.budgetExhaustions++;
      break;
    }
  }
  recipientCursor = (recipientCursor + processed) % recipients.length;
  networkMetrics.recipientsProcessed += processed;
  networkMetrics.maximumTickDurationMs = Math.max(networkMetrics.maximumTickDurationMs, performance.now() - tickStarted);
  telemetry.recordNetworkTick(performance.now() - tickStarted);
}

const networkTick = setInterval(runNetworkTick, 1000 / serverTicksPerSecond);
let dropMotionTickNumber = 0;
const dropMotionTick = setInterval(() => {
  if (!acceptingPlayers) return;
  const started = performance.now();
  const solid = (x: number, y: number, z: number): boolean => {
    const id = (worldState.getResolvedVoxel({ x, y, z }) ?? 0) & 0xff;
    const category = blocksById.get(id)?.category;
    return id !== 0 && category !== "Plant" && category !== "Water" && category !== "Lava";
  };
  const { moved, stopped, merged, removed } = dropStore.step(solid);
  telemetry.recordDropPhysics(performance.now() - started);
  const fanoutStarted = performance.now();
  dropMotionTickNumber++;
  for (const change of merged) {
    broadcastDropRemoved(change.removedId);
    broadcastDropRemoved(change.survivor.id);
    broadcastDropSpawned(change.survivor);
  }
  for (const id of removed) broadcastDropRemoved(id);
  if (moved.length === 0 && stopped.length === 0) {
    telemetry.recordDropMotionFanout(performance.now() - fanoutStarted);
    telemetry.recordDropMotionTick(performance.now() - started);
    return;
  }
  const mergedIds = new Set(merged.flatMap(change => [change.removedId, change.survivor.id]));
  const byRecipient = new Map<ClientSession, typeof moved>();
  const nearMotionUpdate = dropMotionTickNumber % 5 === 0;
  const distantMotionUpdate = dropMotionTickNumber % 20 === 0;
  for (const drop of [...moved, ...stopped]) {
    if (mergedIds.has(drop.id)) continue;
    const final = drop.resting === true;
    // No moving drop can be transmitted on the intervening ticks. Avoid the
    // player-index walk altogether instead of rejecting every candidate.
    if (!final && !nearMotionUpdate) continue;
    const searchRadius = final || distantMotionUpdate ? dropVisibilityRadius : Math.min(32, dropVisibilityRadius);
    playerSpatialIndex.forEachWithinRadius(drop.x, drop.z, searchRadius, recipient => {
      if (!recipient.visibleDrops.has(drop.id)) return;
      if (!recipient.supportsDropMotion) {
        if (final || distantMotionUpdate) {
          const legacySocket = sessionSockets.get(recipient);
          if (legacySocket?.readyState === WebSocket.OPEN) {
            legacySocket.send(createDropDespawnedPacket(++serverSequence, drop.id), { binary: true });
            legacySocket.send(createDropSpawnedPacket(++serverSequence, drop), { binary: true });
          }
        }
        return;
      }
      const transform = recipient.lastAcceptedTransform;
      if (transform === undefined) return;
      const distanceSquared = (transform.x - drop.x) ** 2 + (transform.z - drop.z) ** 2;
      const divisor = distanceSquared < 32 * 32 ? 5 : 20;
      if (!final && dropMotionTickNumber % divisor !== 0) return;
      const entries = byRecipient.get(recipient) ?? [];
      entries.push(drop); byRecipient.set(recipient, entries);
    });
  }
  for (const [recipient, entries] of byRecipient) {
    const socket = sessionSockets.get(recipient);
    if (socket?.readyState !== WebSocket.OPEN) continue;
    const selected = socket.bufferedAmount > 256_000 ? entries.filter(drop => drop.resting) : entries;
    for (let index = 0; index < selected.length; index += 64)
      socket.send(createDropMotionBatchPacket(++serverSequence, selected.slice(index, index + 64)), { binary: true });
  }
  telemetry.recordDropMotionFanout(performance.now() - fanoutStarted);
  telemetry.recordDropMotionTick(performance.now() - started);
}, 1000 / serverTicksPerSecond);
const dynamiteTick = setInterval(() => {
  if (!acceptingPlayers) return;
  const now = Date.now();
  const detonated = dynamiteService.step(now);
  for (const entity of detonated) {
    try { explodeDynamite(entity, now); }
    catch (error) { operationalLog.error("dynamite_explosion_failed", error, { entityId: entity.id }); }
  }
}, 50);
const dropPickupTick = setInterval(() => {
  if (!acceptingPlayers) return;
  for (const [socket, session] of sessions)
    if (session.joined && socket.readyState === WebSocket.OPEN) pickupNearbyDrops(socket, session);
}, 50);
const dropCleanupTick = setInterval(() => {
  for (const id of dropStore.expire()) broadcastDropRemoved(id);
  for (const [socket, session] of sessions)
    if (session.joined && session.lastAcceptedTransform !== undefined) syncVisibleDrops(socket, session, true);
}, 1000);
const worldEventTick = setInterval(() => {
  if (!acceptingPlayers) return;
  void worldEvents.tick();
}, 1000);
const autoMineTick = setInterval(() => {
  if (!acceptingPlayers || autoMineSystem.mines.length === 0) return;
  void autoMineSystem.tick(Date.now(), refreshAutoMine).then(() =>
    updateAutoMineDisplays(Date.now())).catch(error =>
      operationalLog.error("auto_mine_refresh_failed", error));
}, 1000);
autoMineTick.unref();
const onlineAdsEnabled = process.env.ONLINE_ADS_ENABLED !== "0";
const interstitialWindowIds = new Set(["shop.buy", "shop.sell"]);
const primitiveUiPackTick = setInterval(() => {
  const packChanged = primitiveUiPack.refresh();
  if (!packChanged && !knownPlayersChanged) return;
  knownPlayersChanged = false;
  for (const [socket, session] of sessions) {
    if (!session.joined || !session.supportsPrimitiveUi ||
        (!packChanged && !session.supportsPrimitiveUiV2) || socket.readyState !== WebSocket.OPEN) continue;
    session.uiRevision = ((session.uiRevision + 1) >>> 0) || 1;
    sendUiUpdate(socket, session);
  }
}, 2000);
primitiveUiPackTick.unref();
const onlineInterstitialIntervalMs = positiveEnvironmentInteger(process.env.ONLINE_INTERSTITIAL_INTERVAL_MS, 120_000);
const onlineAdTick = setInterval(() => {
  if (!onlineAdsEnabled || !acceptingPlayers) return;
  const now = Date.now();
  for (const session of sessions.values()) {
    const protectedNow = session.onlineAds.isProtected(now);
    if (session.adProtectionActive && !protectedNow && session.lastAcceptedTransformAt !== undefined) {
      session.lastAcceptedTransformAt = now;
      session.movementBudget?.reset(now);
    }
    session.adProtectionActive = protectedNow;
  }
}, 1000);
onlineAdTick.unref();
const rewardedOfferTick = setInterval(() => {
  if (!onlineAdsEnabled || !acceptingPlayers) return;
  for (const [socket, session] of sessions) {
    if (!session.joined || !session.gameplayReady || socket.readyState !== WebSocket.OPEN) continue;
    void issueRewardedOffersForSession(socket, session).catch(error =>
      operationalLog.error("rewarded_offer_issue_failed", error, { playerId: session.playerId }));
  }
}, 60_000);
rewardedOfferTick.unref();
const raidStateTick = setInterval(() => {
  for (const event of claimStore.tickRaid(Date.now(), regionCoreRecoveryMs)) {
    const claim = event.claim;
    const text = event.kind === "breach_ended"
      ? "Прорыв завершён: защита региона восстановлена. Началась защита от повторного рейда."
      : "Region Core восстановился до 100 HP.";
    const textEn = event.kind === "breach_ended"
      ? "Breach ended: region protection restored. Raid cooldown started."
      : "Region Core recovered to 100 HP.";
    for (const [client, session] of sessions)
      if (session.playerId === claim.ownerId && client.readyState === WebSocket.OPEN)
        sendJson(client, "chat_message", { playerId: "server", entityId: 0, text,
          textI18n: { ru: text, en: textEn }, sentAt: Date.now() });
    if (event.kind === "breach_ended") analyticsEmitter.record("breach_ended", claim.ownerId,
      [...sessions.values()].find(session => session.playerId === claim.ownerId)?.sessionId ?? randomUUID(),
      { x: claim.center.x, y: claim.center.y, z: claim.center.z, anti_raid_until: claim.antiRaidUntil ?? 0 });
  }
}, 1000);
raidStateTick.unref();
const respawnTick = setInterval(() => {
  const now = Date.now();
  for (const session of sessions.values()) {
    if (!session.joined || !applyRespawnIfEligible(session, now)) continue;
    session.saturation = 20;
    session.activeFoodUse = undefined;
    session.lastAcceptedTransform = { ...(session.lastAcceptedTransform ?? { clientTick: 0, yaw: 0, pitch: 0, flags: 0 }),
      x: playerSpawn.x, y: playerSpawn.y, z: playerSpawn.z, velocityX: 0, velocityY: 0, velocityZ: 0 };
    session.lastAcceptedTransformAt = now;
    session.movementBudget?.reset(now);
    session.transformVersion++;
    session.urgentTransformVersion = session.transformVersion;
    session.pendingTeleport = { x: playerSpawn.x, y: playerSpawn.y, z: playerSpawn.z, until: now + 5_000 };
    session.zoneEntries.update(session.lastAcceptedTransform);
    playerSpatialIndex.update(session, session.lastAcceptedTransform.x, session.lastAcceptedTransform.z);
    void savePlayerState(session);
    const respawn = createEntityRespawnedPacket(++serverSequence, session.entityId, session.lastAcceptedTransform.x,
      session.lastAcceptedTransform.y, session.lastAcceptedTransform.z, session.health);
    for (const [client, recipient] of sessions)
      if (recipient.joined && client.readyState === WebSocket.OPEN) client.send(respawn, { binary: true });
    const ownSocket = [...sessions].find(([, candidate]) => candidate === session)?.[0];
    if (ownSocket !== undefined) updateMeteorBuyerItem(ownSocket, session);
    if (ownSocket !== undefined) sendAuthoritativePosition(ownSocket, session);
    if (ownSocket !== undefined && ownSocket.readyState === WebSocket.OPEN)
      ownSocket.send(createSaturationStatePacket(++serverSequence, session.saturation), { binary: true });
  }
}, 250);

// Health and saturation are authoritative online. Saturation pays for the fast
// two-second cadence; once empty, recovery continues at the four-second cadence.
const healthTick = setInterval(() => {
  const now = Date.now();
  for (const session of sessions.values()) {
    if (!session.joined || !applyRegenerationIfEligible(session, now)) continue;
    schedulePlayerState(session);
    const packet = createEntityHealthPacket(++serverSequence, session.entityId, session.health);
    for (const [client, recipient] of sessions)
      if (recipient.joined && client.readyState === WebSocket.OPEN) client.send(packet, { binary: true });
    const owner = sessionSockets.get(session);
    if (owner !== undefined && owner.readyState === WebSocket.OPEN)
      owner.send(createSaturationStatePacket(++serverSequence, session.saturation), { binary: true });
  }
}, 250);

const analyticsHeartbeatTick = setInterval(() => {
  for (const session of sessions.values())
    if (session.joined && session.playerId !== undefined)
      analyticsEmitter.record("session_heartbeat", session.playerId, session.sessionId);
}, 60_000);
analyticsHeartbeatTick.unref();

const furnaceTick = setInterval(() => {
  if (!acceptingPlayers) return;
  const started = performance.now();
  let completedSmelts = 0;
  void furnaceTicks.tick(performance.now(), (furnace, operation) => furnaceOperations.run(furnace.position, operation),
    (furnace, slotsChanged, completed) => { completedSmelts += completed; broadcastFurnaceUpdate(furnace, slotsChanged); }).then(() => telemetry.recordFurnaceTick(performance.now() - started, completedSmelts),
    error => operationalLog.error("furnace_tick_failed", error));
}, 250);

if (process.env.ENABLE_SERVER_METRICS === "1") {
  const loopDelay = monitorEventLoopDelay({ resolution: 10 });
  loopDelay.enable();
  let previousCpu = process.cpuUsage();
  let previousTime = process.hrtime.bigint();
  setInterval(() => {
    const now = process.hrtime.bigint();
    const cpu = process.cpuUsage(previousCpu);
    const elapsedMicros = Number(now - previousTime) / 1000;
    previousCpu = process.cpuUsage();
    previousTime = now;
    const memory = process.memoryUsage();
    const intervalTelemetry = telemetry.snapshotAndReset();
    const analyticsMetrics = analyticsEmitter.snapshotMetricsAndReset();
    const intervalNetworkMetrics = networkMetrics;
    networkMetrics = {
      batchesSent: 0, statesSent: 0, backpressureSkips: 0, cadenceDeferrals: 0,
      maximumBufferedBytes: 0, recipientsProcessed: 0, budgetExhaustions: 0, maximumTickDurationMs: 0,
      sharedBatchHits: 0, sharedBatchMisses: 0,
      blockChangeBatchesSent: 0, blockChangesSent: 0,
      sharedBlockBatchHits: 0, sharedBlockBatchMisses: 0,
    };
    console.log(JSON.stringify({
      metric: "server",
      ...analyticsMetrics,
      sessions: sessions.size,
      cpuPercent: (cpu.user + cpu.system) / elapsedMicros * 100,
      rssMb: memory.rss / 1048576,
      heapMb: memory.heapUsed / 1048576,
      eventLoopP95Ms: loopDelay.percentile(95) / 1e6,
      eventLoopMaxMs: loopDelay.max / 1e6,
      activeDrops: dropStore.all().length,
      activeFurnaces: furnaceTicks.activeCount,
      furnaceOperationQueueDepth: furnaceOperations.activeFurnaceCount,
      furnaceOperationQueueActiveKeys: furnaceOperations.activeFurnaceCount,
      furnaceViewerSubscriptions: [...furnaceViewers.values()].reduce((total, viewers) => total + viewers.size, 0),
      quarantinedFurnaces: quarantinedFurnaces.size,
      furnaceProgressPersistenceEntries: furnaceProgressPersistedAt.size,
      blockContainerHandlesReserved: blockContainerHandles.reservedCount,
      blockContainerHandleCollisionsResolved: blockContainerHandles.collisionCount,
      blockContainerHandleAllocationFailures: blockContainerHandles.allocationFailureCount,
      encodedChunkCacheEntries: encodedChunkCache.size,
      playerSaveAverageMs: intervalTelemetry.playerSaveCount === 0 ? 0 :
        intervalTelemetry.playerSaveTotalMs / intervalTelemetry.playerSaveCount,
      networkTickAverageMs: intervalTelemetry.networkTickCount === 0 ? 0 :
        intervalTelemetry.networkTickTotalMs / intervalTelemetry.networkTickCount,
      furnaceTickAverageMs: intervalTelemetry.furnaceTickCount === 0 ? 0 :
        intervalTelemetry.furnaceTickTotalMs / intervalTelemetry.furnaceTickCount,
      ...intervalTelemetry,
      ...intervalNetworkMetrics,
    }));
    loopDelay.reset();
  }, 1000).unref();
}

function blockKey(position: BlockPositionData): string {
  return `${position.x},${position.y},${position.z}`;
}

function sameBlock(a: BlockPositionData, b: BlockPositionData): boolean {
  return a.x === b.x && a.y === b.y && a.z === b.z;
}

function isBlockInReach(session: ClientSession, position: BlockPositionData): boolean {
  const transform = session.lastAcceptedTransform;
  if (transform === undefined) return false;

  const dx = position.x + 0.5 - transform.x;
  const dy = position.y + 0.5 - (transform.y + 1.62);
  const dz = position.z + 0.5 - transform.z;
  return dx * dx + dy * dy + dz * dz <= 8.5 * 8.5;
}

function blockIntersectsPlayer(position: BlockPositionData): boolean {
  const bodies: PlayerTransformData[] = [];
  playerSpatialIndex.forEachNearby(position.x + .5, position.z + .5, candidate => {
    if (candidate.joined && candidate.lastAcceptedTransform !== undefined)
      bodies.push(candidate.lastAcceptedTransform);
  });
  return blockIntersectsAnyPlayer(position, bodies);
}

function blockActionDependencies(session: ClientSession, action: "break" | "place" = "break"): BlockActionDependencies {
  const notify = (key: string, text: string, textEn: string): void => {
    const socket = sessionSockets.get(session);
    if (socket !== undefined) sendPlayerNotice(socket, key, text, textEn);
  };
  const claimTouchesSpawnProtection = (center: BlockPositionData, radius: number): boolean => {
    const exclusionRadius = worldPolicy.claimExclusionRadius ?? 160;
    if ((center.x - worldPolicy.spawnX) ** 2 + (center.z - worldPolicy.spawnZ) ** 2 <= exclusionRadius ** 2)
      return true;
    const closestX = Math.max(center.x - radius, Math.min(worldPolicy.spawnX, center.x + radius));
    const closestZ = Math.max(center.z - radius, Math.min(worldPolicy.spawnZ, center.z + radius));
    return isBlockProtectedAtSpawn({ x: closestX, z: closestZ });
  };
  return {
    getVoxel: position => worldState.getResolvedVoxel(position),
    setVoxel: (position, voxel) => { worldState.set(position, voxel); dropStore.wakeNear(position.x, position.y, position.z); },
    getBlock: id => blocksById.get(id),
    getItem: id => itemsById.get(id),
    canModify: (transform, position) => {
      const mineBreak = action === "break" && autoMineSystem.containsBlock(position);
      const allowedBySpawn = mineBreak
        ? isWithinWorldBorder(transform) && isWithinWorldBorder(position)
        : canModifyBlock(transform, position);
      if (!allowedBySpawn || !claimStore.canUse(session.playerId ?? "", position) ||
          meteorEvent?.ownsStructure(position) || dynamiteService.occupies(position)) return false;
      const blockId = (worldState.getResolvedVoxel(position) ?? 0) & 0xff;
      const coreClaim = claimStore.atCore(position);
      return claimCoreTier(blockId) === undefined || coreClaim === undefined ||
        claimStore.canBreakCore(session.playerId ?? "", position);
    },
    isInReach: position => isBlockInReach(session, position),
    intersectsPlayer: blockIntersectsPlayer,
    ensureChest: position => { worldState.blockEntities.ensureChest(position); },
    takeChest: position => worldState.blockEntities.getChest(position)?.slots.map(slot => ({ ...slot })),
    removeChest: position => { worldState.blockEntities.remove(position); },
    ensureFurnace: position => { worldState.blockEntities.ensureFurnace(position); },
    takeFurnace: position => worldState.blockEntities.getFurnace(position)?.slots.map(slot => ({ ...slot })),
    removeFurnace: position => {
      const furnace = worldState.blockEntities.getFurnace(position);
      if (furnace !== undefined) furnaceTicks.deactivate(furnace);
      worldState.blockEntities.remove(position);
    },
    resolveLoot: voxel => resolveBlockLoot(voxel).map(drop => ({ itemId: drop.itemId, count: drop.count })),
    reservePlacement: (position, voxel, selected) => {
      if (!isRegionCore(selected.itemId, selected.components)) return true;
      const tier = regionCoreTier(selected.itemId, selected.components);
      if (tier === undefined || session.playerId === undefined) return false;
      const radius = claimRadius(tier);
      if (!canPlaceClaim(position, radius)) {
        if (claimTouchesSpawnProtection(position, radius))
          notify("claim-spawn",
            "Приват нельзя установить в защищённой зоне спауна.",
            "A region cannot be placed in the protected spawn area.");
        return false;
      }
      if (meteorEvent?.overlapsClaim(position, radius)) {
        notify("claim-event",
          "Приват пересекается с территорией события.", "The region overlaps an event area.");
        return false;
      }
      const created = claimStore.create({ center: position, tier, ownerId: session.playerId, memberIds: [] });
      if (created === "overlap")
        notify("claim-overlap",
          "Новый приват пересекается с уже установленным регионом.", "The new region overlaps an existing region.");
      else if (created === "owner_limit")
        notify("claim-limit",
          "Достигнут лимит собственных приватов.", "You have reached the limit for owned regions.");
      else if (created === "raid_cooldown")
        notify("claim-cooldown",
          "Здесь пока нельзя установить новый приват после рейда.",
          "A new region cannot be placed here yet after a raid.");
      return created === "created";
    },
    cancelReservedPlacement: (position, voxel, selected) => {
      if (isRegionCore(selected.itemId, selected.components) && session.playerId !== undefined)
        claimStore.remove(session.playerId, position);
    },
  };
}

function pickupNearbyDrops(socket: WebSocket, session: ClientSession): void {
  const transform = session.lastAcceptedTransform;
  if (transform === undefined || session.lifeState !== "alive") return;
  const started = performance.now();
  for (const drop of dropStore.nearby(transform.x, transform.y + .9, transform.z, 2.6)) {
        if (!withinDropPickupBox(transform, drop)) continue;
        if (!dropStore.canPickup(drop, session.entityId)) continue;
        if (session.playerId === undefined || !session.inventory.canAdd(drop.itemId, drop.count, drop.components)) continue;
        const checkpoint = captureSessionMutationCheckpoint(session);
        let prepared: { transaction: DurableItemTransaction<DurablePickupPayload>; result: InventorySlotChange[] | null };
        try {
          prepared = beginDurableMutation(durableItemJournal, () => {
            const changes = session.inventory.add(drop.itemId, drop.count, drop.components);
            if (changes === null) throw new Error("Pickup inventory changed before durable intent");
            return { transaction: {
              id: randomUUID(), kind: "pickup", playerId: session.playerId!, createdAt: Date.now(),
              payload: { state: capturePersistentPlayer(session), removedDropId: drop.id },
            }, result: changes };
          }, () => restoreSessionMutationCheckpoint(session, checkpoint));
        } catch (error) {
          operationalLog.error("durable_pickup_intent_failed", error, { playerId: session.playerId, dropId: drop.id });
          continue;
        }
        if (dropStore.remove(drop.id) === undefined) continue;
        inventoryChanged(socket, session, prepared.result!);
        broadcastDropPickedUp(drop.id, session.entityId, drop);
        broadcastDropRemoved(drop.id);
        void completeDurablePickup(durableItemJournal, prepared.transaction, session, durableParticipant()).catch(error =>
          operationalLog.error("durable_pickup_transaction_failed", error, { playerId: session.playerId, transactionId: prepared.transaction.id }));
        if (isMeteorScrap(drop.itemId, drop.components) && session.playerId !== undefined)
          analyticsEmitter.record("meteor_shard_picked_up", session.playerId, session.sessionId, { amount: drop.count });
      }
  telemetry.recordDropPickupScan(performance.now() - started);
}

async function handleBinary(socket: WebSocket, session: ClientSession, data: Buffer): Promise<void> {
  const header = readBinaryHeader(data);
  if (header === null) {
    sendJson(socket, "error", { code: "invalid_binary_packet", message: "Invalid binary packet header" });
    return;
  }
  if (header.version !== PROTOCOL_VERSION) {
    sendJson(socket, "error", {
      code: "unsupported_protocol_version",
      message: `Unsupported protocol version: ${header.version}`,
      expectedVersion: PROTOCOL_VERSION,
    });
    return;
  }

  const isBlockMutation = header.opcode >= BinaryOpcode.StartBreaking &&
    header.opcode <= BinaryOpcode.PlaceBlock;
  if (isBlockMutation && session.lastBlockActionSequence !== undefined &&
      !isNewerSequence(header.sequence, session.lastBlockActionSequence)) {
    sendJson(socket, "error", {
      code: "conflict",
      opcode: header.opcode,
      message: "Stale or duplicate block action",
    }, header.sequence);
    return;
  }
  if (isBlockMutation) session.lastBlockActionSequence = header.sequence;

  if (session.joined && session.lifeState !== "alive" && header.opcode !== BinaryOpcode.Ping) {
    sendJson(socket, "error", { code: "dead", opcode: header.opcode, message: "Player is awaiting respawn" }, header.sequence);
    return;
  }
  if (session.onlineAds.isProtected(Date.now()) && header.opcode !== BinaryOpcode.Ping) {
    if (header.opcode === BinaryOpcode.PlayerTransform) sendAuthoritativePosition(socket, session);
    else sendJson(socket, "error", { code: "invalid_state", opcode: header.opcode,
      message: "Gameplay is paused during an advertisement" }, header.sequence);
    return;
  }

  switch (header.opcode) {
    case BinaryOpcode.Ping: {
      const payloadLength = data.length - BINARY_HEADER_SIZE;
      const pong = createBinaryPacket(BinaryOpcode.Pong, header.sequence, payloadLength);
      data.copy(pong, BINARY_HEADER_SIZE, BINARY_HEADER_SIZE);
      socket.send(pong, { binary: true });
      break;
    }
    case BinaryOpcode.PlayerTransform: {
      if (!session.joined) {
        socket.close(1008, "Join is required");
        return;
      }

      const transform = readPlayerTransform(data);
      const now = Date.now();
      if (transform !== null && session.pendingTeleport !== undefined) {
        if (now >= session.pendingTeleport.until ||
            Math.hypot(transform.x - session.pendingTeleport.x, transform.y - session.pendingTeleport.y,
              transform.z - session.pendingTeleport.z) <= 8) session.pendingTeleport = undefined;
        else { sendAuthoritativePosition(socket, session); return; }
      }
      session.movementBudget ??= new MovementTimeBudget(session.lastAcceptedTransformAt ?? now);
      if (transform === null || !isWithinWorldBorder(transform) || !session.movementBudget.tryAccept(
        session.lastAcceptedTransform, transform, now,
      )) {
        telemetry.recordTransformRejected();
        audit("movement_rejected", { playerId: session.playerId, entityId: session.entityId, reason:
          transform === null ? "malformed" : !isWithinWorldBorder(transform) ? "world_border" : "movement_budget" });
        sendJson(socket, "error", { code: "out_of_range", opcode: BinaryOpcode.PlayerTransform, message: "Rejected player transform" });
        sendAuthoritativePosition(socket, session);
        return;
      }

      const previousTransform = session.lastAcceptedTransform;
      telemetry.recordTransformAccepted();
      session.lastAcceptedTransform = transform;
      session.lastAcceptedTransformAt = now;
      session.transformVersion++;
      if (previousTransform === undefined) {
        session.urgentTransformVersion = session.transformVersion;
      } else {
        const dx = transform.x - previousTransform.x;
        const dy = transform.y - previousTransform.y;
        const dz = transform.z - previousTransform.z;
        // Animation starts/stops must reach nearby players promptly even when
        // the actor is stationary or density cadence would defer the snapshot.
        if (dx * dx + dy * dy + dz * dz >= 4 ||
            ((transform.flags ^ previousTransform.flags) & 0x0c) !== 0)
          session.urgentTransformVersion = session.transformVersion;
      }
      playerSpatialIndex.update(session, transform.x, transform.z);
      const enteredZones = session.zoneEntries.update(transform);
      if (enteredZones.some(zone => handleZoneEntry(socket, session, zone, now))) return;
      updateMeteorBuyerItem(socket, session);
      syncVisibleDrops(socket, session);
      pickupNearbyDrops(socket, session);
      if (verboseGameplayLogs && transform.clientTick === 1) {
        console.log(
          `First transform from entity ${session.entityId}: ` +
          `${transform.x.toFixed(2)}, ${transform.y.toFixed(2)}, ${transform.z.toFixed(2)}`,
        );
      }
      break;
    }
    case BinaryOpcode.StartBreaking: {
      const requestedPosition = readBlockPosition(data);
      const result = startBreaking(session, requestedPosition, Date.now(), blockActionDependencies(session));
      if (result.kind === "rejected") {
        sendJson(socket, "error", { code: result.code, opcode: BinaryOpcode.StartBreaking, message: result.message });
        if (requestedPosition !== null && isBlockProtectedAtSpawn(requestedPosition) &&
            !autoMineSystem.containsBlock(requestedPosition) &&
            (worldState.getResolvedVoxel(requestedPosition) ?? 0) > 1 && isBlockInReach(session, requestedPosition))
          sendPlayerNotice(socket, "spawn-blocking",
            "Установка и поломка блоков запрещены на территории спауна.",
            "Placing and breaking blocks are disabled in the spawn area.");
        // A held attack can target a block while the player is moving or jumping
        // between transform packets. Reject that break without snapping the player
        // back to the last accepted transform; movement packets reconcile movement.
      }
      if (!session.joined) socket.close(1008, "Join is required");
      break;
    }
    case BinaryOpcode.CancelBreaking: {
      cancelBreaking(session, readBlockPosition(data));
      break;
    }
    case BinaryOpcode.CompleteBreaking: {
      const requestedPosition = readBlockPosition(data);
      const activeBreak = session.activeBreak;
      const queuePosition = activeBreak !== undefined && requestedPosition !== null &&
        activeBreak.position.x === requestedPosition.x && activeBreak.position.y === requestedPosition.y &&
        activeBreak.position.z === requestedPosition.z && activeBreak.expectedVoxel % 256 === 15
        ? { ...activeBreak.position } : undefined;
      const executeBreak = async (): Promise<void> => {
      if (queuePosition !== undefined && isFurnaceQuarantined(queuePosition)) {
        sendJson(socket, "error", { code: "persistence_failed", opcode: BinaryOpcode.CompleteBreaking, message: "Furnace is temporarily unavailable" }, header.sequence);
        return;
      }
      const result = prepareBreaking(session, requestedPosition, Date.now(), blockActionDependencies(session));
      if (result.kind === "rejected") {
        sendJson(socket, "error", { code: result.code, opcode: BinaryOpcode.CompleteBreaking, message: result.message }, header.sequence);
        if (requestedPosition !== null && isBlockProtectedAtSpawn(requestedPosition) &&
            !autoMineSystem.containsBlock(requestedPosition) &&
            (worldState.getResolvedVoxel(requestedPosition) ?? 0) > 1 && isBlockInReach(session, requestedPosition))
          sendPlayerNotice(socket, "spawn-blocking",
            "Установка и поломка блоков запрещены на территории спауна.",
            "Placing and breaking blocks are disabled in the spawn area.");
        return;
      }
      if (result.kind === "broken") {
        if (result.furnaceBroken) {
          const now = Date.now();
          const transaction: DurableItemTransaction<DurableFurnaceDestroyPayload> = {
            id: randomUUID(), kind: "furnace_destroy", playerId: session.playerId ?? "world", createdAt: now,
            payload: { position: { ...result.position }, drops: result.drops.filter(drop => drop.itemId > 0 && drop.count > 0)
              .map((drop, index) => ({ itemId: drop.itemId, count: drop.count, components: drop.components,
                x: result.position.x + 0.5 + Math.sin(index * 2.4) * 0.15, y: result.position.y + 0.5,
                z: result.position.z + 0.5 + Math.cos(index * 2.4) * 0.15,
                createdAt: now, expiresAt: now + 300_000, pickupAllowedAt: now + 500,
                durableTransactionId: "" })) },
          };
          // Replace placeholder IDs after the transaction id is allocated; IDs
          // are stored in the intent and make replayed drop creation exactly-once.
          transaction.payload.drops.forEach((drop, index) => { drop.durableTransactionId = `${transaction.id}:${index}`; });
          try { durableItemJournal.begin(transaction); }
          catch (error) {
            operationalLog.error("durable_furnace_destroy_intent_failed", error, { position: result.position });
            sendJson(socket, "error", { code: "persistence_failed", opcode: BinaryOpcode.CompleteBreaking, message: "Furnace destruction could not be persisted" }, header.sequence);
            return;
          }
          applyPreparedBreak(session, result, blockActionDependencies(session));
          try {
            await completeDurableFurnaceDestroy(durableItemJournal, transaction, durableFurnaceDestroyParticipant());
          } catch (error) {
            telemetry.recordFurnacePersistenceFailure();
            telemetry.recordFurnaceRecovery(false, true);
            // The intent remains in the journal for startup replay. Keep this
            // position fail-closed for the remainder of this process instead
            // of allowing an unresolved destroy to race a replacement furnace.
            quarantineFurnace(result.position, "durable_furnace_destroy_resolution_failed");
            operationalLog.error("durable_furnace_destroy_failed", error, { transactionId: transaction.id, position: result.position });
            sendJson(socket, "error", { code: "persistence_failed", opcode: BinaryOpcode.CompleteBreaking,
              applied: true, message: "Furnace destruction is pending recovery" }, header.sequence);
            return;
          }
        } else {
          applyPreparedBreak(session, result, blockActionDependencies(session));
          if (claimCoreTier(result.voxel & 0xff) !== undefined && session.playerId !== undefined &&
              claimStore.remove(session.playerId, result.position))
            pushRegionUiUpdate(session.playerId);
        }
        if (result.chestBroken || result.furnaceBroken) {
          const containerId = blockContainerId(result.position);
        for (const [client, recipient] of sessions) {
          const open = recipient.openContainers.get(containerId);
          if (open === undefined || !recipient.openContainers.delete(containerId)) continue;
          if (open.kind === 4) unsubscribeFurnaceViewer(client, containerId);
          if (client.readyState !== WebSocket.OPEN) continue;
          sendJson(client, "container_closed", { containerKind: open.kind, containerId });
          if (open.kind === 3) pushChestUiUpdate(client, recipient);
          if (open.kind === 4) pushFurnaceUiUpdate(client, recipient);
        }
        }
        if (!result.furnaceBroken)
          for (const drop of result.drops) spawnDrop(drop.itemId, drop.count, result.position, drop.components);
        if (session.playerId !== undefined)
          for (const drop of result.drops)
            if ([1802, 1803, 1804, 1805].includes(drop.itemId))
              analyticsEmitter.record("resource_mined", session.playerId, session.sessionId,
                { resource_type: drop.itemId, amount: drop.count });
        queueBlockChanged(result.position, 0);
        if (result.pairedDoor !== undefined) queueBlockChanged(result.pairedDoor, 0);
        if (verboseGameplayLogs) console.log(`Entity ${session.entityId} broke block ${blockKey(result.position)}`);
      }
      };
      if (queuePosition !== undefined) await furnaceOperations.run(queuePosition, executeBreak);
      else await executeBreak();
      break;
    }
    case BinaryOpcode.PlaceBlock: {
      const requestedChange = readBlockChange(data);
      const result = placeBlock(session, requestedChange, Date.now(), blockActionDependencies(session, "place"));
      if (result.kind === "rejected") {
        const selected = session.inventory.selected();
        const tier = regionCoreTier(selected.itemId, selected.components);
        if (requestedChange !== null && tier !== undefined && session.playerId !== undefined &&
            claimStore.all().some(claim => claimsOverlap({ center: requestedChange.position, tier }, claim)))
          sendPlayerNotice(socket, "claim-overlap",
            "Новый приват пересекается с уже установленным регионом.", "The new region overlaps an existing region.");
        sendJson(socket, "error", { code: result.code, opcode: BinaryOpcode.PlaceBlock, message: result.message });
        const requestedBlockId = requestedChange === null ? 0 : requestedChange.voxel & 0xff;
        if (requestedChange !== null && requestedBlockId > 1 && selected.itemId === requestedBlockId && selected.count > 0 &&
            isBlockProtectedAtSpawn(requestedChange.position))
          sendPlayerNotice(socket, "spawn-blocking",
            "Установка и поломка блоков запрещены на территории спауна.",
            "Placing and breaking blocks are disabled in the spawn area.");
        if (!session.joined) socket.close(1008, "Join is required");
        return;
      }
      if (result.kind === "placed") {
        queueBlockChanged(result.position, result.voxel);
        if (result.pairedDoor !== undefined) queueBlockChanged(result.pairedDoor.position, result.pairedDoor.voxel);
        inventoryChanged(socket, session, [result.inventoryChange]);
        if (session.playerId !== undefined && claimStore.atCore(result.position) !== undefined) {
          pushRegionUiUpdate(session.playerId);
          analyticsEmitter.record("region_created", session.playerId, session.sessionId,
            { x: result.position.x, y: result.position.y, z: result.position.z, timestamp: Date.now() });
          const tier = claimStore.atCore(result.position)?.tier;
          sendJson(socket, "region_created", { x: result.position.x, y: result.position.y, z: result.position.z,
            tier, radius: tier ? claimRadius(tier) : 0 });
          sendJson(socket, "chat_message", { playerId: "server", entityId: 0,
            text: "Приват успешно установлен", textI18n: { ru: "Приват успешно установлен", en: "Region claim placed successfully" }, sentAt: Date.now() });
        }
        if (verboseGameplayLogs) console.log(
          `Entity ${session.entityId} placed voxel ${result.voxel} at ${blockKey(result.position)}`,
        );
      }
      break;
    }
    case BinaryOpcode.UseDynamite: {
      const transform = session.lastAcceptedTransform;
      const now = Date.now();
      const cell = readBlockPosition(data);
      if (cell === null || !session.joined || session.playerId === undefined ||
          transform === undefined || session.inventory.selected().itemId !== 50 ||
          session.inventory.selected().count <= 0 || now - session.lastDynamiteAt < 500 ||
          dynamiteService.all().length >= 64) {
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.UseDynamite,
          message: "Dynamite use rejected" });
        break;
      }
      const adjacent = [{ x: 1, y: 0, z: 0 }, { x: -1, y: 0, z: 0 },
        { x: 0, y: 1, z: 0 }, { x: 0, y: -1, z: 0 },
        { x: 0, y: 0, z: 1 }, { x: 0, y: 0, z: -1 }];
      const hasSupport = adjacent.some(offset =>
        ((worldState.getResolvedVoxel({ x: cell.x + offset.x, y: cell.y + offset.y,
          z: cell.z + offset.z }) ?? 0) & 0xff) !== 0);
      if (!isBlockInReach(session, cell) || blockIntersectsPlayer(cell) ||
          !canModifyBlock(transform, cell) ||
          meteorEvent?.ownsStructure(cell) || !hasSupport || dynamiteService.occupies(cell) ||
          (worldState.getResolvedVoxel(cell) ?? 0) !== 0) {
        sendJson(socket, "error", { code: "out_of_range", opcode: BinaryOpcode.UseDynamite,
          message: "Dynamite cannot be created here" });
        break;
      }
      const selectedDynamite = session.inventory.selected();
      const entity = dynamiteService.spawn(cell, now, session.entityId,
        dynamiteTier(selectedDynamite.itemId, selectedDynamite.components));
      if (entity === undefined) {
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.UseDynamite,
          message: "Dynamite entity limit reached" });
        break;
      }
      const inventoryChange = session.inventory.consumeSelected(50);
      if (inventoryChange === null) {
        dynamiteService.remove(entity.id);
        sendJson(socket, "error", { code: "conflict", opcode: BinaryOpcode.UseDynamite,
          message: "Dynamite inventory changed" });
        break;
      }
      session.lastDynamiteAt = now;
      inventoryChanged(socket, session, [inventoryChange]);
      broadcastDynamiteState(entity);
      break;
    }
    case BinaryOpcode.SelectHotbarSlot: {
      if (!session.joined) {
        socket.close(1008, "Join is required");
        return;
      }
      const slot = readSelectedHotbarSlot(data);
      if (slot === null || !session.inventory.selectHotbarSlot(slot)) {
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.SelectHotbarSlot, message: "Rejected hotbar selection" });
        return;
      }
      schedulePlayerState(session);
      session.activeFoodUse = undefined;
      broadcastEntityEquipment(session);
      break;
    }
    case BinaryOpcode.StartEating: {
      const itemId = readFoodUseItem(data);
      const selected = session.inventory.selected();
      const food = itemId === null ? undefined : itemsById.get(itemId);
      if (!session.joined || itemId === null || selected.itemId !== itemId || selected.count <= 0 ||
          !food || !Number.isFinite(food.food) || food.food! <= 0 || session.saturation >= 20) {
        session.activeFoodUse = undefined;
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.StartEating, message: "Rejected food use" });
        return;
      }
      session.activeFoodUse = { itemId, slot: session.inventory.SelectedHotbarSlot, startedAt: Date.now() };
      break;
    }
    case BinaryOpcode.CancelEating: {
      if (data.length !== BINARY_HEADER_SIZE) {
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.CancelEating, message: "Invalid food cancellation" });
        return;
      }
      session.activeFoodUse = undefined;
      break;
    }
    case BinaryOpcode.CompleteEating: {
      const itemId = readFoodUseItem(data);
      const use = session.activeFoodUse;
      session.activeFoodUse = undefined;
      const elapsed = use === undefined ? 0 : Date.now() - use.startedAt;
      const selected = session.inventory.selected();
      const food = itemId === null ? undefined : itemsById.get(itemId);
      // A 250 ms grace window absorbs normal latency and frame jitter without
      // allowing instant-use clients to bypass the hold interaction.
      if (!session.joined || itemId === null || use === undefined || elapsed < 1_350 || elapsed > 10_000 ||
          use.itemId !== itemId || use.slot !== session.inventory.SelectedHotbarSlot || selected.itemId !== itemId ||
          selected.count <= 0 || !food || !Number.isFinite(food.food) || food.food! <= 0 || session.saturation >= 20) {
        sendJson(socket, "error", { code: elapsed > 0 && elapsed < 1_350 ? "too_fast" : "invalid_state",
          opcode: BinaryOpcode.CompleteEating, message: "Rejected food completion" });
        return;
      }
      const change = session.inventory.consumeSelected(itemId);
      if (change === null) return;
      session.saturation = Math.min(20, session.saturation + food.food!);
      inventoryChanged(socket, session, [change]);
      socket.send(createSaturationStatePacket(++serverSequence, session.saturation), { binary: true });
      schedulePlayerState(session);
      break;
    }
    case BinaryOpcode.DropSelectedItem: {
      const dropAll = readDropSelectedItem(data);
      const transform = session.lastAcceptedTransform;
      const selected = session.inventory.selected();
      if (!session.joined || dropAll === null || transform === undefined || selected.itemId === 0 || selected.count === 0) {
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.DropSelectedItem, message: "Rejected item drop" });
        return;
      }
      const count = dropAll ? selected.count : 1;
      const change = session.inventory.consumeSelected(selected.itemId, count);
      if (change === null) return;
      inventoryChanged(socket, session, [change]);
      const thrown = dropThrowFromPose(transform);
      spawnDrop(selected.itemId, count, {
        x: thrown.x - .5,
        y: thrown.y - .5,
        z: thrown.z - .5,
      }, selected.components, session.entityId, thrown);
      break;
    }
    case BinaryOpcode.ContainerMove: {
      const sendMoveError = (payload: { code: string; opcode: BinaryOpcode; message: string }): void =>
        sendJson(socket, "error", payload, header.sequence);
      if (!session.joined) {
        socket.close(1008, "Join is required");
        return;
      }
      const move = readContainerMove(data);
      const isPlayerInventory = (address: { kind: number; id: number }) => address.kind === 1 && address.id === 0;
      const isEquipment = (address: { kind: number; id: number }) => address.kind === 2 && address.id === 0;
      const isBlockContainer = (address: { kind: number; id: number }) =>
        (address.kind === 3 || address.kind === 4) && session.openContainers.get(address.id)?.kind === address.kind;
      if (move === null || move.operation < 0 || move.operation > 1 || !(isPlayerInventory(move.source) && isPlayerInventory(move.destination) ||
          isPlayerInventory(move.source) && isEquipment(move.destination) || isEquipment(move.source) && isPlayerInventory(move.destination) ||
          isPlayerInventory(move.source) && isBlockContainer(move.destination) || isBlockContainer(move.source) && isPlayerInventory(move.destination))) {
        sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Rejected container move" });
        return;
      }
      if (isBlockContainer(move.source) || isBlockContainer(move.destination)) {
        const chestAddress = isBlockContainer(move.source) ? move.source : move.destination;
        const openContainer = session.openContainers.get(chestAddress.id);
        const chestPosition = openContainer?.position;
        if (chestPosition === undefined || !isBlockInReach(session, chestPosition) ||
            !claimStore.canUse(session.playerId ?? "", chestPosition)) {
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Container is not open" }); return;
        }
        const chestSlot = isBlockContainer(move.source) ? move.source.slot : move.destination.slot;
        const playerSlot = isPlayerInventory(move.source) ? move.source.slot : move.destination.slot;
        const runBlockContainerMutation = async (): Promise<void> => {
        // Re-read the open container and entity inside the per-furnace queue.
        // A queued request must never validate a stale object then mutate it later.
        const currentOpen = session.openContainers.get(chestAddress.id);
        if (currentOpen === undefined || currentOpen.kind !== chestAddress.kind ||
            currentOpen.position.x !== chestPosition.x || currentOpen.position.y !== chestPosition.y ||
            currentOpen.position.z !== chestPosition.z || !isBlockInReach(session, chestPosition) ||
            !claimStore.canUse(session.playerId ?? "", chestPosition)) {
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Container is not open" });
          return;
        }
        const meteorChest = meteorEvent?.ownsChest(chestPosition) ?? false;
        if (meteorChest && (!meteorEvent!.canOpen(chestPosition) || !isBlockContainer(move.source))) {
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Meteor chest is withdrawal only" });
          return;
        }
        const chest = currentOpen?.kind === 3 ? worldState.blockEntities.getChest(chestPosition) : worldState.blockEntities.getFurnace(chestPosition);
        if (chest === undefined || chestSlot < 0 || chestSlot >= chest.slots.length) {
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Invalid container slot" }); return;
        }
        const furnace = chest instanceof FurnaceBlockEntity ? chest : undefined;
        if (meteorChest && move.operation === 0) {
          const sourceItem = chest.slots[chestSlot];
          const destinationItem = session.inventory.slot(playerSlot);
          if (destinationItem === null || (destinationItem.itemId !== 0 &&
              (destinationItem.itemId !== sourceItem.itemId || !itemComponentsEqual(destinationItem.components, sourceItem.components)))) {
            sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Meteor chest is withdrawal only" });
            return;
          }
        }
        if (furnace !== undefined && isFurnaceQuarantined(chestPosition)) {
          socket.send(createContainerSnapshotPacket(serverSequence, furnace.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
          sendMoveError({ code: "persistence_failed", opcode: BinaryOpcode.ContainerMove, message: "Furnace is temporarily unavailable" });
          return;
        }
        const canInsertFurnace = (slot: number, itemId: number) => slot === 0 ? furnaceRecipesByInput.has(itemId) :
          slot === 1 ? fuelsByItem.has(itemId) : false;
        if (furnace !== undefined && !isBlockContainer(move.source)) {
          const itemId = session.inventory.slot(playerSlot)?.itemId ?? 0;
          if (!canInsertFurnace(chestSlot, itemId)) {
            sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Item is not allowed in furnace slot" }); return;
          }
        }
        const sourceRevision = isBlockContainer(move.source) ? chest.revision : session.inventory.Revision;
        const destinationRevision = isBlockContainer(move.destination) ? chest.revision : session.inventory.Revision;
        if ((move.sourceRevision !== 0xffffffff && move.sourceRevision !== sourceRevision) ||
            (move.destinationRevision !== 0xffffffff && move.destinationRevision !== destinationRevision)) {
          socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
          socket.send(createContainerSnapshotPacket(serverSequence, chest.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
          sendMoveError({ code: "revision_conflict", opcode: BinaryOpcode.ContainerMove, message: "Container changed; snapshot refreshed" }); return;
        }
        const checkpoint = captureSessionMutationCheckpoint(session);
        const chestBefore = chest.snapshot();
        const furnaceProcessingBefore = furnace?.processingSnapshot();
        let changed = false;
        if (move.operation === 1) {
          const containerIsSource = isBlockContainer(move.source);
          const candidates = containerIsSource ? Array.from({ length: INVENTORY_SLOT_COUNT }, (_, slot) => slot)
            .filter(slot => !meteorChest || session.inventory.slot(slot)?.itemId === 0 ||
              (session.inventory.slot(slot)?.itemId === chest.slots[chestSlot]?.itemId &&
                itemComponentsEqual(session.inventory.slot(slot)?.components, chest.slots[chestSlot]?.components))) :
            Array.from({ length: chest.slots.length }, (_, slot) => slot)
              .filter(slot => furnace === undefined || canInsertFurnace(slot, session.inventory.slot(playerSlot)?.itemId ?? 0));
          const sourceItem = containerIsSource ? chest.slots[chestSlot] : session.inventory.slot(playerSlot);
          candidates.sort((left, right) => {
            const a = containerIsSource ? session.inventory.slot(left) : chest.slots[left];
            const b = containerIsSource ? session.inventory.slot(right) : chest.slots[right];
            const score = (item: typeof a) => item?.itemId === sourceItem?.itemId && (item?.count ?? 0) > 0 ? 0 : (item?.itemId ?? 0) === 0 ? 1 : 2;
            return score(a) - score(b);
          });
          for (const destination of candidates) {
            const currentSource = containerIsSource ? chest.slots[chestSlot] : session.inventory.slot(playerSlot);
            if ((currentSource?.itemId ?? 0) === 0) break;
            if (chest.moveWithPlayer(session.inventory, containerIsSource ? destination : playerSlot,
                containerIsSource ? chestSlot : destination, 0, containerIsSource) !== null) changed = true;
          }
        } else changed = chest.moveWithPlayer(session.inventory, playerSlot, chestSlot, move.count,
          isBlockContainer(move.source)) !== null;
        if (!changed) {
          sendMoveError({ code: "conflict", opcode: BinaryOpcode.ContainerMove, message: "Invalid chest move" }); return;
        }
        let chestTransaction: DurableItemTransaction<DurableChestPayload> | undefined;
        let furnaceTransaction: DurableItemTransaction<DurableFurnacePayload> | undefined;
        if (furnace === undefined) {
          if (session.playerId === undefined) {
            restoreSessionMutationCheckpoint(session, checkpoint);
            chest.restoreSnapshot(chestBefore);
            sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Player is unavailable" });
            return;
          }
          const durableChest = worldState.blockEntities.getChest(chestPosition);
          if (durableChest === undefined) {
            restoreSessionMutationCheckpoint(session, checkpoint);
            chest.restoreSnapshot(chestBefore);
            sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Container is unavailable" });
            return;
          }
          const durableTransaction: DurableItemTransaction<DurableChestPayload> = {
            id: randomUUID(), kind: "chest", playerId: session.playerId, createdAt: Date.now(),
            payload: { state: capturePersistentPlayer(session), position: { ...chestPosition }, chest: durableChest.snapshot() },
          };
          try {
            beginDurableMutation(durableItemJournal, () => ({ transaction: durableTransaction, result: undefined }), () => {
              restoreSessionMutationCheckpoint(session, checkpoint);
              durableChest.restoreSnapshot(chestBefore);
            });
          } catch (error) {
            operationalLog.error("durable_chest_intent_failed", error, { playerId: session.playerId, position: chestPosition });
            socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
            socket.send(createContainerSnapshotPacket(serverSequence, chest.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
            sendMoveError({ code: "persistence_failed", opcode: BinaryOpcode.ContainerMove, message: "Chest persistence failed" });
            return;
          }
          chestTransaction = durableTransaction;
        } else {
          if (session.playerId === undefined) {
            restoreSessionMutationCheckpoint(session, checkpoint);
            furnace.restoreSnapshot(chestBefore, furnaceProcessingBefore);
            sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Player is unavailable" });
            return;
          }
          // `moveWithPlayer` is used once as a synchronous, private planning
          // step so its existing stack/quick-move validation produces the exact
          // post-state. Rewind it before writing BEGIN, then install that
          // post-state only after the synchronous journal intent succeeds.
          // There is no await, packet or observable callback in this planning
          // window. The durable boundary is therefore strictly BEGIN -> apply
          // runtime mutation -> persist -> COMMIT.
          const durableTransaction: DurableItemTransaction<DurableFurnacePayload> = {
            id: randomUUID(), kind: "furnace", playerId: session.playerId, createdAt: Date.now(),
            payload: { state: capturePersistentPlayer(session), position: { ...chestPosition }, furnace: furnace.snapshot(),
              processing: furnace.processingSnapshot() },
          };
          restoreSessionMutationCheckpoint(session, checkpoint);
          furnace.restoreSnapshot(chestBefore, furnaceProcessingBefore);
          try {
            durableItemJournal.begin(durableTransaction);
          } catch (error) {
            operationalLog.error("durable_furnace_intent_failed", error, { playerId: session.playerId, position: chestPosition });
            socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
            socket.send(createContainerSnapshotPacket(serverSequence, furnace.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
            sendMoveError({ code: "persistence_failed", opcode: BinaryOpcode.ContainerMove, message: "Furnace persistence failed" });
            return;
          }
          // Normal runtime applies the prepared state exactly once after BEGIN.
          // Only process-start recovery may replay journal state.
          applyPersistentPlayer(session, durableTransaction.payload.state);
          furnace.restoreSnapshot(durableTransaction.payload.furnace, durableTransaction.payload.processing);
          furnaceTransaction = durableTransaction;
          furnaceTicks.activate(furnace);
        }
        worldState.blockEntities.markChanged(chestPosition);
        // This await intentionally remains inside the per-furnace queue.  Do
        // not send the mutation to viewers until the player/furnace pair has
        // reached its normal durable commit point; recovery is the only path
        // that reapplies a serialized journal snapshot.
        if (furnaceTransaction !== undefined) {
          try {
            await finalizeDurableFurnace(durableItemJournal, furnaceTransaction, session, durableFurnaceParticipant());
          } catch (error) {
            telemetry.recordFurnacePersistenceFailure();
            // BEGIN is now authoritative. Try a full roll-forward while still
            // holding this furnace queue; a later move cannot overtake it.
            operationalLog.error("durable_furnace_finalize_failed", error, { transactionId: furnaceTransaction.id, position: chestPosition });
            try {
              await completeDurableFurnace(durableItemJournal, furnaceTransaction, session, durableFurnaceParticipant());
              telemetry.recordFurnaceRecovery(true);
            } catch (recoveryError) {
              telemetry.recordFurnaceRecovery(false);
              quarantineFurnace(chestPosition, "durable_furnace_resolution_failed");
              operationalLog.error("durable_furnace_resolution_failed", recoveryError, { transactionId: furnaceTransaction.id, position: chestPosition });
              socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
              socket.send(createContainerSnapshotPacket(serverSequence, furnace!.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
              sendMoveError({ code: "persistence_failed", opcode: BinaryOpcode.ContainerMove, message: "Furnace persistence failed; container is unavailable" });
              return;
            }
          }
        }
        if (chestTransaction !== undefined && meteorChest) {
          try {
            await completeDurableChest(durableItemJournal, chestTransaction, session, durableChestParticipant());
          } catch (error) {
            meteorEvent?.suspend();
            operationalLog.error("meteor_chest_persistence_failed", error, { transactionId: chestTransaction.id });
            socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
            socket.send(createContainerSnapshotPacket(serverSequence, chest.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
            sendMoveError({ code: "persistence_failed", opcode: BinaryOpcode.ContainerMove,
              message: "Meteor chest is temporarily unavailable" });
            return;
          }
        }
        socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
        const chestPacket = createContainerSnapshotPacket(serverSequence, chest.snapshot(), chestAddress.kind, chestAddress.id);
        for (const [client, recipient] of sessions)
          if (recipient.openContainers.get(chestAddress.id)?.kind === chestAddress.kind && client.readyState === WebSocket.OPEN) client.send(chestPacket, { binary: true });
        sendJson(socket, "container_move_applied", {}, header.sequence);
        broadcastEntityEquipment(session);
        if (chestTransaction !== undefined && !meteorChest) {
          void completeDurableChest(durableItemJournal, chestTransaction, session, durableChestParticipant())
            .catch(error => operationalLog.error("durable_chest_transaction_failed", error,
            { playerId: session.playerId, transactionId: chestTransaction.id }));
        }
        if (meteorChest && session.playerId !== undefined) {
          const taken = chestBefore.slots[chestSlot].count - chest.slots[chestSlot].count;
          if (taken > 0) analyticsEmitter.record("meteor_loot_taken", session.playerId, session.sessionId,
            { meteor_event_id: String(meteorEvent?.activePayload()?.eventId ?? ""), item_id: chestBefore.slots[chestSlot].itemId,
              count: taken });
          audit("meteor_chest_looted", { playerId: session.playerId, eventId: meteorEvent?.activePayload()?.eventId,
            itemId: chestBefore.slots[chestSlot].itemId, count: Math.max(0, taken) });
          if (isMeteorScrap(chestBefore.slots[chestSlot].itemId, chestBefore.slots[chestSlot].components) && taken > 0)
            analyticsEmitter.record("meteor_shard_taken", session.playerId, session.sessionId,
              { event_id: String(meteorEvent?.activePayload()?.eventId ?? ""), amount: taken });
        }
        if (!meteorChest && currentOpen?.kind === 3 && isBlockContainer(move.source) && session.playerId !== undefined) {
          const taken = chestBefore.slots[chestSlot].count - chest.slots[chestSlot].count;
          const raid = raidLootContext(claimStore.at(chestPosition), session.playerId, Date.now(), regionBreachMs);
          if (raid && taken > 0) {
            const itemId = chestBefore.slots[chestSlot].itemId;
            const estimatedValue = estimatedRaidLootValue(itemId, taken, shopCatalog, meteorShardTraderListing,
              chestBefore.slots[chestSlot].components);
            analyticsEmitter.record("raid_loot_taken", session.playerId, session.sessionId,
              { ...raid, item_id: itemId, count: taken, estimated_value: estimatedValue });
          }
        }
        audit("container_move", { playerId: session.playerId, containerId: chestAddress.id, revision: session.inventory.Revision });
        };
        try {
          if (openContainer!.kind === 4 || meteorEvent?.ownsChest(chestPosition))
            await furnaceOperations.run(chestPosition, runBlockContainerMutation);
          else await runBlockContainerMutation();
        } catch (error) {
          operationalLog.error("container_move_failed", error, { playerId: session.playerId, position: chestPosition });
          socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
          const current = chestAddress.kind === 3 ? worldState.blockEntities.getChest(chestPosition) :
            worldState.blockEntities.getFurnace(chestPosition);
          if (current !== undefined)
            socket.send(createContainerSnapshotPacket(serverSequence, current.snapshot(), chestAddress.kind, chestAddress.id), { binary: true });
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Container move failed" });
          return;
        }
        if (openContainer!.kind === 4) pushFurnaceUiUpdate(socket, session);
        break;
      }
      if (isPlayerInventory(move.source) && isPlayerInventory(move.destination)) {
        if ((move.sourceRevision !== 0xffffffff && move.sourceRevision !== session.inventory.Revision) ||
            (move.destinationRevision !== 0xffffffff && move.destinationRevision !== session.inventory.Revision)) {
          socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
          sendMoveError({ code: "revision_conflict", opcode: BinaryOpcode.ContainerMove, message: "Inventory changed; snapshot refreshed" }); return;
        }
        const changes = session.inventory.move(move.source.slot, move.destination.slot, move.count);
        if (move.operation === 1 || changes === null) {
          sendMoveError({ code: "conflict", opcode: BinaryOpcode.ContainerMove, message: "Invalid container move" });
          return;
        }
        inventoryChanged(socket, session, changes);
        sendJson(socket, "container_move_applied", {}, header.sequence);
        audit("inventory_move", { playerId: session.playerId, revision: session.inventory.Revision });
      } else {
        const equipmentSlot = isEquipment(move.source) ? move.source.slot : move.destination.slot;
        const inventorySlot = isPlayerInventory(move.source) ? move.source.slot : move.destination.slot;
        const sourceRevision = isEquipment(move.source) ? session.equipmentRevision : session.inventory.Revision;
        const destinationRevision = isEquipment(move.destination) ? session.equipmentRevision : session.inventory.Revision;
        if (equipmentSlot < 0 || equipmentSlot >= 4 || move.count !== 0 || move.operation !== 0) {
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Invalid equipment move" }); return;
        }
        if ((move.sourceRevision !== 0xffffffff && move.sourceRevision !== sourceRevision) ||
            (move.destinationRevision !== 0xffffffff && move.destinationRevision !== destinationRevision)) {
          socket.send(createPlayerInventorySnapshotPacket(serverSequence, session.inventory.snapshot()), { binary: true });
          socket.send(createContainerSnapshotPacket(serverSequence,
            { revision: session.equipmentRevision, selectedHotbarSlot: 0, slots: session.equipment }, 2, 0), { binary: true });
          sendMoveError({ code: "revision_conflict", opcode: BinaryOpcode.ContainerMove, message: "Equipment changed; snapshot refreshed" }); return;
        }
        const inventoryItem = session.inventory.slot(inventorySlot);
        const equipmentItem = session.equipment[equipmentSlot];
        const expectedSlot = ["Helmet", "Chestplate", "Leggings", "Boots"][equipmentSlot];
        const incomingEquipment = isPlayerInventory(move.source) ? inventoryItem : equipmentItem;
        const returningEquipment = isPlayerInventory(move.source) ? equipmentItem : inventoryItem;
        if ((incomingEquipment?.itemId ?? 0) !== 0 && itemsById.get(incomingEquipment!.itemId)?.armorSlot !== expectedSlot ||
            (returningEquipment?.itemId ?? 0) !== 0 && itemsById.get(returningEquipment!.itemId)?.armorSlot !== expectedSlot) {
          sendMoveError({ code: "invalid_state", opcode: BinaryOpcode.ContainerMove, message: "Armor does not fit slot" }); return;
        }
        const swapped = session.inventory.swapExternal(inventorySlot, equipmentItem);
        if (swapped === null) { sendMoveError({ code: "conflict", opcode: BinaryOpcode.ContainerMove, message: "Equipment conflict" }); return; }
        session.equipment[equipmentSlot] = swapped.external;
        session.equipmentRevision = (session.equipmentRevision + 1) >>> 0;
        sendInventoryChanges(socket, session.inventory.Revision, [swapped.inventory]);
        socket.send(createContainerSlotChangedPacket(serverSequence, session.equipmentRevision, equipmentSlot,
          swapped.external.itemId, swapped.external.count, swapped.external.components, 2, 0), { binary: true });
        sendJson(socket, "container_move_applied", {}, header.sequence);
        broadcastEntityEquipment(session);
        schedulePlayerState(session);
        audit("equipment_move", { playerId: session.playerId, equipmentSlot, revision: session.inventory.Revision });
      }
      break;
    }
    case BinaryOpcode.ChunkRequest: {
      if (!session.joined) {
        socket.close(1008, "Join is required");
        return;
      }
      const chunk = readChunkRequest(data);
      if (chunk === null || !isWithinWorldBorder({ x: chunk.x * 16, z: chunk.z * 16 })) {
        sendJson(socket, "error", { code: "invalid_position", opcode: BinaryOpcode.ChunkRequest, message: "Rejected chunk request" });
        return;
      }
      const key = chunkKey(chunk.x, chunk.z);
      if (!session.activeChunks.has(key) && session.activeChunks.size >= maximumActiveChunksPerClient) {
        sendJson(socket, "error", { code: "rate_limited", opcode: BinaryOpcode.ChunkRequest, message: "Too many active chunks" });
        return;
      }
      session.activeChunks.set(key, chunk.generation);
      session.displayReadyChunks.delete(key);
      void worldState.getChunkAsync(chunk.x, chunk.z).then(snapshot => {
        if (socket.readyState !== WebSocket.OPEN || session.activeChunks.get(key) !== chunk.generation) return;
        let cached = encodedChunkCache.get(key);
        if (cached === undefined || cached.revision !== snapshot.revision) {
          cached = { revision: snapshot.revision, encoded: encodeChunkVoxels(snapshot.voxels) };
          cacheEncodedChunk(key, cached.revision, cached.encoded);
        } else {
          encodedChunkCache.delete(key);
          encodedChunkCache.set(key, cached);
        }
        socket.send(
          createChunkSnapshotPacket(header.sequence, chunk, snapshot.revision, cached.encoded),
          { binary: true },
        );
        if (session.supportsWorldDisplays) {
          session.displayReadyChunks.set(key, chunk.generation);
          sendJson(socket, "world_display_snapshot", {
            ...worldDisplays.snapshot(chunk.x, chunk.z), generation: chunk.generation,
          });
        }
      }).catch(error => {
        console.error(`Failed to load chunk ${key}`, error);
        if (socket.readyState === WebSocket.OPEN) sendJson(socket, "error", { message: "Chunk loading failed" });
      });
      break;
    }
    case BinaryOpcode.ChunkRelease: {
      if (!session.joined) {
        socket.close(1008, "Join is required");
        return;
      }
      const chunk = readChunkRequest(data);
      if (chunk === null) {
        sendJson(socket, "error", { code: "invalid_position", opcode: BinaryOpcode.ChunkRelease, message: "Rejected chunk release" });
        return;
      }
      const key = chunkKey(chunk.x, chunk.z);
      if (session.activeChunks.get(key) === chunk.generation) {
        session.activeChunks.delete(key);
        session.displayReadyChunks.delete(key);
      }
      break;
    }
    case BinaryOpcode.AttackEntity: {
      const targetId = readAttackEntity(data);
      const target = [...sessions.values()].find(value => value.entityId === targetId && value.joined);
      if (session.onlineAds.isProtected(Date.now()) || target?.onlineAds.isProtected(Date.now())) {
        sendJson(socket, "error", { code: "invalid_state", opcode: BinaryOpcode.AttackEntity,
          message: "Combat is paused during an advertisement" });
        return;
      }
      const result = performMeleeAttack(session, target, Date.now(), {
        getAttackDamage: itemId => itemsById.get(itemId)?.attackDamage,
        getArmor: itemId => itemsById.get(itemId)?.armor,
        canDamage,
        isSolid: (x, y, z) => (worldState.getResolvedVoxel({ x, y, z }) ?? 0) > 1,
      });
      if (result.kind === "rejected") {
        sendJson(socket, "error", { code: result.code, opcode: BinaryOpcode.AttackEntity, message: result.message });
        return;
      }
      const packet = createEntityDamagedPacket(++serverSequence, session.entityId, result.target.entityId, result.damage, result.target.health,
        result.knockbackX, result.knockbackY, result.knockbackZ);
      for (const [client, recipient] of sessions)
        if (recipient.joined && client.readyState === WebSocket.OPEN) client.send(packet, { binary: true });
      result.target.lastDamagedAt = Date.now();
      result.target.lastRegeneratedAt = result.target.lastDamagedAt;
      if (session.playerId && result.target.playerId) {
        const ccu = [...sessions.values()].filter(value => value.joined && value.lifeState === "alive").length;
        const payload = session.interactionAnalytics.firstPvpDamage(result.target.playerId, result.damage, ccu, Date.now());
        if (payload) analyticsEmitter.record("pvp_engaged", session.playerId, session.sessionId, payload);
      }
      if (result.killed) {
        handleDeath(result.target, "pvp", session.playerId);
        if (session.playerId !== undefined) analyticsEmitter.record("pvp_kill", session.playerId, session.sessionId,
          { target_player_id: result.target.playerId ?? "" });
      }
      break;
    }
    default:
      sendJson(socket, "error", {
        code: "unsupported_opcode",
        message: `Unsupported binary opcode: ${header.opcode}`,
        opcode: header.opcode,
      });
      break;
  }
}

server.on("connection", (socket) => {
  const session: ClientSession = {
    entityId: nextEntityId++,
    sessionId: randomUUID(),
    interactionAnalytics: new SessionInteractionAnalytics(),
    meteorAnalytics: new MeteorParticipationAnalytics(),
    onlineAds: new OnlineAdSession(Date.now(), onlineInterstitialIntervalMs),
    joined: false,
    activeChunks: new Map<string, number>(),
    displayReadyChunks: new Map<string, number>(),
    visibleEntities: new Set<number>(),
    visibleDrops: new Set<number>(),
    sentTransformVersions: new Map<number, number>(),
    zoneEntries: new ZoneEntryTracker(triggerZones),
    transformVersion: 0,
    urgentTransformVersion: -1,
    inventory: new PlayerInventory(),
    lastBreakStartAt: 0,
    lastPlaceAt: 0,
    lastAttackAt: 0,
    lastCraftAt: 0,
    lastShopAt: 0,
    lastChatAt: 0,
    lastDynamiteAt: 0,
    lastDamagedAt: 0,
    lastRegeneratedAt: Date.now(),
    health: 20,
    saturation: 20,
    coins: 0,
    rubies: 0,
    uiRevision: 1,
    regionUi: { regionPage: 0, memberPage: 0, candidatePage: 0, query: "" },
    lifeState: "alive",
    equipment: Array.from({ length: 4 }, () => ({ itemId: 0, count: 0 })),
    equipmentRevision: 0,
    openContainers: new Map<number, { position: BlockPositionData; kind: number }>(),
    actionBudget: new ConnectionActionBudget(),
    actionBudgetStrikes: 0,
  };
  sessions.set(socket, session);
  sessionSockets.set(session, socket);

  socket.on("message", (data, isBinary) => {
    try {
      if (session.handoffFrozen || session.rewardStateBusy) {
        sendJson(socket, "error", { code: "handoff_in_progress", message: "Session ownership is changing" });
        return;
      }
      const payload = isBinary ? Buffer.from(data as ArrayBuffer) : data.toString();
      if (!session.actionBudget.tryConsume(budgetClass(isBinary, payload), Date.now())) {
        const rejectedHeader = isBinary ? readBinaryHeader(payload as Buffer) : null;
        sendJson(socket, "error", { code: "rate_limited", message: "Connection action budget exceeded",
          ...(rejectedHeader === null ? {} : { opcode: rejectedHeader.opcode }) }, rejectedHeader?.sequence);
        if (++session.actionBudgetStrikes >= 80) socket.close(1008, "Action budget exceeded");
        return;
      }
      session.actionBudgetStrikes = 0;
      if (isBinary) {
        void handleBinary(socket, session, payload as Buffer).catch(error =>
          operationalLog.error("binary_handler_failed", error, { opcode: (payload as Buffer)[2] }));
      } else {
        void handleJson(socket, session, payload as string).catch(error => {
          const message = error instanceof Error ? error.message : "Invalid packet";
          if (session.playerId !== undefined && !session.joined && joiningPlayerSessions.get(session.playerId)?.session === session)
            joiningPlayerSessions.delete(session.playerId);
          if (socket.readyState === WebSocket.OPEN) sendJson(socket, "error", { message });
        });
      }
    } catch (error) {
      const message = error instanceof Error ? error.message : "Invalid packet";
      sendJson(socket, "error", { message });
    }
  });

  socket.on("close", () => {
    if (session.joined && !session.rewardStateBusy) void savePlayerState(session);
    if (session.playerId !== undefined && activePlayerSessions.get(session.playerId)?.session === session)
      activePlayerSessions.delete(session.playerId);
    if (session.playerId !== undefined && joiningPlayerSessions.get(session.playerId)?.session === session)
      joiningPlayerSessions.delete(session.playerId);
    unsubscribeAllFurnaceViewers(socket, session);
    session.openContainers.clear();
    sessions.delete(socket);
    sessionSockets.delete(session);
    if (session.playerId !== undefined) {
      audit("leave", { playerId: session.playerId, entityId: session.entityId });
      recordAnalyticsLeave(session);
    }
    playerSpatialIndex.remove(session);
    for (const [client, recipient] of sessions) {
      if (!recipient.visibleEntities.delete(session.entityId)) continue;
      recipient.sentTransformVersions.delete(session.entityId);
      if (recipient.joined && client.readyState === WebSocket.OPEN) {
        client.send(createPlayerDespawnPacket(0, session.entityId), { binary: true });
      }
    }
  });
});

httpServer.on("listening", () => {
  operationalLog.info("server_listening", {
    port,
    maximumWebSocketMessageBytes: transportPolicy.maximumMessageBytes,
  });
  console.log(`WebSocket server listening on ws://localhost:${port}`);
});
httpServer.listen(port, "127.0.0.1");

let shuttingDown = false;
async function shutdown(signal: string): Promise<void> {
  if (shuttingDown) return;
  shuttingDown = true;
  acceptingPlayers = false;
  operationalLog.info("server_shutdown_started", { signal, connectedSessions: sessions.size });

  clearInterval(networkTick);
  clearInterval(dynamiteTick);
  clearInterval(dropCleanupTick);
  clearInterval(dropPickupTick);
  clearInterval(dropMotionTick);
  clearInterval(worldEventTick);
  clearInterval(autoMineTick);
  clearInterval(raidStateTick);
  clearInterval(respawnTick);
  clearInterval(healthTick);
  clearInterval(analyticsHeartbeatTick);
  clearInterval(furnaceTick);
  // Runtime elapsed time is monotonic and intentionally excludes process
  // downtime. Take one final step and persist it before ending the server.
  await furnaceTicks.tick(performance.now(), (furnace, operation) => furnaceOperations.run(furnace.position, operation),
    broadcastFurnaceUpdate);
  await furnaceOperations.drain();
  const pendingFurnaceMoves = durableItemJournal.all("furnace").length;
  const pendingFurnaceDestroys = durableItemJournal.all("furnace_destroy").length;
  if (pendingFurnaceMoves !== 0 || pendingFurnaceDestroys !== 0)
    operationalLog.error("server_shutdown_pending_furnace_recovery", new Error("durable intents remain for startup recovery"), { pendingFurnaceMoves, pendingFurnaceDestroys, quarantined: quarantinedFurnaces.size });
  await Promise.all([...sessions.values()]
    .filter(session => session.joined)
    .map(savePlayerState));
  for (const client of server.clients) {
    const session = sessions.get(client);
    if (session !== undefined) recordAnalyticsLeave(session);
    client.close(1001, "Server shutdown");
  }
  await analyticsEmitter.close();
  centralCommerceCatalog.stop();

  await worldState.close();
  let playerStateFlushFailed = false;
  try {
    await playerStateStore.flush();
  } catch (error) {
    playerStateFlushFailed = true;
    operationalLog.error("player_state_shutdown_flush_failed", error);
  }
  try {
    await dropStore.close();
  } catch (error) {
    playerStateFlushFailed = true;
    operationalLog.error("drop_store_shutdown_flush_failed", error);
  }
  server.close(() => {
    httpServer.close(() => {
      operationalLog.info("server_stopped", { exitCode: playerStateFlushFailed ? 1 : 0 });
      process.exit(playerStateFlushFailed ? 1 : 0);
    });
  });

  setTimeout(() => process.exit(1), 8000).unref();
}

process.once("SIGTERM", () => void shutdown("SIGTERM"));
process.once("SIGINT", () => void shutdown("SIGINT"));
