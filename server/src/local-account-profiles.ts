import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";
import { NicknameTakenError, normalizeNickname, randomNickname } from "./nickname-policy";

interface AccountProfile { nickname: string; skinId?: string; }

/** Durable profile authority when identity-service runs without the central account database. */
export class LocalAccountProfiles {
  private readonly profiles = new Map<string, AccountProfile>();
  private readonly names = new Map<string, string>();

  constructor(private readonly filePath: string) {
    if (!existsSync(filePath)) return;
    const document = JSON.parse(readFileSync(filePath, "utf8")) as { version?: number; profiles?: Record<string, AccountProfile> };
    if (document.version !== 1 || !document.profiles || typeof document.profiles !== "object")
      throw new Error("Invalid identity profile store");
    for (const [accountId, profile] of Object.entries(document.profiles)) {
      const { key } = normalizeNickname(profile?.nickname);
      if (this.names.has(key)) throw new Error("Duplicate nickname in identity profile store");
      this.profiles.set(accountId, { nickname: profile.nickname, ...(profile.skinId ? { skinId: profile.skinId } : {}) });
      this.names.set(key, accountId);
    }
  }

  getOrCreate(accountId: string): string {
    const current = this.profiles.get(accountId);
    if (current) return current.nickname;
    let nickname: string;
    do { nickname = randomNickname(); } while (this.names.has(normalizeNickname(nickname).key));
    this.profiles.set(accountId, { nickname });
    const key = normalizeNickname(nickname).key;
    this.names.set(key, accountId);
    try { this.save(); }
    catch (error) { this.profiles.delete(accountId); this.names.delete(key); throw error; }
    return nickname;
  }

  rename(accountId: string, value: unknown): string {
    const { nickname, key } = normalizeNickname(value);
    const owner = this.names.get(key);
    if (owner && owner !== accountId) throw new NicknameTakenError();
    const old = this.profiles.get(accountId);
    const oldKey = old ? normalizeNickname(old.nickname).key : undefined;
    if (oldKey) this.names.delete(oldKey);
    this.profiles.set(accountId, { ...old, nickname });
    this.names.set(key, accountId);
    try { this.save(); }
    catch (error) {
      this.names.delete(key);
      if (old) { this.profiles.set(accountId, old); this.names.set(oldKey!, accountId); }
      else this.profiles.delete(accountId);
      throw error;
    }
    return nickname;
  }

  private save(): void {
    mkdirSync(dirname(this.filePath), { recursive: true });
    const temporary = `${this.filePath}.tmp`;
    writeFileSync(temporary, JSON.stringify({ version: 1, profiles: Object.fromEntries(this.profiles) }));
    renameSync(temporary, this.filePath);
  }
}
