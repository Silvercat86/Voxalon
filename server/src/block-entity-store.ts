import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { mkdir, rename, writeFile } from "node:fs/promises";
import { dirname, join } from "node:path";
import { performance } from "node:perf_hooks";
import { moveSlotItems, type InventorySlotData, type InventorySnapshotData, type InventorySlotChange, type PlayerInventory } from "./player-inventory";
import { itemComponentsEqual } from "./item-tags";
import { maximumStackForItem } from "./content-registry";
import { migrateLegacyMeteorShard } from "./meteor-scrap";
import type { BlockPositionData } from "./protocol";
import { canExtractFromFurnaceSlot, canInsertIntoFurnaceSlot, isEmptyFurnaceSlot, isValidFurnaceSlot } from "./furnace-rules";

const REGION_SIZE_CHUNKS = 32;
export const CHEST_SLOTS = 18;
const FURNACE_SLOTS = 3;
type SparseSlot = InventorySlotData & { slot: number };

function normalizeStoredItem<T extends InventorySlotData>(value: T): T {
  const migrated = migrateLegacyMeteorShard(value);
  return migrated.itemId === 1806 ? { ...migrated, itemId: 50 } : migrated;
}

export interface FurnaceProcessingState {
  burnRemainingMs: number; burnTotalMs: number; cookProgressMs: number; cookTotalMs: number;
  activeRecipeKey: string; lastUpdatedAtMs: number;
}

export interface StoredBlockEntity {
  type: string; version: number; x: number; y: number; z: number; revision: number; data: Record<string, unknown>;
}
type LegacyChest = { version: 1; type: "minecraft:chest"; x: number; y: number; z: number; revision: number; size: number; slots: SparseSlot[] };
type RegionDocument = { version: 2; entities: StoredBlockEntity[] };

export interface BlockEntity {
  readonly type: string; readonly version: number; readonly position: BlockPositionData; revision: number;
  serialize(): StoredBlockEntity;
}
interface BlockEntityType<T extends BlockEntity = BlockEntity> {
  readonly type: string; readonly blockId: number;
  create(position: BlockPositionData): T;
  hydrate(record: StoredBlockEntity): T | undefined;
}

export abstract class ItemContainerBlockEntity implements BlockEntity {
  public abstract readonly type: string;
  public abstract readonly version: number;
  public readonly slots: InventorySlotData[];
  protected constructor(public readonly position: BlockPositionData, slotCount: number, public revision = 0,
      values: readonly SparseSlot[] = []) {
    this.slots = Array.from({ length: slotCount }, () => ({ itemId: 0, count: 0 }));
    for (const value of values) {
      if (!Number.isInteger(value.slot) || value.slot < 0 || value.slot >= slotCount ||
          !Number.isInteger(value.itemId) || !Number.isInteger(value.count) || value.itemId <= 0 || value.count <= 0) continue;
      const item = normalizeStoredItem(value);
      this.slots[value.slot] = { itemId: item.itemId, count: item.count, components: item.components };
    }
  }
  public snapshot(): InventorySnapshotData {
    return { revision: this.revision, selectedHotbarSlot: 0, slots: this.slots.map(value => ({ ...value })) };
  }
  public moveWithPlayer(player: PlayerInventory, playerSlot: number, containerSlot: number, count: number,
      containerIsSource: boolean): InventorySlotChange | null {
    if (!Number.isInteger(containerSlot) || containerSlot < 0 || containerSlot >= this.slots.length) return null;
    const moved = player.moveExternal(playerSlot, this.slots[containerSlot], count, !containerIsSource);
    if (moved === null) return null;
    this.slots[containerSlot] = moved.external; this.revision = (this.revision + 1) >>> 0;
    return moved.inventory;
  }
  public move(sourceSlot: number, destinationSlot: number, count = 0): boolean {
    if (!Number.isInteger(sourceSlot) || !Number.isInteger(destinationSlot) || sourceSlot < 0 ||
        destinationSlot < 0 || sourceSlot >= this.slots.length || destinationSlot >= this.slots.length ||
        sourceSlot === destinationSlot) return false;
    const source = { ...this.slots[sourceSlot] }, destination = { ...this.slots[destinationSlot] };
    if (!moveSlotItems(source, destination, count)) return false;
    this.slots[sourceSlot] = source; this.slots[destinationSlot] = destination;
    this.revision = (this.revision + 1) >>> 0; return true;
  }
  protected sparseSlots(): SparseSlot[] {
    const values: SparseSlot[] = [];
    this.slots.forEach((value, slot) => { if (value.itemId !== 0 && value.count > 0) values.push({ slot, ...value }); });
    return values;
  }
  public abstract serialize(): StoredBlockEntity;
}

export class ChestBlockEntity extends ItemContainerBlockEntity {
  public readonly type = "minecraft:chest";
  public readonly version = 1;
  private migrationOverflow: InventorySlotData[] = [];
  public constructor(position: BlockPositionData, revision = 0, values: readonly SparseSlot[] = [],
      overflow: readonly InventorySlotData[] = []) {
    super(position, CHEST_SLOTS, revision, values);
    for (const value of [...values.filter(value => value.slot >= CHEST_SLOTS), ...overflow])
      this.storeMigratedItem(value);
  }
  public takeMigrationOverflow(): InventorySlotData[] {
    const result = this.migrationOverflow.map(value => ({ ...value }));
    this.migrationOverflow = [];
    if (result.length > 0) this.revision = (this.revision + 1) >>> 0;
    return result;
  }
  public swapWithPlayer(player: PlayerInventory, playerSlot: number, chestSlot: number): boolean {
    return this.moveWithPlayer(player, playerSlot, chestSlot, 0, false) !== null;
  }
  public restoreSnapshot(snapshot: InventorySnapshotData): void {
    if ((snapshot.slots.length !== this.slots.length && snapshot.slots.length !== 27) || !Number.isInteger(snapshot.revision))
      throw new Error("Invalid durable chest snapshot");
    for (let index = 0; index < this.slots.length; index++)
      this.slots[index] = normalizeStoredItem(snapshot.slots[index] ?? { itemId: 0, count: 0 });
    this.migrationOverflow = [];
    for (const value of [...snapshot.slots.slice(CHEST_SLOTS), ...(snapshot.migrationOverflow ?? [])])
      this.storeMigratedItem(value);
    this.revision = snapshot.revision >>> 0;
  }
  private storeMigratedItem(value: InventorySlotData): void {
    if (!Number.isInteger(value.itemId) || value.itemId <= 0 || !Number.isInteger(value.count) || value.count <= 0) return;
    value = normalizeStoredItem(value);
    const itemId = value.itemId;
    let remaining = value.count;
    const maxStack = maximumStackForItem(itemId);
    if (maxStack <= 0) {
      this.migrationOverflow.push({ itemId, count: remaining,
        ...(value.components === undefined ? {} : { components: value.components }) });
      return;
    }
    for (const slot of this.slots) {
      if (slot.itemId !== itemId || !itemComponentsEqual(slot.components, value.components) || slot.count >= maxStack) continue;
      const moved = Math.min(maxStack - slot.count, remaining);
      slot.count += moved;
      remaining -= moved;
      if (remaining === 0) return;
    }
    for (const slot of this.slots) {
      if (slot.itemId !== 0) continue;
      const moved = Math.min(maxStack, remaining);
      slot.itemId = itemId;
      slot.count = moved;
      if (value.components !== undefined) slot.components = value.components;
      remaining -= moved;
      if (remaining === 0) return;
    }
    this.migrationOverflow.push({ itemId, count: remaining,
      ...(value.components === undefined ? {} : { components: value.components }) });
  }
  public serialize(): StoredBlockEntity {
    return { type: this.type, version: this.version, ...this.position, revision: this.revision,
      data: { size: CHEST_SLOTS, slots: this.sparseSlots(), migrationOverflow: this.migrationOverflow } };
  }
}

const chestType: BlockEntityType<ChestBlockEntity> = {
  type: "minecraft:chest", blockId: 17,
  create: position => new ChestBlockEntity({ ...position }),
  hydrate: record => record.version === 1 && (record.data.size === CHEST_SLOTS || record.data.size === 27) && Array.isArray(record.data.slots)
    ? new ChestBlockEntity({ x: record.x, y: record.y, z: record.z }, record.revision, record.data.slots as SparseSlot[],
      Array.isArray(record.data.migrationOverflow) ? record.data.migrationOverflow as InventorySlotData[] : [])
    : undefined,
};

function validNonNegativeNumber(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value) && value >= 0;
}

export class FurnaceBlockEntity extends ItemContainerBlockEntity {
  public readonly type = "minecraft:furnace";
  public readonly version = 1;
  public readonly state: FurnaceProcessingState;
  public constructor(position: BlockPositionData, revision = 0, values: readonly SparseSlot[] = [], state?: Partial<FurnaceProcessingState>) {
    super(position, FURNACE_SLOTS, revision, values);
    this.state = {
      burnRemainingMs: validNonNegativeNumber(state?.burnRemainingMs) ? state.burnRemainingMs : 0,
      burnTotalMs: validNonNegativeNumber(state?.burnTotalMs) ? state.burnTotalMs : 0,
      cookProgressMs: validNonNegativeNumber(state?.cookProgressMs) ? state.cookProgressMs : 0,
      cookTotalMs: validNonNegativeNumber(state?.cookTotalMs) ? state.cookTotalMs : 0,
      activeRecipeKey: typeof state?.activeRecipeKey === "string" ? state.activeRecipeKey : "",
      lastUpdatedAtMs: validNonNegativeNumber(state?.lastUpdatedAtMs) ? state.lastUpdatedAtMs : Date.now(),
    };
    // A bad region record must not make the server retain an impossible furnace
    // inventory. Slots are independently recoverable, so discard only invalid
    // slots and let processing reconstruct from the remaining authoritative data.
    for (let index = 0; index < this.slots.length; index++) {
      if (!isValidFurnaceSlot(index, this.slots[index])) this.slots[index] = { itemId: 0, count: 0 };
    }
  }
  public get isBurning(): boolean { return this.state.burnRemainingMs > 0; }
  public get isCooking(): boolean { return this.state.cookProgressMs > 0 && this.isBurning; }
  public changed(): void { this.revision = (this.revision + 1) >>> 0; }
  public processingSnapshot(): FurnaceProcessingState { return { ...this.state }; }
  /**
   * Furnace slots must never receive the generic inventory swap behaviour. In
   * particular, extraction may only merge into an equal player stack or an empty
   * player slot; otherwise the player item could be swapped into output/fuel.
   */
  public override moveWithPlayer(player: PlayerInventory, playerSlot: number, containerSlot: number, count: number,
      containerIsSource: boolean): InventorySlotChange | null {
    if (!Number.isInteger(containerSlot) || containerSlot < 0 || containerSlot >= this.slots.length ||
        !Number.isInteger(count) || count < 0) return null;
    const furnaceSlot = this.slots[containerSlot];
    const playerItem = player.slot(playerSlot);
    if (playerItem === null) return null;
    if (containerIsSource) {
      if (!canExtractFromFurnaceSlot(containerSlot) || isEmptyFurnaceSlot(furnaceSlot)) return null;
      if (!isEmptyFurnaceSlot(playerItem) && playerItem.itemId !== furnaceSlot.itemId) return null;
    } else {
      if (isEmptyFurnaceSlot(playerItem) || !canInsertIntoFurnaceSlot(containerSlot, playerItem.itemId)) return null;
      // A different occupied item would trigger generic swap semantics. Reject it
      // rather than permitting a path around input/fuel/output restrictions.
      if (!isEmptyFurnaceSlot(furnaceSlot) && furnaceSlot.itemId !== playerItem.itemId) return null;
    }
    const moved = super.moveWithPlayer(player, playerSlot, containerSlot, count, containerIsSource);
    return moved !== null && this.validSlots() ? moved : null;
  }
  /** Furnace-to-furnace generic moves are not a supported protocol operation. */
  public override move(_sourceSlot: number, _destinationSlot: number, _count = 0): boolean { return false; }
  public restoreSnapshot(snapshot: InventorySnapshotData, state?: Partial<FurnaceProcessingState>): void {
    if (snapshot.slots.length !== this.slots.length || !Number.isInteger(snapshot.revision))
      throw new Error("Invalid durable furnace snapshot");
    for (let index = 0; index < this.slots.length; index++) this.slots[index] = { ...snapshot.slots[index] };
    if (!this.validSlots()) throw new Error("Invalid durable furnace slots");
    if (state !== undefined) Object.assign(this.state, state);
    this.revision = snapshot.revision >>> 0;
  }
  private validSlots(): boolean { return this.slots.every((slot, index) => isValidFurnaceSlot(index, slot)); }
  public serialize(): StoredBlockEntity {
    return { type: this.type, version: this.version, ...this.position, revision: this.revision,
      data: { size: FURNACE_SLOTS, slots: this.sparseSlots(), ...this.state } };
  }
}

const furnaceType: BlockEntityType<FurnaceBlockEntity> = {
  type: "minecraft:furnace", blockId: 15,
  create: position => new FurnaceBlockEntity({ ...position }),
  hydrate: record => {
    if (record.version !== 1 || record.data.size !== FURNACE_SLOTS || !Array.isArray(record.data.slots)) return undefined;
    const furnace = new FurnaceBlockEntity({ x: record.x, y: record.y, z: record.z }, record.revision,
      record.data.slots as SparseSlot[], record.data);
    // `performance.now()` belongs to a single Node process. Rebase on load so
    // server downtime is always paused rather than accidentally treated as fuel
    // burn/cook elapsed time.
    furnace.state.lastUpdatedAtMs = performance.now();
    return furnace;
  },
};

export class BlockEntityStore {
  private readonly regions = new Map<string, Map<string, BlockEntity>>();
  private readonly dirtyRegions = new Set<string>();
  private readonly types = new Map<string, BlockEntityType>();
  private readonly typesByBlockId = new Map<number, BlockEntityType>();
  private saveTimer?: NodeJS.Timeout;
  private writeChain: Promise<void> = Promise.resolve();
  public constructor(private readonly directory: string) { this.register(chestType); this.register(furnaceType); }

  public register(definition: BlockEntityType): void {
    if (this.types.has(definition.type) || this.typesByBlockId.has(definition.blockId))
      throw new Error(`Duplicate block entity registration: ${definition.type}`);
    this.types.set(definition.type, definition); this.typesByBlockId.set(definition.blockId, definition);
  }
  public get(position: BlockPositionData): BlockEntity | undefined {
    return this.region(position).get(BlockEntityStore.positionKey(position));
  }
  public ensureForBlock(position: BlockPositionData, blockId: number): BlockEntity | undefined {
    const definition = this.typesByBlockId.get(blockId); if (definition === undefined) return undefined;
    const region = this.region(position), key = BlockEntityStore.positionKey(position), existing = region.get(key);
    if (existing !== undefined && existing.type === definition.type) return existing;
    if (existing !== undefined) region.delete(key);
    const created = definition.create(position); region.set(key, created); this.changed(position); return created;
  }
  public getChest(position: BlockPositionData): ChestBlockEntity | undefined {
    const value = this.get(position); return value instanceof ChestBlockEntity ? value : undefined;
  }
  public ensureChest(position: BlockPositionData): ChestBlockEntity {
    return this.ensureForBlock(position, chestType.blockId) as ChestBlockEntity;
  }
  public getFurnace(position: BlockPositionData): FurnaceBlockEntity | undefined {
    const value = this.get(position); return value instanceof FurnaceBlockEntity ? value : undefined;
  }
  public ensureFurnace(position: BlockPositionData): FurnaceBlockEntity {
    return this.ensureForBlock(position, furnaceType.blockId) as FurnaceBlockEntity;
  }
  public markChanged(position: BlockPositionData): void { this.changed(position); }
  public remove(position: BlockPositionData): BlockEntity | undefined {
    const region = this.region(position), key = BlockEntityStore.positionKey(position), value = region.get(key);
    if (value !== undefined) { region.delete(key); this.changed(position); }
    return value;
  }
  /** Clear only gameplay-owned containers inside a replaced full chunk. */
  public removeChunk(chunkX: number, chunkZ: number): number {
    const region = this.region({ x: chunkX * 16, y: 0, z: chunkZ * 16 });
    let removed = 0;
    for (const entity of [...region.values()]) {
      if (Math.floor(entity.position.x / 16) !== chunkX || Math.floor(entity.position.z / 16) !== chunkZ)
        continue;
      region.delete(BlockEntityStore.positionKey(entity.position));
      removed++;
    }
    if (removed > 0) this.changed({ x: chunkX * 16, y: 0, z: chunkZ * 16 });
    return removed;
  }
  public countInChunk(chunkX: number, chunkZ: number): number {
    let count = 0;
    for (const entity of this.region({ x: chunkX * 16, y: 0, z: chunkZ * 16 }).values())
      if (Math.floor(entity.position.x / 16) === chunkX && Math.floor(entity.position.z / 16) === chunkZ)
        count++;
    return count;
  }
  public removeLoadedOrphans(resolveBlockId: (position: BlockPositionData) => number): number {
    let removed = 0;
    for (const region of this.regions.values()) for (const entity of [...region.values()]) {
      const expected = this.types.get(entity.type);
      if (expected !== undefined && resolveBlockId(entity.position) === expected.blockId) continue;
      region.delete(BlockEntityStore.positionKey(entity.position)); this.changed(entity.position); removed++;
    }
    return removed;
  }
  public flush(): void {
    if (this.saveTimer !== undefined) clearTimeout(this.saveTimer); this.saveTimer = undefined;
    for (const key of [...this.dirtyRegions]) this.writeRegion(key);
  }
  public async flushAsync(): Promise<void> {
    if (this.saveTimer !== undefined) clearTimeout(this.saveTimer); this.saveTimer = undefined;
    const keys = [...this.dirtyRegions];
    await Promise.all(keys.map(key => this.writeRegionAsync(key)));
    await this.writeChain;
  }
  public async close(): Promise<void> { await this.flushAsync(); }

  private region(position: BlockPositionData): Map<string, BlockEntity> {
    const key = BlockEntityStore.regionKey(position);
    let value = this.regions.get(key); if (value !== undefined) return value;
    value = new Map<string, BlockEntity>(); const path = this.regionPath(key);
    if (existsSync(path)) {
      const raw = JSON.parse(readFileSync(path, "utf8")) as { version?: number; entities?: Array<StoredBlockEntity | LegacyChest> };
      if ((raw.version !== 1 && raw.version !== 2) || !Array.isArray(raw.entities)) throw new Error(`Unsupported block entity region ${path}`);
      for (const source of raw.entities) {
        const record = this.migrate(source);
        const entity = record === undefined ? undefined : this.types.get(record.type)?.hydrate(record);
        if (entity !== undefined) value.set(BlockEntityStore.positionKey(entity.position), entity);
      }
      if (raw.version === 1) this.dirtyRegions.add(key);
    }
    this.regions.set(key, value); return value;
  }
  private migrate(source: StoredBlockEntity | LegacyChest): StoredBlockEntity | undefined {
    if ("data" in source) return source;
    if (source.type !== "minecraft:chest" || source.version !== 1) return undefined;
    return { type: source.type, version: 1, x: source.x, y: source.y, z: source.z,
      revision: source.revision, data: { size: source.size, slots: source.slots } };
  }
  private changed(position: BlockPositionData): void {
    this.dirtyRegions.add(BlockEntityStore.regionKey(position));
    if (this.saveTimer !== undefined) return;
    this.saveTimer = setTimeout(() => {
      this.saveTimer = undefined;
      void this.flushAsync().catch(error => console.error("Failed to persist block entities", error));
    }, 1000); this.saveTimer.unref();
  }
  private writeRegion(key: string): void {
    const entities = [...(this.regions.get(key)?.values() ?? [])].map(value => value.serialize());
    const path = this.regionPath(key), temporary = `${path}.tmp`; mkdirSync(dirname(path), { recursive: true });
    writeFileSync(temporary, JSON.stringify({ version: 2, entities } satisfies RegionDocument));
    renameSync(temporary, path); this.dirtyRegions.delete(key);
  }
  private writeRegionAsync(key: string): Promise<void> {
    const entities = [...(this.regions.get(key)?.values() ?? [])].map(value => value.serialize());
    this.dirtyRegions.delete(key);
    const path = this.regionPath(key), temporary = `${path}.tmp`;
    const write = this.writeChain.catch(() => undefined).then(async () => {
      await mkdir(dirname(path), { recursive: true });
      await writeFile(temporary, JSON.stringify({ version: 2, entities } satisfies RegionDocument));
      await rename(temporary, path);
    });
    this.writeChain = write;
    return write;
  }
  private regionPath(key: string): string { return join(this.directory, `r.${key}.json`); }
  private static positionKey(value: BlockPositionData): string { return `${value.x},${value.y},${value.z}`; }
  private static regionKey(value: BlockPositionData): string {
    return `${Math.floor(value.x / 16 / REGION_SIZE_CHUNKS)}.${Math.floor(value.z / 16 / REGION_SIZE_CHUNKS)}`;
  }
}
