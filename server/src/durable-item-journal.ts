import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";

export interface DurableItemTransaction<T> {
  id: string;
  kind: "death" | "pickup" | "chest" | "furnace" | "furnace_destroy";
  playerId: string;
  payload: T;
  createdAt: number;
  /** Durable total order for startup replay. */
  sequence?: number;
}

type StoredJournal = { version: number; nextSequence?: number; transactions: DurableItemTransaction<unknown>[] };

// The journal is intentionally synchronous: reaching `begin` is the durable intent
// boundary. Runtime stores may flush asynchronously afterwards and replay safely.
export class DurableItemJournal {
  private readonly transactions = new Map<string, DurableItemTransaction<unknown>>();
  private nextSequence = 1;

  public constructor(private readonly path: string) { this.load(); }

  public begin<T>(transaction: DurableItemTransaction<T>): void {
    if (this.transactions.has(transaction.id)) throw new Error(`Duplicate durable transaction ${transaction.id}`);
    // Sequence is assigned by the synchronously persisted intent boundary, not
    // Date.now(), so startup replay remains deterministic across players.
    transaction.sequence = this.nextSequence++;
    this.transactions.set(transaction.id, transaction);
    try {
      this.persist();
    } catch (error) {
      // The write is the intent boundary. Never retain an in-memory transaction that
      // was not made durable, or a later commit/recovery could accept phantom state.
      this.transactions.delete(transaction.id);
      this.nextSequence--;
      throw error;
    }
  }

  public commit(id: string): void {
    if (!this.transactions.delete(id)) return;
    this.persist();
  }

  public forPlayer<T>(playerId: string, kind: DurableItemTransaction<T>["kind"]): DurableItemTransaction<T>[] {
    return [...this.transactions.values()]
      .filter(value => value.playerId === playerId && value.kind === kind)
      .map(value => value as DurableItemTransaction<T>);
  }
  public all<T>(kind: DurableItemTransaction<T>["kind"]): DurableItemTransaction<T>[] {
    return this.ordered().filter(value => value.kind === kind).map(value => value as DurableItemTransaction<T>);
  }
  /** All pending transactions in their original durable global order. */
  public ordered(): DurableItemTransaction<unknown>[] {
    return [...this.transactions.values()].sort((left, right) => (left.sequence ?? 0) - (right.sequence ?? 0));
  }

  private load(): void {
    if (!existsSync(this.path)) return;
    const stored = JSON.parse(readFileSync(this.path, "utf8")) as Partial<StoredJournal> & { version?: number; transactions?: DurableItemTransaction<unknown>[] };
    if ((stored.version !== 1 && stored.version !== 2) || !Array.isArray(stored.transactions)) throw new Error("Unsupported durable item journal");
    let legacySequence = 1;
    for (const transaction of stored.transactions) {
      if (!transaction || typeof transaction.id !== "string" || typeof transaction.playerId !== "string" ||
          (transaction.kind !== "death" && transaction.kind !== "pickup" && transaction.kind !== "chest" && transaction.kind !== "furnace" && transaction.kind !== "furnace_destroy")) throw new Error("Invalid durable item journal entry");
      const sequence = Number.isSafeInteger(transaction.sequence) && transaction.sequence! > 0 ? transaction.sequence! : legacySequence;
      transaction.sequence = sequence;
      legacySequence = Math.max(legacySequence + 1, sequence + 1);
      this.transactions.set(transaction.id, transaction);
    }
    this.nextSequence = Math.max(legacySequence, Number.isSafeInteger(stored.nextSequence) ? stored.nextSequence! : 1);
  }

  private persist(): void {
    mkdirSync(dirname(this.path), { recursive: true });
    const temporary = `${this.path}.tmp`;
    writeFileSync(temporary, JSON.stringify({ version: 2, nextSequence: this.nextSequence, transactions: this.ordered() } satisfies StoredJournal));
    renameSync(temporary, this.path);
  }
}
