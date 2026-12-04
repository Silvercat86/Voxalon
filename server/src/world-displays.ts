import { existsSync, readFileSync } from "node:fs";

export interface WorldDisplayText {
  x: number;
  y: number;
  width: number;
  height: number;
  text: string;
  textI18n?: { ru: string; en: string };
  fontSize: number;
  bold?: boolean;
  italic?: boolean;
  color: string;
  align?: "left" | "center" | "right";
  characterSpacing?: number;
  lineSpacing?: number;
  wrap?: boolean;
  role?: "auto_mine_timer";
}

export interface WorldDisplayDefinition {
  id: string;
  position: { x: number; y: number; z: number };
  width: number;
  height: number;
  orientation: { mode: "fixed"; yaw: number; pitch?: number; roll?: number } | { mode: "billboard" };
  backgroundColor: string;
  texts: WorldDisplayText[];
}

export interface WorldDisplay extends WorldDisplayDefinition {
  chunkX: number;
  chunkZ: number;
  revision: number;
}

export type WorldDisplayChange =
  | { kind: "upsert"; chunkX: number; chunkZ: number; display: WorldDisplay }
  | { kind: "remove"; chunkX: number; chunkZ: number; id: string; revision: number };

const colorPattern = /^#[0-9a-fA-F]{8}$/;
const idPattern = /^[a-zA-Z0-9][a-zA-Z0-9._:-]{0,95}$/;
const maxDisplaysPerChunk = 16;
const maxSnapshotBytes = 48 * 1024;

function within(value: unknown, min: number, max: number): value is number {
  return typeof value === "number" && Number.isFinite(value) && value >= min && value <= max;
}

function validText(value: WorldDisplayText, width: number, height: number): boolean {
  return value !== null && typeof value === "object" &&
    within(value.x, 0, width) && within(value.y, 0, height) &&
    within(value.width, 0.01, width) && within(value.height, 0.01, height) &&
    value.x + value.width <= width && value.y + value.height <= height &&
    typeof value.text === "string" && value.text.length <= 512 &&
    (value.textI18n === undefined ||
      (value.textI18n !== null && typeof value.textI18n === "object" &&
        typeof value.textI18n.ru === "string" && value.textI18n.ru.length <= 512 &&
        typeof value.textI18n.en === "string" && value.textI18n.en.length <= 512)) &&
    within(value.fontSize, 1, 256) && colorPattern.test(value.color) &&
    (value.bold === undefined || typeof value.bold === "boolean") &&
    (value.italic === undefined || typeof value.italic === "boolean") &&
    (value.wrap === undefined || typeof value.wrap === "boolean") &&
    (value.role === undefined || value.role === "auto_mine_timer") &&
    (value.align === undefined || ["left", "center", "right"].includes(value.align)) &&
    (value.characterSpacing === undefined || within(value.characterSpacing, -20, 100)) &&
    (value.lineSpacing === undefined || within(value.lineSpacing, -20, 100));
}

function validate(value: WorldDisplayDefinition): void {
  if (value === null || typeof value !== "object" ||
      typeof value.id !== "string" || !idPattern.test(value.id) ||
      value.position === null || typeof value.position !== "object" ||
      !within(value.position.x, -30_000_000, 30_000_000) ||
      !within(value.position.y, -1024, 1024) ||
      !within(value.position.z, -30_000_000, 30_000_000) ||
      !within(value.width, 0.1, 128) || !within(value.height, 0.1, 128) ||
      value.orientation === null || typeof value.orientation !== "object" ||
      (value.orientation.mode !== "billboard" &&
       (value.orientation.mode !== "fixed" || !within(value.orientation.yaw, -360, 360) ||
        (value.orientation.pitch !== undefined && !within(value.orientation.pitch, -360, 360)) ||
        (value.orientation.roll !== undefined && !within(value.orientation.roll, -360, 360)))) ||
      !colorPattern.test(value.backgroundColor) || !Array.isArray(value.texts) ||
      value.texts.length > 16 || value.texts.some(text => !validText(text, value.width, value.height)))
    throw new Error("Invalid world display definition");
}

function copy<T>(value: T): T { return structuredClone(value); }
function key(x: number, z: number): string { return `${x},${z}`; }

/** Server-owned definitions and live state; producers may upsert the same ID to change a timer or layout. */
export class WorldDisplayRegistry {
  private readonly byId = new Map<string, WorldDisplay>();
  private readonly byChunk = new Map<string, Set<string>>();
  private revision = 0;

  public constructor(private changed: (change: WorldDisplayChange) => void = () => {}) {}

  public static fromFile(path: string, changed: (change: WorldDisplayChange) => void = () => {}): WorldDisplayRegistry {
    const registry = new WorldDisplayRegistry();
    if (!existsSync(path)) {
      registry.changed = changed;
      return registry;
    }
    const document: unknown = JSON.parse(readFileSync(path, "utf8"));
    if (document === null || typeof document !== "object" ||
        (document as { version?: unknown }).version !== 1 ||
        !Array.isArray((document as { displays?: unknown }).displays) ||
        (document as { displays: unknown[] }).displays.length > 4096)
      throw new Error("Invalid world displays file");
    const definitions = (document as { displays: WorldDisplayDefinition[] }).displays;
    for (const definition of definitions) {
      validate(definition);
      if (registry.byId.has(definition.id)) throw new Error(`Duplicate world display: ${definition.id}`);
      registry.upsert(definition);
    }
    registry.changed = changed;
    return registry;
  }

  public upsert(definition: WorldDisplayDefinition): WorldDisplay {
    validate(definition);
    const chunkX = Math.floor(definition.position.x / 16);
    const chunkZ = Math.floor(definition.position.z / 16);
    const nextKey = key(chunkX, chunkZ);
    const previous = this.byId.get(definition.id);
    const moved = previous !== undefined && (previous.chunkX !== chunkX || previous.chunkZ !== chunkZ);
    if (previous === undefined || moved) {
      if ((this.byChunk.get(nextKey)?.size ?? 0) >= maxDisplaysPerChunk)
        throw new Error("World display chunk is full");
    }
    const nextRevision = this.revision + (moved ? 2 : 1);
    const display: WorldDisplay = { ...copy(definition), chunkX, chunkZ, revision: nextRevision };
    const nextDisplays = [...(this.byChunk.get(nextKey) ?? [])]
      .filter(id => id !== definition.id).map(id => this.byId.get(id)!);
    if (Buffer.byteLength(JSON.stringify({ chunkX, chunkZ, displays: [...nextDisplays, display] }), "utf8") > maxSnapshotBytes) {
      throw new Error("World display chunk snapshot is too large");
    }
    this.revision = nextRevision;
    if (moved && previous !== undefined) {
      const oldKey = key(previous.chunkX, previous.chunkZ);
      this.byChunk.get(oldKey)?.delete(previous.id);
      if (this.byChunk.get(oldKey)?.size === 0) this.byChunk.delete(oldKey);
      this.changed({ kind: "remove", chunkX: previous.chunkX, chunkZ: previous.chunkZ,
        id: previous.id, revision: nextRevision - 1 });
    }
    let chunk = this.byChunk.get(nextKey);
    if (chunk === undefined) this.byChunk.set(nextKey, chunk = new Set());
    chunk.add(display.id);
    this.byId.set(display.id, display);
    this.changed({ kind: "upsert", chunkX, chunkZ, display: copy(display) });
    return copy(display);
  }

  public remove(id: string): boolean {
    const previous = this.byId.get(id);
    if (previous === undefined) return false;
    this.byId.delete(id);
    const chunkKey = key(previous.chunkX, previous.chunkZ);
    this.byChunk.get(chunkKey)?.delete(id);
    if (this.byChunk.get(chunkKey)?.size === 0) this.byChunk.delete(chunkKey);
    this.changed({ kind: "remove", chunkX: previous.chunkX, chunkZ: previous.chunkZ,
      id, revision: ++this.revision });
    return true;
  }

  public get(id: string): WorldDisplay | undefined {
    const display = this.byId.get(id);
    return display === undefined ? undefined : copy(display);
  }

  public snapshot(chunkX: number, chunkZ: number): { chunkX: number; chunkZ: number; displays: WorldDisplay[] } {
    return { chunkX, chunkZ, displays: [...(this.byChunk.get(key(chunkX, chunkZ)) ?? [])]
      .sort().map(id => copy(this.byId.get(id)!)) };
  }
}
