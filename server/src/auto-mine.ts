import { createHash, randomUUID } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";
import type { BlockPositionData } from "./protocol";

export interface AutoMineDefinition {
  id: string;
  bounds: { minX: number; maxX: number; minZ: number; maxZ: number; bottomY: number; height: number };
  exit: { x: number; y: number; z: number };
  refreshIntervalSeconds: number;
  composition: Array<{ blockId: number; percent: number }>;
}

type StateDocument = { version: 1; mines: Record<string, { signature: string; nextAt: number }> };

function validMine(value: AutoMineDefinition): boolean {
  const b = value?.bounds;
  return typeof value?.id === "string" && /^[a-zA-Z0-9][a-zA-Z0-9._:-]{0,95}$/.test(value.id) &&
    b !== undefined && [b.minX, b.maxX, b.minZ, b.maxZ, b.bottomY, b.height].every(Number.isSafeInteger) &&
    b.minX <= b.maxX && b.minZ <= b.maxZ && b.bottomY >= 1 && b.height >= 1 &&
    b.bottomY + b.height <= 127 && (b.maxX - b.minX + 1) * (b.maxZ - b.minZ + 1) * b.height <= 50_000 &&
    value.exit !== undefined && [value.exit.x, value.exit.y, value.exit.z].every(Number.isFinite) &&
    Number.isSafeInteger(value.refreshIntervalSeconds) && value.refreshIntervalSeconds >= 10 &&
    Array.isArray(value.composition) && value.composition.length >= 1 && value.composition.length <= 32 &&
    value.composition.every(part => Number.isSafeInteger(part.blockId) && part.blockId > 1 &&
      Number.isFinite(part.percent) && part.percent > 0 && part.percent <= 100) &&
    new Set(value.composition.map(part => part.blockId)).size === value.composition.length &&
    Math.abs(value.composition.reduce((sum, part) => sum + part.percent, 0) - 100) < 1e-6;
}

export function loadAutoMines(path: string): AutoMineDefinition[] {
  if (!existsSync(path)) return [];
  const document: unknown = JSON.parse(readFileSync(path, "utf8"));
  if (document === null || typeof document !== "object" ||
      (document as { version?: unknown }).version !== 1 ||
      !Array.isArray((document as { mines?: unknown }).mines) ||
      (document as { mines: unknown[] }).mines.length > 16)
    throw new Error(`Invalid auto mine configuration: ${path}`);
  const mines = (document as { mines: AutoMineDefinition[] }).mines;
  if (mines.some(mine => !validMine(mine)) || new Set(mines.map(mine => mine.id)).size !== mines.length)
    throw new Error(`Invalid auto mine definition: ${path}`);
  return mines;
}

export function containsAutoMineBlock(mine: AutoMineDefinition, position: BlockPositionData): boolean {
  const b = mine.bounds;
  return position.x >= b.minX && position.x <= b.maxX &&
    position.z >= b.minZ && position.z <= b.maxZ &&
    position.y >= b.bottomY && position.y < b.bottomY + b.height;
}

export function intersectsAutoMinePlayer(mine: AutoMineDefinition,
  position: { x: number; y: number; z: number }, width = 0.3, height = 1.8): boolean {
  const b = mine.bounds;
  return position.x + width / 2 > b.minX && position.x - width / 2 < b.maxX + 1 &&
    position.z + width / 2 > b.minZ && position.z - width / 2 < b.maxZ + 1 &&
    position.y + height > b.bottomY && position.y < b.bottomY + b.height + 1;
}

export function formatAutoMineRemaining(nextAt: number, now: number): string {
  const seconds = Math.max(0, Math.ceil((nextAt - now) / 1000));
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor(seconds % 3600 / 60);
  const remainder = seconds % 60;
  const pad = (value: number) => String(value).padStart(2, "0");
  return hours > 0 ? `${hours}:${pad(minutes)}:${pad(remainder)}` : `${pad(minutes)}:${pad(remainder)}`;
}

/** Exact weighted counts, randomly spread through the volume. */
export function planAutoMineFill(mine: AutoMineDefinition, random: () => number = Math.random):
  Array<{ position: BlockPositionData; voxel: number }> {
  const b = mine.bounds;
  const volume = (b.maxX - b.minX + 1) * (b.maxZ - b.minZ + 1) * b.height;
  const portions = mine.composition.map((part, index) => {
    const exact = volume * part.percent / 100;
    return { index, blockId: part.blockId, count: Math.floor(exact), remainder: exact % 1 };
  });
  let remaining = volume - portions.reduce((sum, part) => sum + part.count, 0);
  for (const part of [...portions].sort((a, b) => b.remainder - a.remainder || a.index - b.index)) {
    if (remaining-- <= 0) break;
    part.count++;
  }
  const voxels = portions.flatMap(part => Array<number>(part.count).fill(part.blockId));
  for (let i = voxels.length - 1; i > 0; i--) {
    const j = Math.min(i, Math.max(0, Math.floor(random() * (i + 1))));
    [voxels[i], voxels[j]] = [voxels[j], voxels[i]];
  }
  const plan: Array<{ position: BlockPositionData; voxel: number }> = [];
  let index = 0;
  for (let y = b.bottomY; y < b.bottomY + b.height; y++)
    for (let z = b.minZ; z <= b.maxZ; z++)
      for (let x = b.minX; x <= b.maxX; x++)
        plan.push({ position: { x, y, z }, voxel: voxels[index++] });
  return plan;
}

export class AutoMineSystem {
  private readonly state: StateDocument;
  private busy = false;
  private retryAt = 0;

  public constructor(public readonly mines: readonly AutoMineDefinition[], private readonly statePath: string) {
    this.state = existsSync(statePath)
      ? JSON.parse(readFileSync(statePath, "utf8")) as StateDocument
      : { version: 1, mines: {} };
    if (this.state.version !== 1 || this.state.mines === null || typeof this.state.mines !== "object")
      throw new Error(`Invalid auto mine state: ${statePath}`);
  }

  public containsBlock(position: BlockPositionData): boolean {
    return this.mines.some(mine => containsAutoMineBlock(mine, position));
  }

  public nextRefreshAt(id: string): number | undefined {
    return this.state.mines[id]?.nextAt;
  }

  public async tick(now: number, refresh: (mine: AutoMineDefinition, now: number) => Promise<void>,
    intervalFor: (mine: AutoMineDefinition) => number = mine => mine.refreshIntervalSeconds * 1000): Promise<void> {
    if (this.busy || now < this.retryAt) return;
    this.busy = true;
    try {
      for (const mine of this.mines) {
        const signature = createHash("sha256").update(JSON.stringify(mine)).digest("hex");
        const saved = this.state.mines[mine.id];
        if (saved?.signature === signature && now < saved.nextAt) continue;
        const interval = intervalFor(mine);
        if (!Number.isFinite(interval) || interval < 10_000)
          throw new Error(`Invalid auto mine interval for ${mine.id}`);
        await refresh(mine, now);
        this.state.mines[mine.id] = { signature, nextAt: now + interval };
        this.save();
      }
    } catch (error) {
      this.retryAt = now + 30_000;
      throw error;
    } finally { this.busy = false; }
  }

  private save(): void {
    mkdirSync(dirname(this.statePath), { recursive: true });
    const temporary = `${this.statePath}.${randomUUID()}.tmp`;
    writeFileSync(temporary, JSON.stringify(this.state));
    renameSync(temporary, this.statePath);
  }
}
