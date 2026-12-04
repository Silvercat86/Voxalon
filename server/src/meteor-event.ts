import { randomUUID } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";
import type { BlockPositionData } from "./protocol";
import type { WorldState } from "./world-state";
import { claimRadius, type Claim, type ClaimStore } from "./claim-store";
import { blocksById } from "./content-registry";
import { isBlockProtectedAtSpawn, isWithinWorldBorder, worldPolicy } from "./anarchy-policy";
import { migrateLegacyMeteorShard } from "./meteor-scrap";
import { generateMeteorChestLoot, type MeteorLoot } from "./meteor-loot";

type Site = { center: BlockPositionData; chests: BlockPositionData[]; structure: BlockPositionData[] };
type Schedule = { firstDelayMs: number; durationMs: number; intervalMs: number };
type Manifest = { version: 1; phase: "idle"; nextAt: number; schedule?: Schedule } | {
  version: 1; phase: "preparing" | "active" | "ending"; eventId: string;
  center: BlockPositionData; chests: BlockPositionData[]; structure?: BlockPositionData[];
  loot: MeteorLoot[][]; endsAt: number;
};

export class MeteorEvent {
  private state: Manifest;
  private busy = false;
  private suspended = false;
  private readonly intervalMs: number;
  private readonly durationMs: number;
  private readonly firstDelayMs: number;
  private readonly fixedSite?: { x: number; z: number };
  private readonly spawnRing?: { minDistance: number; maxDistance: number };

  public constructor(private readonly path: string, private readonly world: WorldState,
      private readonly claims: ClaimStore, private readonly changed: (position: BlockPositionData, voxel: number) => void,
      private readonly announce: (type: string, payload: Record<string, unknown>) => void,
      options: { intervalMs?: number; durationMs?: number; firstDelayMs?: number;
        fixedSite?: { x: number; z: number };
        spawnRing?: { minDistance: number; maxDistance: number };
        beforeEnd?: () => Promise<boolean> } = {}) {
    // intervalMs is the quiet interval after lifetime; 2 min + 8 min active = 10 min start-to-start.
    this.intervalMs = Math.max(1_000, options.intervalMs ?? 120_000);
    this.durationMs = Math.max(1_000, options.durationMs ?? 480_000);
    this.firstDelayMs = Math.max(0, options.firstDelayMs ?? 600_000);
    if (options.fixedSite !== undefined &&
        (!Number.isSafeInteger(options.fixedSite.x) || !Number.isSafeInteger(options.fixedSite.z)))
      throw new Error("Invalid fixed meteor site");
    this.fixedSite = options.fixedSite;
    if (options.spawnRing !== undefined && (!Number.isSafeInteger(options.spawnRing.minDistance) ||
        !Number.isSafeInteger(options.spawnRing.maxDistance) || options.spawnRing.minDistance < 128 ||
        options.spawnRing.maxDistance <= options.spawnRing.minDistance))
      throw new Error("Invalid Meteor Spawn ring");
    this.spawnRing = options.spawnRing;
    this.beforeEnd = options.beforeEnd;
    if (existsSync(path)) {
      const parsed = JSON.parse(readFileSync(path, "utf8")) as Manifest;
      if (parsed.version !== 1 || !["idle", "preparing", "active", "ending"].includes(parsed.phase))
        throw new Error("Invalid meteor manifest");
      if (parsed.phase === "idle" && !sameSchedule(parsed.schedule, this.schedule())) {
        this.state = { ...parsed, nextAt: Date.now() + this.firstDelayMs, schedule: this.schedule() };
        this.save();
      } else this.state = parsed;
    } else {
      this.state = { version: 1, phase: "idle", nextAt: Date.now() + this.firstDelayMs,
        schedule: this.schedule() };
      this.save();
    }
  }
  private readonly beforeEnd?: () => Promise<boolean>;

  private schedule(): Schedule {
    return { firstDelayMs: this.firstDelayMs, durationMs: this.durationMs, intervalMs: this.intervalMs };
  }

  public ownsChest(position: BlockPositionData): boolean {
    return this.state.phase !== "idle" && this.state.chests.some(value => same(value, position));
  }

  public ownsStructure(position: BlockPositionData): boolean {
    return this.ownsChest(position) || (this.state.phase !== "idle" &&
      (this.state.structure?.some(value => same(value, position)) ?? false));
  }

  public overlapsClaim(center: BlockPositionData, radius: number): boolean {
    return this.state.phase !== "idle" && [...this.state.chests, ...(this.state.structure ?? [])].some(position =>
      Math.abs(position.x - center.x) <= radius && Math.abs(position.y - center.y) <= radius &&
      Math.abs(position.z - center.z) <= radius);
  }

  public canOpen(position: BlockPositionData): boolean {
    return !this.suspended && this.state.phase === "active" && this.ownsChest(position);
  }

  public suspend(): void { this.suspended = true; }
  public resume(): void { this.suspended = false; }

  public activePayload(): Record<string, unknown> | undefined {
    if (this.state.phase !== "active") return undefined;
    return { eventId: this.state.eventId, x: this.state.center.x, y: this.state.center.y,
      z: this.state.center.z, endsAt: this.state.endsAt, serverTime: Date.now(), chestCount: this.state.chests.length };
  }

  public async recover(): Promise<void> {
    if (this.state.phase === "preparing") await this.finishStart();
    if (this.state.phase === "ending") await this.finishEnd();
    if (this.state.phase === "active" && Date.now() >= this.state.endsAt) await this.end();
  }

  public async tick(now = Date.now()): Promise<void> {
    if (this.busy) return;
    this.busy = true;
    try {
      if (this.state.phase === "idle" && now >= this.state.nextAt) await this.start(now);
      else if (this.state.phase === "active" && now >= this.state.endsAt) await this.end();
    } finally { this.busy = false; }
  }

  private async start(now: number): Promise<void> {
    const site = this.findSite();
    if (site === undefined) {
      this.state = { version: 1, phase: "idle", nextAt: now + 60_000, schedule: this.schedule() };
      this.save();
      this.announce("meteor_spawn_skipped", { x: this.fixedSite?.x, z: this.fixedSite?.z,
        reason: "no_valid_landing_site", retryAt: this.state.nextAt });
      return;
    }
    const loot = site.chests.map(() => generateMeteorChestLoot());
    this.state = { version: 1, phase: "preparing", eventId: randomUUID(), ...site,
      loot, endsAt: now + this.durationMs };
    this.save();
    await this.finishStart();
  }

  private async finishStart(): Promise<void> {
    if (this.state.phase !== "preparing") return;
    const current = this.state;
    for (const position of current.structure ?? []) {
      const blockId = (this.world.getResolvedVoxel(position) ?? 0) & 0xff;
      if (blockId !== 0 && blockId !== 16) throw new Error("Meteor structure site became occupied");
      this.world.set(position, 16);
    }
    for (let index = 0; index < current.chests.length; index++) {
      const position = current.chests[index];
      const blockId = (this.world.getResolvedVoxel(position) ?? 0) & 0xff;
      if (blockId !== 0 && blockId !== 17) throw new Error("Meteor landing site became occupied");
      this.world.set(position, 17);
      const chest = this.world.blockEntities.ensureChest(position);
      chest.slots.fill({ itemId: 0, count: 0 });
      current.loot[index].forEach((item, slot) => { chest.slots[slot] = migrateLegacyMeteorShard(item); });
      chest.revision++;
      this.world.blockEntities.markChanged(position);
    }
    await this.world.flushWriteAheadLog();
    await this.world.flushBlockEntities();
    this.state = { ...current, phase: "active" };
    this.save();
    for (const position of current.structure ?? []) this.changed(position, 16);
    for (const position of current.chests) this.changed(position, 17);
    this.announce("meteor_state", this.activePayload()!);
  }

  private async end(): Promise<void> {
    if (this.state.phase !== "active") return;
    if (this.beforeEnd !== undefined && !await this.beforeEnd()) return;
    this.state = { ...this.state, phase: "ending" };
    this.save();
    await this.finishEnd();
  }

  private async finishEnd(): Promise<void> {
    if (this.state.phase !== "ending") return;
    const current = this.state;
    for (const position of current.chests) {
      this.world.blockEntities.remove(position);
      if (((this.world.getResolvedVoxel(position) ?? 0) & 0xff) === 17) this.world.set(position, 0);
    }
    for (const position of current.structure ?? [])
      if (((this.world.getResolvedVoxel(position) ?? 0) & 0xff) === 16) this.world.set(position, 0);
    await this.world.flushWriteAheadLog();
    await this.world.flushBlockEntities();
    this.state = { version: 1, phase: "idle", nextAt: Date.now() + this.intervalMs,
      schedule: this.schedule() };
    this.save();
    for (const position of [...current.chests, ...(current.structure ?? [])]) this.changed(position, 0);
    this.announce("meteor_ended", { eventId: current.eventId, chests: current.chests });
  }

  private findSite(): Site | undefined {
    const claims = this.claims.all();
    if (this.fixedSite !== undefined)
      return this.findLandingAt(this.fixedSite.x, this.fixedSite.z, claims, true);
    const minX = Math.ceil(worldPolicy.minimumX ?? 16) + 4;
    const maxX = Math.floor(worldPolicy.maximumX ?? 1584) - 4;
    const minZ = Math.ceil(worldPolicy.minimumZ ?? 16) + 4;
    const maxZ = Math.floor(worldPolicy.maximumZ ?? 1584) - 4;
    for (let attempt = 0; attempt < 128; attempt++) {
      const candidate = this.spawnRing === undefined ? {
        x: minX + Math.floor(Math.random() * (maxX - minX)),
        z: minZ + Math.floor(Math.random() * (maxZ - minZ)),
      } : sampleMeteorRing(worldPolicy.spawnX, worldPolicy.spawnZ, this.spawnRing);
      const { x, z } = candidate;
      const positions = this.findLandingAt(x, z, claims);
      if (positions !== undefined) return positions;
    }
    return undefined;
  }

  private findLandingAt(x: number, z: number, claims: readonly Claim[], fixed = false): Site | undefined {
    if (!fixed && (x - worldPolicy.spawnX) ** 2 + (z - worldPolicy.spawnZ) ** 2 < 128 ** 2) return undefined;
    const footprint: { x: number; z: number }[] = [];
    let lowest = 128, highest = 0;
    for (let dx = -4; dx <= 4; dx++) for (let dz = -4; dz <= 4; dz++) {
      if (dx * dx + dz * dz > 16) continue;
      const column = { x: x + dx, z: z + dz };
      if (!isWithinWorldBorder(column) || isBlockProtectedAtSpawn(column)) return undefined;
      let y = Math.min(124, worldPolicy.maximumY ?? 127);
      while (y >= 2 && ((this.world.getResolvedVoxel({ ...column, y }) ?? 0) & 0xff) === 0) y--;
      const block = blocksById.get((this.world.getResolvedVoxel({ ...column, y }) ?? 0) & 0xff);
      if (y < 2 || block?.category !== "Solid" || block.key.endsWith("_leaves")) return undefined;
      lowest = Math.min(lowest, y);
      highest = Math.max(highest, y);
      footprint.push(column);
    }
    if (highest - lowest > 2) return undefined;
    const deckY = highest + 2;
    if (deckY + 1 > (worldPolicy.maximumY ?? 127)) return undefined;
    if (claims.some(claim => Math.abs(claim.center.x - x) <= claimRadius(claim.tier) + 8 &&
        Math.abs(claim.center.y - deckY) <= claimRadius(claim.tier) + 8 &&
        Math.abs(claim.center.z - z) <= claimRadius(claim.tier) + 8)) return undefined;
    const structure: BlockPositionData[] = [];
    for (const column of footprint) {
      const dx = column.x - x, dz = column.z - z, distanceSquared = dx * dx + dz * dz;
      if (distanceSquared <= 4) structure.push({ ...column, y: deckY - 1 });
      structure.push({ ...column, y: deckY });
      if (distanceSquared > 9) structure.push({ ...column, y: deckY + 1 });
    }
    const chests = [-1, 1].flatMap(dx => [-1, 1].map(dz =>
      ({ x: x + dx, y: deckY + 1, z: z + dz })));
    if ([...structure, ...chests].some(position =>
      ((this.world.getResolvedVoxel(position) ?? 0) & 0xff) !== 0)) return undefined;
    return { center: { x, y: deckY + 1, z }, chests, structure };
  }

  private save(): void {
    mkdirSync(dirname(this.path), { recursive: true });
    const temporary = `${this.path}.tmp`;
    writeFileSync(temporary, JSON.stringify(this.state));
    renameSync(temporary, this.path);
  }
}

/** Sample area uniformly so the outer edge does not receive too little traffic. */
export function sampleMeteorRing(spawnX: number, spawnZ: number,
    ring: { minDistance: number; maxDistance: number }, random = Math.random): { x: number; z: number } {
  const angle = random() * Math.PI * 2;
  const radius = Math.sqrt(ring.minDistance ** 2 + random() *
    (ring.maxDistance ** 2 - ring.minDistance ** 2));
  return { x: Math.round(spawnX + Math.cos(angle) * radius),
    z: Math.round(spawnZ + Math.sin(angle) * radius) };
}

function same(a: BlockPositionData, b: BlockPositionData): boolean {
  return a.x === b.x && a.y === b.y && a.z === b.z;
}

function sameSchedule(left: Schedule | undefined, right: Schedule): boolean {
  return left?.firstDelayMs === right.firstDelayMs && left.durationMs === right.durationMs &&
    left.intervalMs === right.intervalMs;
}
