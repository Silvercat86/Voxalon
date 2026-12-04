import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";
import { KnownPlayer } from "./region-ui-v2";

/** Public names observed on this game server, including players currently offline. */
export class KnownPlayerStore {
  private readonly players = new Map<string, KnownPlayer>();

  constructor(private readonly path: string) {
    if (!existsSync(path)) return;
    const parsed: unknown = JSON.parse(readFileSync(path, "utf8"));
    if (!Array.isArray(parsed)) throw new Error("Invalid known-player directory");
    for (const value of parsed) {
      if (typeof value?.playerId !== "string" || typeof value?.nickname !== "string" ||
          value.playerId.length > 128 || value.nickname.length > 32) throw new Error("Invalid known-player directory");
      this.players.set(value.playerId, { playerId: value.playerId, nickname: value.nickname });
    }
  }

  all(): KnownPlayer[] { return [...this.players.values()]; }

  observe(playerId: string, nickname: string): boolean {
    if (!playerId || playerId.length > 128 || !nickname || nickname.length > 32) return false;
    if (this.players.get(playerId)?.nickname === nickname) return false;
    this.players.delete(playerId);
    this.players.set(playerId, { playerId, nickname });
    if (this.players.size > 10_000) this.players.delete(this.players.keys().next().value!);
    mkdirSync(dirname(this.path), { recursive: true });
    const temporary = `${this.path}.tmp`;
    writeFileSync(temporary, JSON.stringify(this.all()));
    renameSync(temporary, this.path);
    return true;
  }
}
