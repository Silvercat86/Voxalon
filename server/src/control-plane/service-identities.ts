import { createHash, timingSafeEqual } from "node:crypto";
import { Pool } from "pg";

function hash(token: string): string { return createHash("sha256").update(token).digest("hex"); }

export interface ServicePrincipal {
  serviceId: string;
  serverId?: string;
  role: "identity-service" | "game-server";
}

export class ServiceIdentityStore {
  constructor(private readonly pool: Pool, private readonly bootstrapToken?: string) {}

  async authenticate(token: string): Promise<ServicePrincipal | undefined> {
    if (this.bootstrapToken && token.length === this.bootstrapToken.length && timingSafeEqual(Buffer.from(token), Buffer.from(this.bootstrapToken)))
      return { serviceId: "bootstrap-identity-service", role: "identity-service" };
    const result = await this.pool.query<{ service_id: string; server_id: string | null; role: "identity-service" | "game-server" }>(
      `SELECT service_id, server_id, role FROM identity.service_identities
        WHERE token_hash=$1 AND status='active' AND revoked_at IS NULL`,
      [hash(token)],
    );
    const row = result.rows[0];
    if (!row) return undefined;
    return { serviceId: row.service_id, ...(row.server_id ? { serverId: row.server_id } : {}), role: row.role };
  }
}
