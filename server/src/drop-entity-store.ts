import { existsSync, readFileSync } from "node:fs";
import { mkdir, rename, writeFile } from "node:fs/promises";
import { dirname } from "node:path";
import { itemComponentsEqual, type CompoundTag } from "./item-tags";
import { maximumStackForItem } from "./content-registry";
import { SpatialIndex } from "./spatial-index";
import { migrateLegacyMeteorShard } from "./meteor-scrap";
import { stepDropMotion, type SolidVoxel } from "./drop-motion";

export interface DropEntity {
  id: number;
  itemId: number;
  count: number;
  components?: CompoundTag;
  x: number; y: number; z: number;
  createdAt: number;
  expiresAt: number;
  pickupAllowedAt?: number;
  ownerEntityId?: number;
  durableTransactionId?: string;
  vx?: number; vy?: number; vz?: number; resting?: boolean;
}
type StoredDrops = { version: 1; nextId: number; drops: DropEntity[] };
export type DropEntityAtomicWriter = (path: string, contents: string) => Promise<void>;

export class DropEntityStore {
  private readonly drops = new Map<number, DropEntity>();
  private readonly spatial = new SpatialIndex<number>(16);
  private readonly moving = new Set<number>();
  private motionTick = 0;
  private nextId = 1;
  private motionStepsSinceSave = 0;
  private saveTimer?: NodeJS.Timeout;
  private writeChain: Promise<void> = Promise.resolve();

  public constructor(
    private readonly path: string,
    private readonly lifetimeMs = 300_000,
    private readonly atomicWrite: DropEntityAtomicWriter = writeDropsAtomically,
  ) { this.load(); }
  public all(): DropEntity[] { return [...this.drops.values()].map(value => ({ ...value })); }
  public get size(): number { return this.drops.size; }
  public get(id: number): DropEntity | undefined { return this.drops.get(id); }

  public spawn(itemId: number, count: number, x: number, y: number, z: number, components?: CompoundTag,
      pickupDelayMs = 500, ownerEntityId?: number, launch?: { vx: number; vy: number; vz: number }):
      { drop: DropEntity; removedIds: number[]; updated: DropEntity[] } {
    const now = Date.now(), maximum = maximumStackForItem(itemId);
    const drop: DropEntity = { id: this.allocateId(), itemId, count, components, x, y, z,
      createdAt: now, expiresAt: now + this.lifetimeMs, pickupAllowedAt: now + Math.max(0, pickupDelayMs), ownerEntityId };
    drop.vx = launch?.vx ?? (Math.random() - .5) * .2;
    drop.vy = launch?.vy ?? .2;
    drop.vz = launch?.vz ?? (Math.random() - .5) * .2;
    drop.resting = false;
    const removedIds: number[] = [], updated: DropEntity[] = [];
    if (maximum > 1 && count < maximum) {
      const candidates = this.nearby(x, y, z, 5).sort((a, b) =>
        (a.x - x) ** 2 + (a.y - y) ** 2 + (a.z - z) ** 2 -
        ((b.x - x) ** 2 + (b.y - y) ** 2 + (b.z - z) ** 2));
      for (const candidate of candidates) {
        if (drop.count >= maximum) break;
        const existing = this.drops.get(candidate.id);
        if (existing === undefined || existing.count >= maximum || existing.itemId !== itemId ||
            existing.ownerEntityId !== ownerEntityId ||
            !itemComponentsEqual(existing.components, components)) continue;
        const taken = Math.min(existing.count, maximum - drop.count);
        drop.count += taken;
        drop.pickupAllowedAt = Math.max(drop.pickupAllowedAt ?? 0, existing.pickupAllowedAt ?? 0);
        drop.createdAt = Math.min(drop.createdAt, existing.createdAt);
        drop.expiresAt = Math.max(drop.expiresAt, existing.expiresAt);
        existing.count -= taken;
        if (existing.count === 0) {
          this.drops.delete(existing.id); this.moving.delete(existing.id); this.spatial.remove(existing.id);
          removedIds.push(existing.id);
        } else updated.push({ ...existing });
      }
    }
    this.drops.set(drop.id, drop); this.moving.add(drop.id);
    this.spatial.update(drop.id, x, z); this.changed(); return { drop: { ...drop }, removedIds, updated };
  }

  public remove(id: number): DropEntity | undefined {
    const value = this.drops.get(id); if (value !== undefined) { this.drops.delete(id); this.moving.delete(id); this.spatial.remove(id); this.changed(); }
    return value;
  }
  public ensureDurableDrop(value: Omit<DropEntity, "id">): { drop: DropEntity; created: boolean } {
    const existing = [...this.drops.values()].find(drop => drop.durableTransactionId === value.durableTransactionId);
    if (existing !== undefined) return { drop: { ...existing }, created: false };
    const drop: DropEntity = { ...migrateLegacyMeteorShard(value), id: this.allocateId() };
    drop.vx ??= 0; drop.vy ??= 0; drop.vz ??= 0; drop.resting ??= false;
    this.drops.set(drop.id, drop); if (!drop.resting) this.moving.add(drop.id);
    this.spatial.update(drop.id, drop.x, drop.z); this.changed();
    return { drop: { ...drop }, created: true };
  }
  public nearby(x: number, y: number, z: number, radius: number): DropEntity[] {
    const result: DropEntity[] = [];
    this.forEachNearby(x, y, z, radius, drop => result.push({ ...drop }));
    return result;
  }
  public forEachNearby(x: number, y: number, z: number, radius: number,
      visit: (drop: Readonly<DropEntity>) => void): void {
    const squared = radius * radius;
    this.spatial.forEachWithinRadius(x, z, radius, id => {
      const value = this.drops.get(id);
      if (value === undefined) return;
      const dx = value.x - x, dy = value.y - y, dz = value.z - z;
      if (dx * dx + dy * dy + dz * dz <= squared) visit(value);
    });
  }
  public canPickup(drop: DropEntity, entityId: number, now = Date.now()): boolean {
    return now >= (drop.pickupAllowedAt ?? drop.createdAt) &&
      (drop.ownerEntityId === undefined || drop.ownerEntityId === entityId || now >= drop.createdAt + 1500);
  }
  public step(solid: SolidVoxel): { moved: DropEntity[]; stopped: DropEntity[];
      merged: Array<{ removedId: number; survivor: DropEntity }>; removed: number[] } {
    const moved: DropEntity[] = [], stopped: DropEntity[] = [];
    const merged: Array<{ removedId: number; survivor: DropEntity }> = [];
    const removed: number[] = [];
    this.motionTick++;
    for (const id of this.moving) {
      const drop = this.drops.get(id);
      if (drop === undefined) { this.moving.delete(id); continue; }
      const next = stepDropMotion({ x: drop.x, y: drop.y, z: drop.z,
        vx: drop.vx ?? 0, vy: drop.vy ?? 0, vz: drop.vz ?? 0, resting: false }, solid);
      // World voxels and pickup positions start at y=0. Items that have fallen
      // well below it cannot return; stop simulating and replicating them.
      if (next.y < -16) {
        this.drops.delete(id); this.moving.delete(id); this.spatial.remove(id);
        removed.push(id);
        continue;
      }
      Object.assign(drop, next);
      this.spatial.update(id, drop.x, drop.z);
      // A full stack cannot absorb another positive stack. Avoid the nearby
      // search, especially on the periodic merge tick in a dense drop field.
      if (drop.count < maximumStackForItem(drop.itemId) && (next.resting || this.motionTick % 25 === 0)) {
        let candidate: Readonly<DropEntity> | undefined;
        this.forEachNearby(drop.x, drop.y, drop.z, 1.1, other => {
          if (candidate !== undefined) return;
          if (other.id === id || other.itemId !== drop.itemId ||
              other.ownerEntityId !== drop.ownerEntityId ||
              !itemComponentsEqual(other.components, drop.components) ||
              other.count + drop.count > maximumStackForItem(drop.itemId)) return;
          if (Math.abs(other.x - drop.x) <= .75 && Math.abs(other.y - drop.y) <= .25 &&
              Math.abs(other.z - drop.z) <= .75) candidate = other;
        });
        if (candidate !== undefined) {
          const survivor = this.drops.get(candidate.id)!;
          survivor.count += drop.count;
          survivor.createdAt = Math.min(survivor.createdAt, drop.createdAt);
          survivor.expiresAt = Math.max(survivor.expiresAt, drop.expiresAt);
          survivor.pickupAllowedAt = Math.max(survivor.pickupAllowedAt ?? 0, drop.pickupAllowedAt ?? 0);
          this.drops.delete(id); this.moving.delete(id); this.spatial.remove(id);
          merged.push({ removedId: id, survivor: { ...survivor } });
          continue;
        }
      }
      if (next.resting) { this.moving.delete(id); stopped.push({ ...drop }); }
      else moved.push({ ...drop });
    }
    if (merged.length > 0 || removed.length > 0 || stopped.length > 0 ||
        (moved.length > 0 && ++this.motionStepsSinceSave >= 20)) {
      this.motionStepsSinceSave = 0;
      this.changed();
    }
    return { moved, stopped, merged, removed };
  }
  public wakeNear(x: number, y: number, z: number): void {
    for (const drop of this.nearby(x + .5, y + .5, z + .5, 2)) {
      const value = this.drops.get(drop.id);
      if (value?.resting) { value.resting = false; this.moving.add(value.id); }
    }
  }
  public expire(now = Date.now()): number[] {
    const removed: number[] = [];
    for (const [id, value] of this.drops) if (value.expiresAt <= now) {
      this.drops.delete(id); this.moving.delete(id); this.spatial.remove(id); removed.push(id);
    }
    if (removed.length > 0) this.changed(); return removed;
  }
  public flush(): Promise<void> {
    if (this.saveTimer !== undefined) clearTimeout(this.saveTimer); this.saveTimer = undefined;
    const nextId = this.nextId;
    const drops = [...this.drops.values()].map(drop => ({ ...drop }));
    const write = this.writeChain.catch(() => undefined).then(async () =>
      this.atomicWrite(this.path, await serializeDrops(nextId, drops)));
    this.writeChain = write;
    return write;
  }
  public close(): Promise<void> { return this.flush(); }

  private load(): void {
    if (!existsSync(this.path)) return;
    const stored = JSON.parse(readFileSync(this.path, "utf8")) as StoredDrops;
    if (stored.version !== 1 || !Array.isArray(stored.drops)) throw new Error(`Unsupported drop store ${this.path}`);
    this.nextId = Math.max(1, stored.nextId >>> 0);
    const now = Date.now();
    for (const value of stored.drops) if (value.expiresAt > now && value.id > 0 && value.itemId > 0 && value.count > 0)
      { value.vx ??= 0; value.vy ??= 0; value.vz ??= 0; value.resting ??= false;
        const migrated = migrateLegacyMeteorShard(value);
        this.drops.set(value.id, migrated.itemId === 1806 ? { ...migrated, itemId: 50 } : migrated);
        if (!value.resting) this.moving.add(value.id);
        this.spatial.update(value.id, value.x, value.z); }
  }
  private allocateId(): number {
    while (this.nextId === 0 || this.drops.has(this.nextId)) this.nextId = (this.nextId + 1) >>> 0;
    const value = this.nextId; this.nextId = (this.nextId + 1) >>> 0; return value;
  }
  private changed(): void {
    if (this.saveTimer !== undefined) return;
    this.saveTimer = setTimeout(() => {
      this.saveTimer = undefined;
      void this.flush().catch(error => console.error("Failed to persist drops", error));
    }, 1000); this.saveTimer.unref();
  }
}

async function writeDropsAtomically(path: string, contents: string): Promise<void> {
  await mkdir(dirname(path), { recursive: true });
  const temporary = `${path}.tmp`;
  await writeFile(temporary, contents);
  await rename(temporary, path);
}

async function serializeDrops(nextId: number, drops: readonly DropEntity[]): Promise<string> {
  const parts = [`{"version":1,"nextId":${nextId},"drops":[`];
  for (let index = 0; index < drops.length; index++) {
    if (index > 0) parts.push(",");
    parts.push(JSON.stringify(drops[index]));
    // Keep serialization bounded as the active drop set grows; filesystem work is
    // asynchronous as well, so neither phase monopolizes a gameplay tick.
    if ((index + 1) % 128 === 0) await new Promise<void>(resolve => setImmediate(resolve));
  }
  parts.push("]}");
  return parts.join("");
}
