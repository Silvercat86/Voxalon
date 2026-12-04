import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";
export interface ModerationRecord { muted?: boolean; banned?: boolean; }
export class ModerationStore {
  private readonly records = new Map<string, ModerationRecord>();
  public constructor(private readonly path = process.env.MODERATION_PATH ?? "data/moderation.json") {
    if (!existsSync(path)) return;
    try {
      const source = JSON.parse(readFileSync(path, "utf8")) as { version?: number; records?: Record<string, ModerationRecord> };
      if (source.version === 1 && source.records) for (const [id, record] of Object.entries(source.records))
        this.records.set(id, { muted: record.muted === true, banned: record.banned === true });
    } catch {
      // A damaged moderation file must not prevent the game server from starting.
    }
  }
  public isMuted(playerId: string): boolean { return this.records.get(playerId)?.muted === true; }
  public isBanned(playerId: string): boolean { return this.records.get(playerId)?.banned === true; }
  public set(playerId: string, action: "mute"|"unmute"|"ban"|"unban"): void {
    const current = this.records.get(playerId) ?? {};
    if (action === "mute") current.muted = true;
    if (action === "unmute") current.muted = false;
    if (action === "ban") current.banned = true;
    if (action === "unban") current.banned = false;
    this.records.set(playerId, current);
    mkdirSync(dirname(this.path), { recursive: true });
    const temporary = `${this.path}.tmp`;
    writeFileSync(temporary, JSON.stringify({ version: 1, records: Object.fromEntries(this.records) }));
    renameSync(temporary, this.path);
  }
}
