import { InventorySlotData, InventorySnapshotData, PlayerInventory } from "../player-inventory";
import { PlayerLifeState, PlayerRuntimeState, PlayerStateStore } from "../player-state-store";
import { normalizeRewardedAdOffers, type RewardedAdOffers } from "./rewarded-ad-rewards";
import { PlayerTransformData } from "../protocol";
import { playerSpawn } from "../player-spawn";

export interface PersistentPlayerRuntime {
  playerId?: string;
  inventory: PlayerInventory;
  equipment: InventorySlotData[];
  equipmentRevision: number;
  lastAcceptedTransform?: PlayerTransformData;
  health: number;
  saturation?: number;
  coins: number;
  rubies: number;
  rewardedAdOffers?: RewardedAdOffers;
  lifeState: PlayerLifeState;
  respawnAt?: number;
}

export interface DurablePlayerState {
  inventory: InventorySnapshotData;
  equipment: InventorySlotData[];
  equipmentRevision: number;
  transform: PlayerTransformData;
  health: number;
  saturation?: number;
  coins: number;
  rubies: number;
  rewardedAdOffers?: RewardedAdOffers;
  lifeState: PlayerLifeState;
  respawnAt?: number;
}

function fallbackTransform(): PlayerTransformData {
  return {
  clientTick: 0, x: playerSpawn.x, y: playerSpawn.y, z: playerSpawn.z,
  velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0,
  };
}

export function savePersistentPlayer(store: PlayerStateStore, runtime: PersistentPlayerRuntime): Promise<void> {
  if (runtime.playerId === undefined) return Promise.resolve();
  return store.save(runtime.playerId, asRuntimeState(capturePersistentPlayer(runtime)));
}

export function schedulePersistentPlayer(store: PlayerStateStore, runtime: PersistentPlayerRuntime): Promise<void> | undefined {
  if (runtime.playerId === undefined) return undefined;
  return store.schedule(runtime.playerId, asRuntimeState(capturePersistentPlayer(runtime)));
}

export function capturePersistentPlayer(runtime: PersistentPlayerRuntime): DurablePlayerState {
  return {
    inventory: runtime.inventory.snapshot(), equipment: runtime.equipment.map(value => ({ ...value })),
    equipmentRevision: runtime.equipmentRevision, transform: { ...(runtime.lastAcceptedTransform ?? fallbackTransform()) },
    health: runtime.health, saturation: runtime.saturation ?? 20, lifeState: runtime.lifeState,
    coins: runtime.coins, rubies: runtime.rubies,
    rewardedAdOffers: normalizeRewardedAdOffers(runtime.rewardedAdOffers),
    ...(runtime.respawnAt === undefined ? {} : { respawnAt: runtime.respawnAt }),
  };
}

export function applyPersistentPlayer(runtime: PersistentPlayerRuntime, state: DurablePlayerState): void {
  runtime.inventory = new PlayerInventory(state.inventory);
  runtime.equipment = state.equipment.map(value => ({ ...value }));
  runtime.equipmentRevision = state.equipmentRevision;
  runtime.lastAcceptedTransform = { ...state.transform };
  runtime.health = state.health;
  runtime.saturation = state.saturation ?? 20;
  runtime.coins = state.coins;
  runtime.rubies = state.rubies;
  runtime.rewardedAdOffers = normalizeRewardedAdOffers(state.rewardedAdOffers);
  runtime.lifeState = state.lifeState;
  runtime.respawnAt = state.respawnAt;
}

export async function restorePersistentPlayer(store: PlayerStateStore, playerId: string, runtime: PersistentPlayerRuntime): Promise<void> {
  const restored = await store.load(playerId);
  runtime.inventory = restored.inventory;
  runtime.equipment = restored.equipment;
  runtime.equipmentRevision = restored.equipmentRevision;
  runtime.lastAcceptedTransform = restored.transform;
  runtime.health = restored.health;
  runtime.saturation = restored.saturation;
  runtime.coins = restored.coins;
  runtime.rubies = restored.rubies;
  runtime.rewardedAdOffers = restored.rewardedAdOffers;
  runtime.lifeState = restored.lifeState;
  runtime.respawnAt = restored.respawnAt;
}

function asRuntimeState(state: DurablePlayerState): PlayerRuntimeState {
  return {
    inventory: new PlayerInventory(state.inventory), equipment: state.equipment.map(value => ({ ...value })),
    equipmentRevision: state.equipmentRevision, transform: { ...state.transform }, health: state.health, saturation: state.saturation ?? 20,
    lifeState: state.lifeState, ...(state.respawnAt === undefined ? {} : { respawnAt: state.respawnAt }),
    coins: state.coins, rubies: state.rubies,
    rewardedAdOffers: normalizeRewardedAdOffers(state.rewardedAdOffers),
  };
}
