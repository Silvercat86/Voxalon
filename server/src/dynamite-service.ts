import { BlockPositionData } from "./protocol";
import { DYNAMITE_FUSE_MS, DynamiteTier } from "./dynamite-profile";

export interface DynamiteEntity {
  id: number;
  ownerEntityId: number;
  block: BlockPositionData;
  position: { x: number; y: number; z: number };
  fuseAt: number;
  fuseDurationMs: number;
  tier: DynamiteTier;
}

/** Armed blocks are transient entities; the terrain chunk is never changed. */
export class DynamiteService {
  private readonly entities = new Map<number, DynamiteEntity>();
  private nextId = 1;

  public constructor(private readonly maximumEntities = 64) {}

  public all(): DynamiteEntity[] { return [...this.entities.values()].map(entity => ({
    ...entity, block: { ...entity.block }, position: { ...entity.position },
  })); }

  public occupies(block: BlockPositionData): boolean {
    return [...this.entities.values()].some(entity =>
      entity.block.x === block.x && entity.block.y === block.y && entity.block.z === block.z);
  }

  public remove(id: number): void { this.entities.delete(id); }

  public spawn(block: BlockPositionData, now: number, ownerEntityId = 0,
      tier: DynamiteTier = "normal"): DynamiteEntity | undefined {
    if (this.entities.size >= this.maximumEntities || this.occupies(block) ||
        ![block.x, block.y, block.z, now, ownerEntityId].every(Number.isSafeInteger) || ownerEntityId < 0)
      return undefined;
    const fuseDurationMs = DYNAMITE_FUSE_MS[tier];
    const entity: DynamiteEntity = { id: this.nextId++, ownerEntityId, block: { ...block },
      position: { x: block.x + .5, y: block.y + .5, z: block.z + .5 },
      fuseAt: now + fuseDurationMs, fuseDurationMs, tier };
    this.entities.set(entity.id, entity);
    return { ...entity, block: { ...entity.block }, position: { ...entity.position } };
  }

  public step(now: number): DynamiteEntity[] {
    const detonated: DynamiteEntity[] = [];
    for (const entity of this.entities.values()) {
      if (now < entity.fuseAt) continue;
      detonated.push({ ...entity, block: { ...entity.block }, position: { ...entity.position } });
      this.entities.delete(entity.id);
    }
    return detonated;
  }
}
