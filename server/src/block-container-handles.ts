import type { BlockPositionData } from "./protocol";

export type ContainerHash = (position: BlockPositionData) => number;
export function blockPositionKey(position: BlockPositionData): string {
  return `${position.x}:${position.y}:${position.z}`;
}

function defaultHash(position: BlockPositionData): number {
  let hash = 2166136261;
  for (const value of [position.x, position.y, position.z]) {
    hash ^= value; hash = Math.imul(hash, 16777619);
  }
  return hash >>> 0;
}

/**
 * Collision-free server truth identity with a stable uint transport handle.
 *
 * Handles are deliberately reserved until process restart.  A destroyed block
 * container therefore cannot make a stale client packet address a newly placed
 * container at a different position.  The maps are bounded by the number of
 * distinct positions opened during this server process, and are intentionally
 * recreated on restart.
 */
export class BlockContainerHandles {
  private readonly positionToHandle = new Map<string, number>();
  private readonly handleToPosition = new Map<number, string>();
  private collisionsResolved = 0;
  private allocationFailures = 0;
  public constructor(private readonly hash: ContainerHash = defaultHash,
    private readonly maximumHandle = 0xffffffff) {
    if (!Number.isInteger(maximumHandle) || maximumHandle < 1 || maximumHandle > 0xffffffff)
      throw new RangeError("maximumHandle must be a non-zero uint32");
  }

  public get reservedCount(): number { return this.positionToHandle.size; }
  public get collisionCount(): number { return this.collisionsResolved; }
  public get allocationFailureCount(): number { return this.allocationFailures; }

  public handle(position: BlockPositionData): number {
    const key = blockPositionKey(position);
    const known = this.positionToHandle.get(key);
    if (known !== undefined) return known;
    let candidate = this.hash(position) >>> 0;
    // Keep test seams and constrained allocators from producing candidates
    // outside their explicitly configured address space.
    candidate = candidate === 0 ? 1 : ((candidate - 1) % this.maximumHandle) + 1;
    const firstCandidate = candidate;
    // 0 is reserved for the player container and must never identify a block.
    while (this.handleToPosition.has(candidate) && this.handleToPosition.get(candidate) !== key) {
      this.collisionsResolved++;
      candidate = candidate === this.maximumHandle ? 1 : candidate + 1;
      if (candidate === firstCandidate) {
        this.allocationFailures++;
        throw new RangeError("block container handle space exhausted");
      }
    }
    this.positionToHandle.set(key, candidate);
    this.handleToPosition.set(candidate, key);
    return candidate;
  }

  public positionKey(handle: number): string | undefined { return this.handleToPosition.get(handle >>> 0); }
}
