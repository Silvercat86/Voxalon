export const HOTBAR_SLOT_COUNT = 6;
export const MAIN_SLOT_COUNT = 18;
export const INVENTORY_SLOT_COUNT = HOTBAR_SLOT_COUNT + MAIN_SLOT_COUNT;
export const DEFAULT_MAX_STACK = 64;

export interface InventorySlotData {
  itemId: number;
  count: number;
  components?: CompoundTag;
}

export interface InventorySnapshotData {
  revision: number;
  selectedHotbarSlot: number;
  slots: InventorySlotData[];
  /** One-time capacity migration items, persisted until the server drops them in-world. */
  migrationOverflow?: InventorySlotData[];
}

export interface InventorySlotChange extends InventorySlotData {
  slot: number;
}

export interface StarterItemData {
  itemId: number;
  count: number;
  slot?: number;
  components?: CompoundTag;
}

export interface CraftingStackData { itemId: number; count: number; }
export interface CraftingResultData extends CraftingStackData { components?: CompoundTag; }

export class PlayerInventory {
  private readonly slots: InventorySlotData[];
  private migrationOverflow: InventorySlotData[] = [];
  private selectedHotbarSlot = 0;
  private revision = 0;

  public constructor(snapshot?: Partial<InventorySnapshotData>) {
    this.slots = Array.from({ length: INVENTORY_SLOT_COUNT }, (_, slot) =>
      PlayerInventory.sanitizeSlot(snapshot?.slots?.[slot]),
    );
    const legacyOverflow = [
      ...(snapshot?.slots?.slice(INVENTORY_SLOT_COUNT) ?? []),
      ...(snapshot?.migrationOverflow ?? []),
    ].map(value => PlayerInventory.sanitizeSlot(value)).filter(value => value.itemId !== 0);
    for (const item of legacyOverflow) {
      const remainder = this.storeMigratedItem(item);
      if (remainder !== null) this.migrationOverflow.push(remainder);
    }
    if (Number.isInteger(snapshot?.selectedHotbarSlot) &&
        snapshot!.selectedHotbarSlot! >= 0 && snapshot!.selectedHotbarSlot! < HOTBAR_SLOT_COUNT) {
      this.selectedHotbarSlot = snapshot!.selectedHotbarSlot!;
    }
    if (Number.isInteger(snapshot?.revision) && snapshot!.revision! >= 0)
      this.revision = snapshot!.revision!;
  }

  public get Revision(): number { return this.revision; }
  public get SelectedHotbarSlot(): number { return this.selectedHotbarSlot; }

  public snapshot(): InventorySnapshotData {
    return {
      revision: this.revision,
      selectedHotbarSlot: this.selectedHotbarSlot,
      slots: this.slots.map(slot => PlayerInventory.cloneSlot(slot)),
      ...(this.migrationOverflow.length === 0 ? {} : {
        migrationOverflow: this.migrationOverflow.map(slot => PlayerInventory.cloneSlot(slot)),
      }),
    };
  }

  public takeMigrationOverflow(): InventorySlotData[] {
    const result = this.migrationOverflow.map(slot => PlayerInventory.cloneSlot(slot));
    this.migrationOverflow = [];
    return result;
  }

  private storeMigratedItem(item: InventorySlotData): InventorySlotData | null {
    let remaining = item.count;
    const maximumStack = maximumStackForItem(item.itemId);
    for (const slot of this.slots) {
      if (slot.itemId !== item.itemId || !itemComponentsEqual(slot.components, item.components) || slot.count >= maximumStack) continue;
      const moved = Math.min(maximumStack - slot.count, remaining);
      slot.count += moved;
      remaining -= moved;
      if (remaining === 0) return null;
    }
    for (const slot of this.slots) {
      if (slot.itemId !== 0) continue;
      const moved = Math.min(maximumStack, remaining);
      slot.itemId = item.itemId;
      slot.count = moved;
      slot.components = cloneItemComponents(item.components);
      remaining -= moved;
      if (remaining === 0) return null;
    }
    return { itemId: item.itemId, count: remaining, ...(item.components === undefined ? {} : { components: cloneItemComponents(item.components) }) };
  }

  public selectHotbarSlot(slot: number): boolean {
    if (!Number.isInteger(slot) || slot < 0 || slot >= HOTBAR_SLOT_COUNT) return false;
    this.selectedHotbarSlot = slot;
    return true;
  }

  public selected(): InventorySlotData {
    return { ...this.slots[this.selectedHotbarSlot] };
  }

  public slot(index: number): InventorySlotData | null {
    return this.validSlot(index) ? PlayerInventory.cloneSlot(this.slots[index]) : null;
  }

  public swapExternal(index: number, external: InventorySlotData): { inventory: InventorySlotChange; external: InventorySlotData } | null {
    if (!this.validSlot(index)) return null;
    const current = PlayerInventory.cloneSlot(this.slots[index]);
    this.slots[index] = PlayerInventory.sanitizeSlot(external);
    this.revision = (this.revision + 1) >>> 0;
    return { inventory: PlayerInventory.change(index, this.slots[index]), external: current };
  }

  public moveExternal(index: number, external: InventorySlotData, count: number, inventoryIsSource: boolean):
      { inventory: InventorySlotChange; external: InventorySlotData } | null {
    if (!this.validSlot(index) || !Number.isInteger(count) || count < 0) return null;
    const inventory = PlayerInventory.cloneSlot(this.slots[index]);
    const outside = PlayerInventory.cloneSlot(external);
    const source = inventoryIsSource ? inventory : outside;
    const destination = inventoryIsSource ? outside : inventory;
    if (!moveSlotItems(source, destination, count)) return null;
    this.slots[index] = inventory;
    this.revision = (this.revision + 1) >>> 0;
    return { inventory: PlayerInventory.change(index, inventory), external: outside };
  }

  public isEmpty(): boolean {
    return this.slots.every(slot => slot.itemId === 0 || slot.count === 0);
  }

  public takeAll(): { drops: InventorySlotData[]; changes: InventorySlotChange[] } {
    const drops: InventorySlotData[] = [];
    const changes: InventorySlotChange[] = [];
    for (let slot = 0; slot < this.slots.length; slot++) {
      const value = this.slots[slot];
      if (value.itemId === 0 || value.count === 0) continue;
      drops.push(PlayerInventory.cloneSlot(value));
      this.slots[slot] = { itemId: 0, count: 0 };
      changes.push(PlayerInventory.change(slot, this.slots[slot]));
    }
    if (changes.length > 0) this.revision = (this.revision + 1) >>> 0;
    return { drops, changes };
  }

  public grant(items: readonly StarterItemData[]): boolean {
    const positioned = items.filter(item => item.slot !== undefined);
    const occupied = new Set<number>();
    for (const item of positioned) {
      if (!PlayerInventory.validItem(item.itemId) || !Number.isInteger(item.count) || item.count <= 0 ||
          item.count > maximumStackForItem(item.itemId) || !Number.isInteger(item.slot) || item.slot! < 0 ||
          item.slot! >= INVENTORY_SLOT_COUNT || occupied.has(item.slot!) || this.slots[item.slot!].itemId !== 0)
        return false;
      validateItemComponents(item.components);
      occupied.add(item.slot!);
    }
    for (const item of positioned) {
      this.slots[item.slot!] = PlayerInventory.sanitizeSlot(item);
    }
    for (const item of items) {
      if (item.slot === undefined && this.add(item.itemId, item.count, item.components) === null) return false;
    }
    if (positioned.length > 0) this.revision = (this.revision + 1) >>> 0;
    return true;
  }

  public ensureMinimum(items: readonly StarterItemData[]): boolean {
    let changed = false;
    for (const item of items) {
      const existing = this.slots.reduce((sum, slot) =>
        sum + (slot.itemId === item.itemId && itemComponentsEqual(slot.components, item.components) ? slot.count : 0), 0);
      const missing = item.count - existing;
      if (missing <= 0) continue;
      if (this.add(item.itemId, missing, item.components) === null) return changed;
      changed = true;
    }
    return changed;
  }

  public craft(ingredients: readonly CraftingStackData[], result: CraftingResultData, crafts = 1): InventorySlotChange[] | null {
    if (!Array.isArray(ingredients) || ingredients.length === 0 || !Number.isInteger(crafts) || crafts <= 0 || crafts > 64 ||
        !PlayerInventory.validItem(result.itemId) || !Number.isInteger(result.count) || result.count <= 0)
      return null;
    const resultComponents = cloneItemComponents(result.components);
    const required = new Map<number, number>();
    for (const ingredient of ingredients) {
      if (!ingredient || !PlayerInventory.validItem(ingredient.itemId) || !Number.isInteger(ingredient.count) || ingredient.count <= 0)
        return null;
      required.set(ingredient.itemId, (required.get(ingredient.itemId) ?? 0) + ingredient.count * crafts);
    }
    const working = this.slots.map(slot => PlayerInventory.cloneSlot(slot));
    for (const [itemId, count] of required) {
      const available = working.reduce((sum, slot) => sum + (slot.itemId === itemId ? slot.count : 0), 0);
      if (available < count) return null;
      let remaining = count;
      for (const slot of working) {
        if (slot.itemId !== itemId || remaining === 0) continue;
        const removed = Math.min(slot.count, remaining);
        slot.count -= removed; remaining -= removed;
        if (slot.count === 0) { slot.itemId = 0; slot.components = undefined; }
      }
    }
    let outputRemaining = result.count * crafts;
    const maximumStack = maximumStackForItem(result.itemId);
    for (const slot of working) {
      if (slot.itemId !== result.itemId || !itemComponentsEqual(slot.components, resultComponents) || slot.count >= maximumStack) continue;
      const added = Math.min(maximumStack - slot.count, outputRemaining);
      slot.count += added; outputRemaining -= added;
      if (outputRemaining === 0) break;
    }
    for (const slot of working) {
      if (outputRemaining === 0) break;
      if (slot.itemId !== 0) continue;
      const added = Math.min(maximumStack, outputRemaining);
      slot.itemId = result.itemId; slot.count = added; slot.components = cloneItemComponents(resultComponents); outputRemaining -= added;
    }
    if (outputRemaining !== 0) return null;

    const changes: InventorySlotChange[] = [];
    for (let index = 0; index < this.slots.length; index++) {
      const before = this.slots[index], after = working[index];
      if (before.itemId === after.itemId && before.count === after.count && itemComponentsEqual(before.components, after.components)) continue;
      this.slots[index] = PlayerInventory.cloneSlot(after);
      changes.push(PlayerInventory.change(index, after));
    }
    this.revision = (this.revision + 1) >>> 0;
    return changes;
  }

  public canAdd(itemId: number, count = 1, components?: CompoundTag): boolean {
    if (!PlayerInventory.validItem(itemId) || !Number.isInteger(count) || count <= 0) return false;
    const maximumStack = maximumStackForItem(itemId);
    let capacity = 0;
    for (const slot of this.slots) {
      if (slot.itemId === itemId && itemComponentsEqual(slot.components, components)) capacity += maximumStack - slot.count;
      else if (slot.itemId === 0) capacity += maximumStack;
      if (capacity >= count) return true;
    }
    return false;
  }

  public add(itemId: number, count = 1, components?: CompoundTag): InventorySlotChange[] | null {
    components = cloneItemComponents(components);
    if (!this.canAdd(itemId, count, components)) return null;
    const maximumStack = maximumStackForItem(itemId);
    const changes: InventorySlotChange[] = [];
    let remaining = count;
    for (let slot = 0; slot < this.slots.length && remaining > 0; slot++) {
      const value = this.slots[slot];
      if (value.itemId !== itemId || value.count >= maximumStack || !itemComponentsEqual(value.components, components)) continue;
      const added = Math.min(maximumStack - value.count, remaining);
      value.count += added;
      remaining -= added;
      changes.push(PlayerInventory.change(slot, value));
    }
    for (let slot = 0; slot < this.slots.length && remaining > 0; slot++) {
      const value = this.slots[slot];
      if (value.itemId !== 0) continue;
      const added = Math.min(maximumStack, remaining);
      value.itemId = itemId;
      value.count = added;
      if (components !== undefined) value.components = cloneItemComponents(components);
      remaining -= added;
      changes.push(PlayerInventory.change(slot, value));
    }
    this.revision = (this.revision + 1) >>> 0;
    return changes;
  }

  public consumeSelected(itemId: number, count = 1): InventorySlotChange | null {
    if (!PlayerInventory.validItem(itemId) || !Number.isInteger(count) || count <= 0) return null;
    const value = this.slots[this.selectedHotbarSlot];
    if (value.itemId !== itemId || value.count < count) return null;
    value.count -= count;
    if (value.count === 0) {
      value.itemId = 0;
      value.components = undefined;
    }
    this.revision = (this.revision + 1) >>> 0;
    return PlayerInventory.change(this.selectedHotbarSlot, value);
  }

  /** Removes matching items across the inventory without trusting a client slot. */
  public remove(itemId: number, count = 1, components?: CompoundTag): InventorySlotChange[] | null {
    if (!PlayerInventory.validItem(itemId) || !Number.isInteger(count) || count <= 0) return null;
    const available = this.count(itemId, components);
    if (available < count) return null;
    const changes: InventorySlotChange[] = [];
    let remaining = count;
    for (let index = 0; index < this.slots.length && remaining > 0; index++) {
      const slot = this.slots[index];
      if (slot.itemId !== itemId || (components !== undefined && !itemComponentsEqual(slot.components, components))) continue;
      const removed = Math.min(slot.count, remaining);
      slot.count -= removed;
      remaining -= removed;
      if (slot.count === 0) { slot.itemId = 0; slot.components = undefined; }
      changes.push(PlayerInventory.change(index, slot));
    }
    this.revision = (this.revision + 1) >>> 0;
    return changes;
  }

  public count(itemId: number, components?: CompoundTag): number {
    if (!PlayerInventory.validItem(itemId)) return 0;
    return this.slots.reduce((sum, slot) => sum +
      (slot.itemId === itemId && (components === undefined || itemComponentsEqual(slot.components, components)) ? slot.count : 0), 0);
  }

  public move(sourceSlot: number, destinationSlot: number, count = 0): InventorySlotChange[] | null {
    if (!this.validSlot(sourceSlot) || !this.validSlot(destinationSlot) || sourceSlot === destinationSlot ||
        !Number.isInteger(count) || count < 0) return null;
    const source = this.slots[sourceSlot];
    const destination = this.slots[destinationSlot];
    if (source.itemId === 0 || source.count === 0) return null;
    let moving = count === 0 ? source.count : Math.min(count, source.count);

    if (destination.itemId === 0) {
      destination.itemId = source.itemId;
      destination.count = moving;
      destination.components = cloneItemComponents(source.components);
      source.count -= moving;
      if (source.count === 0) {
        source.itemId = 0;
        source.components = undefined;
      }
    } else if (destination.itemId === source.itemId && itemComponentsEqual(destination.components, source.components)) {
      const available = maximumStackForItem(source.itemId) - destination.count;
      if (available <= 0) return null;
      moving = Math.min(moving, available);
      destination.count += moving;
      source.count -= moving;
      if (source.count === 0) {
        source.itemId = 0;
        source.components = undefined;
      }
    } else {
      if (count > 0 && count < source.count) return null;
      const oldSource = { ...source };
      source.itemId = destination.itemId;
      source.count = destination.count;
      source.components = cloneItemComponents(destination.components);
      destination.itemId = oldSource.itemId;
      destination.count = oldSource.count;
      destination.components = cloneItemComponents(oldSource.components);
    }
    this.revision = (this.revision + 1) >>> 0;
    return [
      PlayerInventory.change(sourceSlot, source),
      PlayerInventory.change(destinationSlot, destination),
    ];
  }

  private static sanitizeSlot(value?: InventorySlotData): InventorySlotData {
    if (value === undefined) return { itemId: 0, count: 0 };
    const migrated = migrateLegacyMeteorShard(value);
    const itemId = migrated.itemId === 1806 ? 50 : migrated.itemId;
    if (!PlayerInventory.validItem(itemId) ||
        !Number.isInteger(value.count) || value.count <= 0 || value.count > maximumStackForItem(itemId)) {
      return { itemId: 0, count: 0 };
    }
    const components = validateItemComponents(migrated.components);
    return components === undefined ? { itemId, count: value.count } :
      { itemId, count: value.count, components };
  }

  private static validItem(itemId: number): boolean {
    return Number.isInteger(itemId) && itemId > 0 && itemId <= 0xffff && isKnownItem(itemId);
  }

  private validSlot(slot: number): boolean {
    return Number.isInteger(slot) && slot >= 0 && slot < this.slots.length;
  }

  private static cloneSlot(slot: InventorySlotData): InventorySlotData {
    const components = cloneItemComponents(slot.components);
    return components === undefined ? { itemId: slot.itemId, count: slot.count } :
      { itemId: slot.itemId, count: slot.count, components };
  }

  private static change(slot: number, value: InventorySlotData): InventorySlotChange {
    return { slot, ...PlayerInventory.cloneSlot(value) };
  }
}

export function moveSlotItems(source: InventorySlotData, destination: InventorySlotData, count = 0): boolean {
  if (!Number.isInteger(count) || count < 0 || source.itemId === 0 || source.count <= 0) return false;
  let moving = count === 0 ? source.count : Math.min(count, source.count);
  if (destination.itemId === 0 || destination.count <= 0) {
    destination.itemId = source.itemId;
    destination.count = moving;
    destination.components = cloneItemComponents(source.components);
  } else if (destination.itemId === source.itemId && itemComponentsEqual(destination.components, source.components)) {
    const capacity = maximumStackForItem(source.itemId) - destination.count;
    if (capacity <= 0) return false;
    moving = Math.min(moving, capacity);
    destination.count += moving;
  } else {
    if (count > 0 && count < source.count) return false;
    const oldItemId = source.itemId, oldCount = source.count, oldComponents = cloneItemComponents(source.components);
    source.itemId = destination.itemId; source.count = destination.count;
    source.components = cloneItemComponents(destination.components);
    destination.itemId = oldItemId; destination.count = oldCount; destination.components = oldComponents;
    return true;
  }
  source.count -= moving;
  if (source.count === 0) { source.itemId = 0; source.components = undefined; }
  return true;
}
import { cloneItemComponents, CompoundTag, itemComponentsEqual, validateItemComponents } from "./item-tags";
import { isKnownItem, maximumStackForItem } from "./content-registry";
import { migrateLegacyMeteorShard } from "./meteor-scrap";
