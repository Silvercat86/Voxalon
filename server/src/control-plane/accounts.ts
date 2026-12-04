import { createHash, randomBytes, randomUUID } from "node:crypto";
import { Pool, PoolClient } from "pg";
import { NicknameTakenError, normalizeNickname, randomNickname } from "../nickname-policy";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

export interface AccountCredential { accountId: string; credential: string; expiresAt: number; }
export interface AccountIdentity { accountId: string; expiresAt: number; }
export class InvalidRefreshCredentialError extends Error { constructor() { super("Invalid refresh credential"); } }
export class ProviderIdentityConflictError extends Error { constructor() { super("Provider identity belongs to another account"); } }

function tokenHash(credential: string): string { return createHash("sha256").update(credential).digest("hex"); }
function assertCredential(value: unknown): asserts value is string {
  if (typeof value !== "string" || !/^vc1_[A-Za-z0-9_-]{32,}$/.test(value)) throw new InvalidRefreshCredentialError();
}

export class AccountStore {
  constructor(private readonly pool: Pool, private readonly refreshLifetimeSeconds: number) {}
  private expiresAt(now = Date.now()): Date { return new Date(now + this.refreshLifetimeSeconds * 1_000); }
  private async transaction<T>(operation: (client: PoolClient) => Promise<T>): Promise<T> {
    const client = await this.pool.connect();
    try { await client.query("BEGIN"); const result = await operation(client); await client.query("COMMIT"); return result; }
    catch (error) { await client.query("ROLLBACK").catch(() => undefined); throw error; }
    finally { client.release(); }
  }
  private async issue(client: PoolClient, accountId: string): Promise<AccountCredential> {
    const credential = `vc1_${randomBytes(32).toString("base64url")}`;
    const expiry = this.expiresAt();
    await client.query(
      "INSERT INTO identity.refresh_credentials(credential_id, account_id, token_hash, expires_at) VALUES ($1, $2, $3, $4)",
      [randomUUID(), accountId, tokenHash(credential), expiry],
    );
    return { accountId, credential, expiresAt: Math.floor(expiry.getTime() / 1_000) };
  }
  async createGuest(): Promise<AccountCredential> {
    return this.transaction(async client => {
      const accountId = randomUUID();
      await client.query("INSERT INTO identity.accounts(account_id) VALUES ($1)", [accountId]);
      await client.query("INSERT INTO identity.identities(identity_id, account_id, provider, provider_subject) VALUES ($1, $2, 'guest', $3)", [randomUUID(), accountId, accountId]);
      return this.issue(client, accountId);
    });
  }
  async migrateLegacyAccount(accountId: string): Promise<AccountCredential> {
    if (!UUID.test(accountId)) throw new Error("Invalid legacy account ID");
    return this.transaction(async client => {
      await client.query("INSERT INTO identity.accounts(account_id) VALUES ($1) ON CONFLICT (account_id) DO NOTHING", [accountId]);
      await client.query("INSERT INTO identity.identities(identity_id, account_id, provider, provider_subject) VALUES ($1, $2, 'legacy_signed', $3) ON CONFLICT (provider, provider_subject) DO NOTHING", [randomUUID(), accountId, accountId]);
      return this.issue(client, accountId);
    });
  }
  async authenticateRefreshCredential(credential: unknown): Promise<AccountIdentity> {
    assertCredential(credential);
    const result = await this.pool.query<{ account_id: string; expires_at: Date }>(
      "UPDATE identity.refresh_credentials SET last_used_at=current_timestamp WHERE token_hash=$1 AND revoked_at IS NULL AND expires_at>current_timestamp RETURNING account_id, expires_at",
      [tokenHash(credential)],
    );
    if (result.rows.length !== 1) throw new InvalidRefreshCredentialError();
    const row = result.rows[0]; return { accountId: row.account_id, expiresAt: Math.floor(row.expires_at.getTime() / 1_000) };
  }
  async getOrCreateNickname(accountId: string): Promise<string> {
    if (!UUID.test(accountId)) throw new Error("Invalid account ID");
    return this.transaction(async client => {
      const account = await client.query("SELECT 1 FROM identity.accounts WHERE account_id=$1 AND status='active' FOR UPDATE", [accountId]);
      if (account.rows.length !== 1) throw new Error("Account is unavailable");
      const existing = await client.query<{ nickname: string }>("SELECT nickname FROM identity.account_profiles WHERE account_id=$1", [accountId]);
      if (existing.rows[0]) return existing.rows[0].nickname;
      for (let attempt = 0; attempt < 10; attempt++) {
        const { nickname, key } = normalizeNickname(randomNickname());
        await client.query("SAVEPOINT nickname_candidate");
        try {
          await client.query("INSERT INTO identity.account_profiles(account_id,nickname,nickname_key) VALUES ($1,$2,$3)",
            [accountId, nickname, key]);
          await client.query("RELEASE SAVEPOINT nickname_candidate");
          return nickname;
        } catch (error) {
          await client.query("ROLLBACK TO SAVEPOINT nickname_candidate");
          await client.query("RELEASE SAVEPOINT nickname_candidate");
          if ((error as { code?: string }).code !== "23505") throw error;
        }
      }
      throw new Error("Could not allocate a unique nickname");
    });
  }
  async renameNickname(accountId: string, value: unknown): Promise<string> {
    const { nickname, key } = normalizeNickname(value);
    await this.getOrCreateNickname(accountId);
    try {
      const result = await this.pool.query<{ nickname: string }>(
        "UPDATE identity.account_profiles SET nickname=$2,nickname_key=$3,updated_at=current_timestamp WHERE account_id=$1 RETURNING nickname",
        [accountId, nickname, key]);
      if (!result.rows[0]) throw new Error("Account profile is unavailable");
      return result.rows[0].nickname;
    } catch (error) {
      if ((error as { code?: string }).code === "23505") throw new NicknameTakenError();
      throw error;
    }
  }
  async revokeRefreshCredential(credential: unknown): Promise<void> {
    assertCredential(credential);
    const result = await this.pool.query("UPDATE identity.refresh_credentials SET revoked_at=current_timestamp, revocation_reason='operator_revoke' WHERE token_hash=$1 AND revoked_at IS NULL", [tokenHash(credential)]);
    if (result.rowCount !== 1) throw new InvalidRefreshCredentialError();
  }
  async rotateRefreshCredential(credential: unknown): Promise<AccountCredential> {
    assertCredential(credential);
    return this.transaction(async client => {
      const current = await client.query<{ credential_id: string; account_id: string }>(
        "SELECT credential_id, account_id FROM identity.refresh_credentials WHERE token_hash=$1 AND revoked_at IS NULL AND expires_at>current_timestamp FOR UPDATE", [tokenHash(credential)],
      );
      if (current.rows.length !== 1) throw new InvalidRefreshCredentialError();
      const replacement = await this.issue(client, current.rows[0].account_id);
      await client.query("UPDATE identity.refresh_credentials SET revoked_at=current_timestamp, revocation_reason='rotated', replaced_by=$2 WHERE credential_id=$1", [current.rows[0].credential_id, tokenHash(replacement.credential)]);
      return replacement;
    });
  }
  async linkProviderIdentity(accountId: string, provider: string, providerSubject: string): Promise<{ provider: string; linked: boolean }> {
    if (!UUID.test(accountId) || !/^[a-z0-9][a-z0-9_.-]{1,63}$/.test(provider) ||
        providerSubject.length < 1 || providerSubject.length > 256) throw new ProviderIdentityConflictError();
    return this.transaction(async client => {
      const existing = await client.query<{ account_id: string }>(
        "SELECT account_id FROM identity.identities WHERE provider=$1 AND provider_subject=$2 FOR UPDATE",
        [provider, providerSubject],
      );
      if (existing.rows[0]) {
        if (existing.rows[0].account_id !== accountId) throw new ProviderIdentityConflictError();
        return { provider, linked: false };
      }
      const account = await client.query("SELECT 1 FROM identity.accounts WHERE account_id=$1 AND status='active' FOR UPDATE", [accountId]);
      if (account.rows.length !== 1) throw new ProviderIdentityConflictError();
      const sameProvider = await client.query<{ provider_subject: string }>(
        "SELECT provider_subject FROM identity.identities WHERE account_id=$1 AND provider=$2",
        [accountId, provider],
      );
      if (sameProvider.rows.length > 0) throw new ProviderIdentityConflictError();
      const inserted = await client.query(
        "INSERT INTO identity.identities(identity_id,account_id,provider,provider_subject) VALUES ($1,$2,$3,$4) ON CONFLICT (provider,provider_subject) DO NOTHING RETURNING identity_id",
        [randomUUID(), accountId, provider, providerSubject],
      );
      if (inserted.rows.length !== 1) throw new ProviderIdentityConflictError();
      return { provider, linked: true };
    });
  }
}
