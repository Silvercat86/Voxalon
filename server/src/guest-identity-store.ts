import { createHash, randomBytes, randomUUID } from "node:crypto";
import { mkdir, readFile, rename, writeFile } from "node:fs/promises";
import { dirname } from "node:path";

interface StoredGuestIdentity {
  playerId: string;
  tokenHash: string;
}

interface StoredGuestIdentities {
  version: 1;
  identities: StoredGuestIdentity[];
}

export interface GuestCredentials {
  playerId: string;
  guestToken: string;
}

export class GuestIdentityStore {
  private readonly identities = new Map<string, string>();
  private writeChain: Promise<void> = Promise.resolve();

  public constructor(private readonly filePath: string) {}

  public async load(): Promise<void> {
    try {
      const stored = JSON.parse(await readFile(this.filePath, "utf8")) as Partial<StoredGuestIdentities>;
      if (stored.version !== 1 || !Array.isArray(stored.identities)) throw new Error("Unsupported guest identity store");
      for (const identity of stored.identities) {
        if (!isPlayerId(identity.playerId) || !isHash(identity.tokenHash)) throw new Error("Invalid guest identity store");
        this.identities.set(identity.playerId, identity.tokenHash);
      }
    } catch (error) {
      const code = (error as NodeJS.ErrnoException).code;
      if (code !== "ENOENT") throw error;
    }
  }

  public async create(): Promise<GuestCredentials> {
    const credentials: GuestCredentials = { playerId: randomUUID(), guestToken: randomBytes(32).toString("base64url") };
    this.identities.set(credentials.playerId, tokenHash(credentials.guestToken));
    await this.save();
    return credentials;
  }

  public authenticate(credentials: GuestCredentials): boolean {
    return isPlayerId(credentials.playerId) && isToken(credentials.guestToken) &&
      this.identities.get(credentials.playerId) === tokenHash(credentials.guestToken);
  }

  private save(): Promise<void> {
    const identities = [...this.identities.entries()].map(([playerId, tokenHash]) => ({ playerId, tokenHash }));
    this.writeChain = this.writeChain.then(async () => {
      await mkdir(dirname(this.filePath), { recursive: true });
      const temporary = `${this.filePath}.tmp`;
      await writeFile(temporary, JSON.stringify({ version: 1, identities } satisfies StoredGuestIdentities));
      await rename(temporary, this.filePath);
    });
    return this.writeChain;
  }
}

function tokenHash(token: string): string { return createHash("sha256").update(token).digest("hex"); }
function isPlayerId(value: unknown): value is string { return typeof value === "string" && /^[0-9a-f]{8}-[0-9a-f-]{27}$/i.test(value); }
function isToken(value: unknown): value is string { return typeof value === "string" && /^[A-Za-z0-9_-]{32,128}$/.test(value); }
function isHash(value: unknown): value is string { return typeof value === "string" && /^[0-9a-f]{64}$/i.test(value); }
