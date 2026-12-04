import type { BlockPositionData } from "./protocol";

/**
 * Serializes asynchronous work for one physical furnace without creating a
 * global container lock.  Its boundary is the complete operation: validation,
 * journal intent, runtime slot mutation, persistence and broadcast.  A later
 * move can therefore never observe or persist past an older half-committed
 * move for the same physical furnace.
 */
export class FurnaceOperationQueue {
  private readonly tails = new Map<string, Promise<void>>();

  public get activeFurnaceCount(): number { return this.tails.size; }

  public run<T>(position: BlockPositionData, operation: () => Promise<T>): Promise<T> {
    const key = `${position.x}:${position.y}:${position.z}`;
    const previous = this.tails.get(key) ?? Promise.resolve();
    const next = previous.catch(() => undefined).then(operation);
    const tail = next.then(() => undefined, () => undefined);
    this.tails.set(key, tail);
    void tail.finally(() => {
      if (this.tails.get(key) === tail) this.tails.delete(key);
    });
    return next;
  }

  public async drain(): Promise<void> { await Promise.all([...this.tails.values()]); }
}
