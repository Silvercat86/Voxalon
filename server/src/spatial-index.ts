export class SpatialIndex<T> {
  private readonly cells = new Map<string, Set<T>>();
  private readonly membership = new Map<T, string>();

  public constructor(private readonly cellSize: number) {
    if (!Number.isFinite(cellSize) || cellSize <= 0) throw new Error("Spatial cell size must be positive");
  }

  public update(item: T, x: number, z: number): void {
    const nextKey = this.key(Math.floor(x / this.cellSize), Math.floor(z / this.cellSize));
    const previousKey = this.membership.get(item);
    if (previousKey === nextKey) return;
    if (previousKey !== undefined) this.removeFromCell(item, previousKey);

    let cell = this.cells.get(nextKey);
    if (cell === undefined) this.cells.set(nextKey, cell = new Set<T>());
    cell.add(item);
    this.membership.set(item, nextKey);
  }

  public remove(item: T): void {
    const key = this.membership.get(item);
    if (key === undefined) return;
    this.removeFromCell(item, key);
    this.membership.delete(item);
  }

  public forEachNearby(x: number, z: number, visit: (item: T) => void): void {
    this.forEachWithinRadius(x, z, this.cellSize, visit);
  }

  public forEachWithinRadius(x: number, z: number, radius: number, visit: (item: T) => void): void {
    const centerX = Math.floor(x / this.cellSize);
    const centerZ = Math.floor(z / this.cellSize);
    const cellRadius = Math.max(0, Math.ceil(radius / this.cellSize));
    for (let offsetX = -cellRadius; offsetX <= cellRadius; offsetX++)
    for (let offsetZ = -cellRadius; offsetZ <= cellRadius; offsetZ++) {
      const cell = this.cells.get(this.key(centerX + offsetX, centerZ + offsetZ));
      if (cell === undefined) continue;
      for (const item of cell) visit(item);
    }
  }

  private removeFromCell(item: T, key: string): void {
    const cell = this.cells.get(key);
    if (cell === undefined) return;
    cell.delete(item);
    if (cell.size === 0) this.cells.delete(key);
  }

  private key(x: number, z: number): string {
    return `${x},${z}`;
  }
}
