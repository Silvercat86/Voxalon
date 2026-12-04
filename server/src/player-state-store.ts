import { mkdir, readFile, rename, writeFile } from "node:fs/promises";
import { dirname, join } from "node:path";
import { InventorySlotData, InventorySnapshotData, PlayerInventory } from "./player-inventory";
import { InventoryStore } from "./inventory-store";
import { PlayerTransformData } from "./protocol";
import { playerSpawn } from "./player-spawn";
import { normalizeRewardedAdOffers, type RewardedAdOffers } from "./application/rewarded-ad-rewards";

export type PlayerLifeState = "alive" | "dead";

export interface PlayerRuntimeState {
  inventory: PlayerInventory;
  equipment: InventorySlotData[];
  equipmentRevision: number;
  transform: PlayerTransformData;
  health: number;
  saturation: number;
  coins: number;
  rubies: number;
  rewardedAdOffers?: RewardedAdOffers;
  lifeState: PlayerLifeState;
  respawnAt?: number;
}

interface StoredPlayerState {
  version: 1;
  updatedAt: number;
  inventory: InventorySnapshotData;
  equipment: InventorySlotData[];
  equipmentRevision: number;
  transform: PlayerTransformData;
  health: number;
  saturation?: number;
  coins?: number;
  rubies?: number;
  rewardedAdOffers?: RewardedAdOffers;
  lifeState: PlayerLifeState;
  respawnAt?: number;
}

export type PlayerStateAtomicWriter = (path: string, contents: string) => Promise<void>;
interface ScheduledWrite {
  path: string;
  stored: StoredPlayerState;
  completion: Promise<void>;
  resolve: () => void;
  reject: (error: unknown) => void;
}

function createSpawnTransform(): PlayerTransformData {
  return {
  clientTick: 0, x: playerSpawn.x, y: playerSpawn.y, z: playerSpawn.z,
  velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0,
  };
}

export class PlayerStateStore {
  private writeChain: Promise<void> = Promise.resolve();
  private scheduled = new Map<string, ScheduledWrite>();
  private scheduledTimer: NodeJS.Timeout | undefined;

  public constructor(
    private readonly directory: string,
    private readonly legacyInventoryStore: InventoryStore,
    private readonly atomicWrite: PlayerStateAtomicWriter = writePlayerStateAtomically,
    private readonly initialCoins = 0,
  ) {}

  public async load(playerId: string): Promise<PlayerRuntimeState> {
    try {
      const stored = JSON.parse(await readFile(this.path(playerId), "utf8")) as Partial<StoredPlayerState>;
      return this.fromStored(stored);
    } catch (error) {
      const code = (error as NodeJS.ErrnoException).code;
      if (code !== "ENOENT") console.error(`Failed to load player state`, error);
      const inventory = await this.legacyInventoryStore.load(playerId);
      const state = this.createDefault(inventory);
      await this.save(playerId, state);
      return state;
    }
  }

  public save(playerId: string, state: PlayerRuntimeState): Promise<void> {
    const path = this.path(playerId);
    const stored = this.snapshot(state);
    const pending = this.scheduled.get(playerId);
    this.scheduled.delete(playerId);
    const write = this.enqueue(path, stored);
    if (pending !== undefined) void write.then(pending.resolve, pending.reject);
    return write;
  }

  public schedule(playerId: string, state: PlayerRuntimeState): Promise<void> | undefined {
    const existing = this.scheduled.get(playerId);
    if (existing !== undefined) {
      existing.stored = this.snapshot(state);
      return undefined;
    }
    let resolve: () => void = () => {};
    let reject: (error: unknown) => void = () => {};
    const completion = new Promise<void>((nextResolve, nextReject) => { resolve = nextResolve; reject = nextReject; });
    this.scheduled.set(playerId, { path: this.path(playerId), stored: this.snapshot(state), completion, resolve, reject });
    if (this.scheduledTimer !== undefined) return completion;
    this.scheduledTimer = setTimeout(() => void this.flushScheduled().catch(() => undefined), 250);
    this.scheduledTimer.unref();
    return completion;
  }

  public async flush(): Promise<void> {
    await this.flushScheduled();
    await this.writeChain;
  }

  private snapshot(state: PlayerRuntimeState): StoredPlayerState {
    return {
      version: 1,
      updatedAt: Date.now(),
      inventory: state.inventory.snapshot(),
      equipment: state.equipment.map(copySlot),
      equipmentRevision: state.equipmentRevision >>> 0,
      transform: { ...state.transform },
      health: normalizeHealth(state.health),
      saturation: normalizeSaturation(state.saturation),
      coins: normalizeCurrency(state.coins),
      rubies: normalizeCurrency(state.rubies),
      rewardedAdOffers: normalizeRewardedAdOffers(state.rewardedAdOffers),
      lifeState: state.lifeState,
      ...(state.lifeState === "dead" && state.respawnAt !== undefined ? { respawnAt: state.respawnAt } : {}),
    };
  }

  private enqueue(path: string, stored: StoredPlayerState): Promise<void> {
    // Recover the queue after a failed write while preserving that failure for its
    // caller and for flush/shutdown. A later successful snapshot is a new attempt,
    // not evidence that the earlier persistence attempt succeeded.
    const write = this.writeChain.catch(() => undefined)
      .then(() => this.atomicWrite(path, JSON.stringify(stored)));
    this.writeChain = write;
    void write.catch(error => console.error("Failed to save player state", error));
    return write;
  }

  private async flushScheduled(): Promise<void> {
    if (this.scheduledTimer !== undefined) {
      clearTimeout(this.scheduledTimer);
      this.scheduledTimer = undefined;
    }
    const writes = [...this.scheduled.values()];
    this.scheduled.clear();
    await Promise.all(writes.map(async write => {
      try {
        await this.enqueue(write.path, write.stored);
        write.resolve();
      } catch (error) {
        write.reject(error);
        throw error;
      }
    }));
  }

  private createDefault(inventory: PlayerInventory): PlayerRuntimeState {
    return {
      inventory,
      equipment: Array.from({ length: 4 }, () => ({ itemId: 0, count: 0 })),
      equipmentRevision: 0,
      transform: defaultSpawnTransform(),
      health: 20,
      saturation: 20,
      coins: this.initialCoins,
      rubies: 0,
      rewardedAdOffers: {},
      lifeState: "alive",
    };
  }

  private fromStored(stored: Partial<StoredPlayerState>): PlayerRuntimeState {
    if (stored.version !== 1 || stored.inventory === undefined || stored.transform === undefined ||
        (stored.lifeState !== "alive" && stored.lifeState !== "dead")) throw new Error("Unsupported player state");
    const transform = sanitizeTransform(stored.transform);
    if (transform === undefined) throw new Error("Invalid stored player transform");
    const lifeState = stored.lifeState;
    return {
      inventory: new PlayerInventory(stored.inventory),
      equipment: Array.from({ length: 4 }, (_, index) => copySlot(stored.equipment?.[index])),
      equipmentRevision: Number.isInteger(stored.equipmentRevision) && stored.equipmentRevision! >= 0 ? stored.equipmentRevision! : 0,
      transform,
      health: lifeState === "dead" ? 0 : normalizeHealth(stored.health),
      saturation: normalizeSaturation(stored.saturation),
      coins: normalizeCurrency(stored.coins),
      rubies: normalizeCurrency(stored.rubies),
      rewardedAdOffers: normalizeRewardedAdOffers(stored.rewardedAdOffers),
      lifeState,
      ...(lifeState === "dead" && Number.isFinite(stored.respawnAt) ? { respawnAt: stored.respawnAt } : {}),
    };
  }

  private path(playerId: string): string { return join(this.directory, `${playerId}.json`); }
}

function normalizeSaturation(value: unknown): number {
  return typeof value === "number" && Number.isFinite(value) ? Math.max(0, Math.min(20, value)) : 20;
}

function normalizeCurrency(value: unknown): number {
  return typeof value === "number" && Number.isSafeInteger(value) ? Math.max(0, value) : 0;
}

async function writePlayerStateAtomically(path: string, contents: string): Promise<void> {
  await mkdir(dirname(path), { recursive: true });
  const temporary = `${path}.tmp`;
  await writeFile(temporary, contents);
  await rename(temporary, path);
}

export function defaultSpawnTransform(): PlayerTransformData { return createSpawnTransform(); }
function normalizeHealth(value: unknown): number { return Number.isFinite(value) ? Math.max(0, Math.min(20, Math.floor(value as number))) : 20; }
function copySlot(value: InventorySlotData | undefined): InventorySlotData {
  return value !== undefined && Number.isInteger(value.itemId) && value.itemId > 0 && Number.isInteger(value.count) && value.count > 0
    ? { itemId: value.itemId, count: value.count, ...(value.components === undefined ? {} : { components: value.components }) }
    : { itemId: 0, count: 0 };
}
function sanitizeTransform(value: PlayerTransformData): PlayerTransformData | undefined {
  const numbers = [value.x, value.y, value.z, value.velocityX, value.velocityY, value.velocityZ, value.yaw, value.pitch];
  return numbers.every(Number.isFinite) ? { ...value } : undefined;
}
