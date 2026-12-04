import { DurableItemJournal, type DurableItemTransaction } from "./durable-item-journal";
import type { DurablePlayerState } from "./application/player-runtime-service";
import type { DropEntity } from "./drop-entity-store";
import type { InventorySnapshotData } from "./player-inventory";
import type { BlockPositionData } from "./protocol";
import type { FurnaceProcessingState } from "./block-entity-store";

export interface DurableDeathPayload {
  state: DurablePlayerState;
  drops: Array<Omit<DropEntity, "id">>;
}

export interface DurablePickupPayload {
  state: DurablePlayerState;
  removedDropId: number;
}

export interface DurableChestPayload {
  state: DurablePlayerState;
  position: BlockPositionData;
  chest: InventorySnapshotData;
}

export interface DurableFurnacePayload {
  state: DurablePlayerState;
  position: BlockPositionData;
  furnace: InventorySnapshotData;
  processing: FurnaceProcessingState;
}
export interface DurableFurnaceDestroyPayload {
  position: BlockPositionData;
  drops: Array<Omit<DropEntity, "id">>;
}

export interface DurableItemParticipant<TRuntime> {
  applyPlayerState(runtime: TRuntime, state: DurablePlayerState): void;
  persistPlayer(runtime: TRuntime): Promise<void>;
  ensureDrop(drop: Omit<DropEntity, "id">): void;
  removeDrop(id: number): void;
  flushDrops(): Promise<void>;
}

export interface DurableChestParticipant<TRuntime> {
  applyPlayerState(runtime: TRuntime, state: DurablePlayerState): void;
  persistPlayer(runtime: TRuntime): Promise<void>;
  applyChest(position: BlockPositionData, snapshot: InventorySnapshotData): void;
  flushChests(): Promise<void>;
}

export interface DurableFurnaceParticipant<TRuntime> {
  applyPlayerState(runtime: TRuntime, state: DurablePlayerState): void;
  persistPlayer(runtime: TRuntime): Promise<void>;
  applyFurnace(position: BlockPositionData, snapshot: InventorySnapshotData, processing: FurnaceProcessingState): void;
  flushFurnaces(): Promise<void>;
}
export interface DurableFurnaceDestroyParticipant {
  destroyFurnace(position: BlockPositionData): void;
  ensureDrop(drop: Omit<DropEntity, "id">): void;
  flushWorld(): Promise<void>;
  flushDrops(): Promise<void>;
}
/** Startup-only recovery participant. It deliberately has no ClientSession. */
export interface GlobalDurableFurnaceParticipant {
  persistPlayerState(playerId: string, state: DurablePlayerState): Promise<void>;
  applyFurnace(position: BlockPositionData, snapshot: InventorySnapshotData, processing: FurnaceProcessingState): boolean;
  flushFurnaces(): Promise<void>;
  destroyFurnace(position: BlockPositionData): void;
  ensureDrop(drop: Omit<DropEntity, "id">): void;
  flushWorld(): Promise<void>;
  flushDrops(): Promise<void>;
  anomaly(message: string, transaction: DurableItemTransaction<unknown>): void;
}

/**
 * Executes the small unsafe window around a synchronous journal intent write. The
 * mutation is allowed to construct its exact post-state payload, but any failure to
 * make that payload durable restores the caller's captured runtime checkpoint.
 */
export function beginDurableMutation<TPayload, TResult>(journal: DurableItemJournal,
    mutate: () => { transaction: DurableItemTransaction<TPayload>; result: TResult }, rollback: () => void):
    { transaction: DurableItemTransaction<TPayload>; result: TResult } {
  let mutated = false;
  try {
    const prepared = mutate();
    mutated = true;
    journal.begin(prepared.transaction);
    return prepared;
  } catch (error) {
    if (mutated) rollback();
    throw error;
  }
}

export async function completeDurableDeath<TRuntime>(journal: DurableItemJournal, transaction: DurableItemTransaction<DurableDeathPayload>,
    runtime: TRuntime, participant: DurableItemParticipant<TRuntime>): Promise<void> {
  participant.applyPlayerState(runtime, transaction.payload.state);
  await participant.persistPlayer(runtime);
  for (const drop of transaction.payload.drops) participant.ensureDrop(drop);
  await participant.flushDrops();
  journal.commit(transaction.id);
}

export async function completeDurablePickup<TRuntime>(journal: DurableItemJournal, transaction: DurableItemTransaction<DurablePickupPayload>,
    runtime: TRuntime, participant: DurableItemParticipant<TRuntime>): Promise<void> {
  participant.applyPlayerState(runtime, transaction.payload.state);
  await participant.persistPlayer(runtime);
  participant.removeDrop(transaction.payload.removedDropId);
  await participant.flushDrops();
  journal.commit(transaction.id);
}

export async function recoverDurableItemsForPlayer<TRuntime>(journal: DurableItemJournal, playerId: string, runtime: TRuntime,
    participant: DurableItemParticipant<TRuntime>): Promise<void> {
  for (const transaction of journal.forPlayer<DurableDeathPayload>(playerId, "death"))
    await completeDurableDeath(journal, transaction, runtime, participant);
  for (const transaction of journal.forPlayer<DurablePickupPayload>(playerId, "pickup"))
    await completeDurablePickup(journal, transaction, runtime, participant);
}

export async function completeDurableChest<TRuntime>(journal: DurableItemJournal, transaction: DurableItemTransaction<DurableChestPayload>,
    runtime: TRuntime, participant: DurableChestParticipant<TRuntime>): Promise<void> {
  participant.applyPlayerState(runtime, transaction.payload.state);
  await participant.persistPlayer(runtime);
  participant.applyChest(transaction.payload.position, transaction.payload.chest);
  await participant.flushChests();
  journal.commit(transaction.id);
}

export async function recoverDurableChestsForPlayer<TRuntime>(journal: DurableItemJournal, playerId: string, runtime: TRuntime,
    participant: DurableChestParticipant<TRuntime>): Promise<void> {
  for (const transaction of journal.forPlayer<DurableChestPayload>(playerId, "chest"))
    await completeDurableChest(journal, transaction, runtime, participant);
}

export async function completeDurableFurnace<TRuntime>(journal: DurableItemJournal,
    transaction: DurableItemTransaction<DurableFurnacePayload>, runtime: TRuntime,
    participant: DurableFurnaceParticipant<TRuntime>): Promise<void> {
  participant.applyPlayerState(runtime, transaction.payload.state);
  await participant.persistPlayer(runtime);
  participant.applyFurnace(transaction.payload.position, transaction.payload.furnace, transaction.payload.processing);
  await participant.flushFurnaces();
  journal.commit(transaction.id);
}

/** Normal server flow has already changed the in-memory player and furnace.
 * Persist it without re-applying the journal snapshot; applying it here would
 * allow a delayed older transaction to overwrite a newer runtime mutation. */
export async function finalizeDurableFurnace<TRuntime>(journal: DurableItemJournal,
    transaction: DurableItemTransaction<DurableFurnacePayload>, runtime: TRuntime,
    participant: DurableFurnaceParticipant<TRuntime>): Promise<void> {
  await participant.persistPlayer(runtime);
  await participant.flushFurnaces();
  journal.commit(transaction.id);
}

export async function recoverDurableFurnacesForPlayer<TRuntime>(journal: DurableItemJournal, playerId: string, runtime: TRuntime,
    participant: DurableFurnaceParticipant<TRuntime>): Promise<void> {
  for (const transaction of journal.forPlayer<DurableFurnacePayload>(playerId, "furnace"))
    await completeDurableFurnace(journal, transaction, runtime, participant);
}

export async function completeDurableFurnaceDestroy(journal: DurableItemJournal,
    transaction: DurableItemTransaction<DurableFurnaceDestroyPayload>, participant: DurableFurnaceDestroyParticipant): Promise<void> {
  participant.destroyFurnace(transaction.payload.position);
  for (const drop of transaction.payload.drops) participant.ensureDrop(drop);
  await participant.flushWorld();
  await participant.flushDrops();
  journal.commit(transaction.id);
}

export async function recoverDurableFurnaceDestroys(journal: DurableItemJournal,
    participant: DurableFurnaceDestroyParticipant): Promise<void> {
  for (const transaction of journal.all<DurableFurnaceDestroyPayload>("furnace_destroy"))
    await completeDurableFurnaceDestroy(journal, transaction, participant);
}

/**
 * Replays both furnace move and destruction intents in journal sequence order
 * before the server admits any player. This prevents a late owner login from
 * overwriting a newer move made by somebody else after restart.
 */
export async function recoverAllDurableFurnaces(journal: DurableItemJournal,
    participant: GlobalDurableFurnaceParticipant): Promise<{ moves: number; destroys: number }> {
  let moves = 0, destroys = 0;
  for (const transaction of journal.ordered()) {
    if (transaction.kind === "furnace") {
      const move = transaction as DurableItemTransaction<DurableFurnacePayload>;
      // A move after a durable destroy is impossible in normal queue ordering.
      // Treat a corrupt/legacy journal entry as resolved-without-application so
      // it cannot recreate the furnace or duplicate its already-dropped slots.
      if (!participant.applyFurnace(move.payload.position, move.payload.furnace, move.payload.processing)) {
        participant.anomaly("furnace_move_after_destroy_skipped", transaction);
        journal.commit(transaction.id);
        continue;
      }
      await participant.persistPlayerState(move.playerId, move.payload.state);
      await participant.flushFurnaces();
      journal.commit(transaction.id);
      moves++;
    } else if (transaction.kind === "furnace_destroy") {
      const destroy = transaction as DurableItemTransaction<DurableFurnaceDestroyPayload>;
      participant.destroyFurnace(destroy.payload.position);
      for (const drop of destroy.payload.drops) participant.ensureDrop(drop);
      await participant.flushWorld();
      await participant.flushDrops();
      journal.commit(transaction.id);
      destroys++;
    }
  }
  return { moves, destroys };
}
