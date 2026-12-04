import { createHash } from "node:crypto";
import { mkdir, readFile, rename, writeFile } from "node:fs/promises";
import { dirname, join } from "node:path";
import { InventorySnapshotData, PlayerInventory, StarterItemData } from "./player-inventory";

interface StoredInventory extends InventorySnapshotData {
  version: 1;
  starterGranted?: boolean;
}

export class InventoryStore {
  private writeChain: Promise<void> = Promise.resolve();

  public constructor(
    private readonly directory: string,
    private readonly starterItems: readonly StarterItemData[] = [],
  ) {}

  public async load(playerId: string): Promise<PlayerInventory> {
    try {
      const stored = JSON.parse(await readFile(this.path(playerId), "utf8")) as Partial<StoredInventory>;
      if (stored.version !== 1) throw new Error("Unsupported inventory version");
      const inventory = new PlayerInventory(stored);
      if (stored.starterGranted !== true) {
        if (inventory.isEmpty()) inventory.grant(this.starterItems);
        await this.save(playerId, inventory);
      }
      return inventory;
    } catch (error) {
      const code = (error as NodeJS.ErrnoException).code;
      if (code !== "ENOENT") console.error(`Failed to load inventory for ${this.key(playerId)}`, error);
      const inventory = new PlayerInventory();
      inventory.grant(this.starterItems);
      await this.save(playerId, inventory);
      return inventory;
    }
  }

  public save(playerId: string, inventory: PlayerInventory): Promise<void> {
    const path = this.path(playerId);
    const value: StoredInventory = { version: 1, starterGranted: true, ...inventory.snapshot() };
    this.writeChain = this.writeChain.then(async () => {
      await mkdir(dirname(path), { recursive: true });
      const temporary = `${path}.tmp`;
      await writeFile(temporary, JSON.stringify(value));
      await rename(temporary, path);
    }).catch(error => console.error(`Failed to save inventory for ${this.key(playerId)}`, error));
    return this.writeChain;
  }

  public flush(): Promise<void> {
    return this.writeChain;
  }

  private path(playerId: string): string {
    return join(this.directory, `${this.key(playerId)}.json`);
  }

  private key(playerId: string): string {
    return createHash("sha256").update(playerId).digest("hex");
  }
}
