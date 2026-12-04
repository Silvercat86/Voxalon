export interface EventUiPrimitive {
  kind: "title" | "timer" | "status" | "compass" | "distance";
  x: number;
  y: number;
  width: number;
  height: number;
  fontSize?: number;
  minFontSize?: number;
  bold?: boolean;
  italic?: boolean;
  underline?: boolean;
  color?: string;
  align?: "left" | "center" | "right";
  characterSpacing?: number;
  lineSpacing?: number;
  autoSize?: boolean;
  wrap?: boolean;
}

export interface EventUiEntry {
  id: string;
  kind: string;
  template?: "event_card_v1";
  zone?: "top_center_events";
  width?: number;
  height?: number;
  background?: "button_pressed";
  backgroundTint?: string;
  primitives?: EventUiPrimitive[];
  hasTarget?: boolean;
  targetX?: number;
  targetY?: number;
  targetZ?: number;
  title: string;
  titleI18n?: { ru: string; en: string };
  description: string;
  descriptionI18n?: { ru: string; en: string };
  hasLocation: boolean;
  x: number;
  y: number;
  z: number;
  hasDeadline: boolean;
  endsAt: number;
  order: number;
}

/** One server-owned snapshot for every HUD event, regardless of its gameplay producer. */
export class EventUiRegistry {
  private readonly entries = new Map<string, EventUiEntry>();

  public constructor(private readonly changed: (state: { serverTime: number; events: EventUiEntry[] }) => void = () => {}) {}

  public upsert(entry: EventUiEntry): void {
    if (!entry.id || !entry.kind || (entry.hasDeadline && !Number.isFinite(entry.endsAt)))
      throw new Error("Invalid event UI entry");
    if (entry.template !== undefined && (entry.template !== "event_card_v1" ||
      entry.zone !== "top_center_events" || entry.background !== "button_pressed" ||
      (entry.backgroundTint !== undefined && !validColor(entry.backgroundTint)) ||
      !validDimension(entry.width, 200, 800) || !validDimension(entry.height, 64, 300) ||
      !Array.isArray(entry.primitives) || entry.primitives.length === 0 || entry.primitives.length > 8 ||
      entry.primitives.some(primitive => !validPrimitive(primitive, entry.width!, entry.height!))))
      throw new Error("Invalid event UI layout");
    if (entry.hasTarget && ![entry.targetX, entry.targetY, entry.targetZ].every(Number.isFinite))
      throw new Error("Invalid event UI target");
    if (entry.primitives?.some(primitive => primitive.kind === "compass" || primitive.kind === "distance") &&
      !entry.hasTarget) throw new Error("Event UI radar requires a target");
    this.entries.set(entry.id, { ...entry, primitives: entry.primitives?.map(primitive => ({ ...primitive })) });
    this.changed(this.snapshot());
  }

  public remove(id: string): void {
    if (this.entries.delete(id)) this.changed(this.snapshot());
  }

  public snapshot(now = Date.now()): { serverTime: number; events: EventUiEntry[] } {
    return { serverTime: now, events: [...this.entries.values()]
      .sort((left, right) => left.order - right.order || left.id.localeCompare(right.id))
      .map(entry => ({ ...entry, primitives: entry.primitives?.map(primitive => ({ ...primitive })) })) };
  }
}

function validDimension(value: number | undefined, minimum: number, maximum: number): boolean {
  return value !== undefined && Number.isFinite(value) && value >= minimum && value <= maximum;
}

function validPrimitive(value: EventUiPrimitive, width: number, height: number): boolean {
  return value !== null && typeof value === "object" &&
    ["title", "timer", "status", "compass", "distance"].includes(value.kind) &&
    validDimension(value.x, 0, width) && validDimension(value.y, 0, height) &&
    validDimension(value.width, 1, width) && validDimension(value.height, 1, height) &&
    value.x + value.width <= width && value.y + value.height <= height &&
    (value.color === undefined || validColor(value.color)) &&
    [value.bold, value.italic, value.underline, value.autoSize, value.wrap]
      .every(flag => flag === undefined || typeof flag === "boolean") &&
    (value.kind === "compass" ||
      (validDimension(value.fontSize, 12, 48) && validDimension(value.minFontSize, 12, value.fontSize!) &&
       value.minFontSize! <= value.fontSize! &&
       (value.align === undefined || ["left", "center", "right"].includes(value.align)) &&
       (value.characterSpacing === undefined ||
         (Number.isFinite(value.characterSpacing) && value.characterSpacing >= -5 && value.characterSpacing <= 20)) &&
       (value.lineSpacing === undefined ||
         (Number.isFinite(value.lineSpacing) && value.lineSpacing >= -10 && value.lineSpacing <= 20))));
}

function validColor(value: string): boolean { return /^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$/.test(value); }
