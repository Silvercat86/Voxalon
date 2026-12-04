import { existsSync, readFileSync } from "node:fs";

export interface ZonePoint { x: number; y: number; z: number; }

export interface RandomTeleportZone {
  id: string;
  bounds: { min: ZonePoint; max: ZonePoint };
  action: { type: "random_teleport"; minRadius: number; maxRadius: number };
}

export interface FixedTeleportZone {
  id: string;
  bounds: { min: ZonePoint; max: ZonePoint };
  action: { type: "fixed_teleport"; destination: ZonePoint };
}

export type TriggerZone = RandomTeleportZone | FixedTeleportZone;

function validPoint(point: unknown): point is ZonePoint {
  if (point === null || typeof point !== "object") return false;
  const value = point as Partial<ZonePoint>;
  return [value.x, value.y, value.z].every(v => typeof v === "number" && Number.isFinite(v));
}

export function loadTriggerZones(path: string): TriggerZone[] {
  if (!existsSync(path)) return [];
  const document: unknown = JSON.parse(readFileSync(path, "utf8"));
  if (document === null || typeof document !== "object" ||
      (document as { version?: unknown }).version !== 1 ||
      !Array.isArray((document as { zones?: unknown }).zones))
    throw new Error(`Invalid trigger zones file: ${path}`);
  const zones = (document as { zones: unknown[] }).zones;
  if (zones.length > 256) throw new Error("Too many trigger zones");
  const ids = new Set<string>();
  return zones.map((raw, index) => {
    const zone = raw as Partial<TriggerZone> | null;
    const action = zone?.action;
    const validAction = action?.type === "random_teleport"
      ? Number.isFinite(action.minRadius) && Number.isFinite(action.maxRadius) &&
        action.minRadius >= 0 && action.maxRadius > action.minRadius
      : action?.type === "fixed_teleport" && validPoint(action.destination) &&
        Number.isSafeInteger(action.destination.y);
    if (zone === null || typeof zone !== "object" ||
        typeof zone.id !== "string" || !/^[a-zA-Z0-9][a-zA-Z0-9._:-]{0,95}$/.test(zone.id) ||
        ids.has(zone.id) || !validPoint(zone.bounds?.min) || !validPoint(zone.bounds?.max) ||
        zone.bounds.min.x >= zone.bounds.max.x || zone.bounds.min.y >= zone.bounds.max.y ||
        zone.bounds.min.z >= zone.bounds.max.z ||
        !validAction)
      throw new Error(`Invalid trigger zone at index ${index}`);
    ids.add(zone.id);
    return zone as TriggerZone;
  });
}

export function containsZone(zone: TriggerZone, point: ZonePoint): boolean {
  const { min, max } = zone.bounds;
  return point.x >= min.x && point.x < max.x &&
    point.y >= min.y && point.y < max.y && point.z >= min.z && point.z < max.z;
}

/** Per-player entry tracking. Repeated movement inside a zone fires once. */
export class ZoneEntryTracker {
  private readonly inside = new Set<string>();

  public constructor(private readonly zones: readonly TriggerZone[]) {}

  public update(point: ZonePoint): TriggerZone[] {
    const entered: TriggerZone[] = [];
    for (const zone of this.zones) {
      if (containsZone(zone, point)) {
        if (!this.inside.has(zone.id)) entered.push(zone);
        this.inside.add(zone.id);
      } else this.inside.delete(zone.id);
    }
    return entered;
  }
}
