import { createHash, randomBytes, randomUUID } from "node:crypto";
import { Pool, PoolClient } from "pg";
import { CommerceProviderAdapter, VerifiedProviderPurchase } from "./commerce-providers";

export class CommerceInvalidRequestError extends Error {}
export class CommerceConflictError extends Error {}
export class CommerceUnavailableError extends Error {}

export type CommerceFaultPoint = "after_purchase" | "after_grant" | "after_outbox";
export interface PurchaseIntent {
  intentId: string;
  provider: string;
  providerProductId: string;
  developerPayload: string;
  expiresAt: string;
}
export interface PurchaseResult {
  purchaseId: string;
  provider: string;
  providerTransactionId: string;
  providerProductId: string;
  productId: string;
  status: "granted" | "refunded" | "chargeback";
  duplicate: boolean;
  consumable: boolean;
}
export interface PurchaseRecoveryResult { purchases: PurchaseResult[]; rejected: number; }
export interface CommerceState {
  balances: Array<{ currencyCode: string; balance: string }>;
  entitlements: Array<{ code: string; scopeType: "cluster" | "mode" | "world"; scopeId?: string }>;
}
/**
 * Server-filtered, read-only cluster account state. It intentionally contains
 * no world, inventory, position, mode coins, claims or container data.
 */
export interface GameServerAccountSnapshot {
  revision: string;
  updatedAt: string;
  balances: Array<{ currencyCode: string; balance: string }>;
  entitlements: string[];
}
export interface CommerceCatalogProduct {
  productId: string;
  displayName: string;
  displayNameRu: string;
  displayNameEn: string;
  description: string;
  descriptionRu: string;
  descriptionEn: string;
  productType: "currency" | "entitlement";
  providerProductId: string;
}

interface ProductRow {
  product_id: string;
  product_type: "currency" | "entitlement";
  currency_code: string | null;
  currency_amount: string | null;
  entitlement_code: string | null;
  scope_type: "cluster" | "mode" | "world";
  scope_id: string | null;
}
interface PurchaseRow extends ProductRow {
  purchase_id: string;
  account_id: string;
  provider: string;
  provider_transaction_id: string;
  provider_product_id: string;
  status: "granted" | "refunded" | "chargeback";
}
interface IntentRow extends ProductRow {
  intent_id: string;
  account_id: string;
  consumed_by_purchase_id: string | null;
}

function digest(value: string): string { return createHash("sha256").update(value).digest("hex"); }
function assertName(value: string, name: string): void {
  if (!/^[a-z0-9][a-z0-9_.:-]{0,127}$/i.test(value)) throw new CommerceInvalidRequestError(`${name} is invalid`);
}

export class CommerceStore {
  constructor(private readonly pool: Pool, private readonly intentLifetimeSeconds = 900) {}

  private async transaction<T>(operation: (client: PoolClient) => Promise<T>): Promise<T> {
    const client = await this.pool.connect();
    try {
      await client.query("BEGIN");
      const result = await operation(client);
      await client.query("COMMIT");
      return result;
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally { client.release(); }
  }

  /** Returns only products whose scope applies to the authenticated game server. */
  async listCatalog(serverId: string, provider: string): Promise<CommerceCatalogProduct[]> {
    assertName(serverId, "serverId"); assertName(provider, "provider");
    const result = await this.pool.query<{
      product_id: string; display_name: string; description: string;
      display_name_ru: string | null; display_name_en: string | null;
      description_ru: string | null; description_en: string | null;
      product_type: "currency" | "entitlement"; provider_product_id: string;
    }>(
      `SELECT p.product_id,p.display_name,p.description,p.display_name_ru,p.display_name_en,
              p.description_ru,p.description_en,p.product_type,pp.provider_product_id
         FROM registry.servers AS s
         JOIN commerce.products AS p ON (
           p.scope_type='cluster' OR
           (p.scope_type='mode' AND p.scope_id=s.mode_id) OR
           (p.scope_type='world' AND p.scope_id=s.world_id::text)
         )
         JOIN commerce.provider_products AS pp ON pp.product_id=p.product_id
        WHERE s.server_id=$1 AND s.status='active' AND pp.provider=$2
          AND p.status='active' AND pp.status='active'
        ORDER BY p.product_id ASC`,
      [serverId, provider],
    );
    return result.rows.map(value => ({
      productId: value.product_id, displayName: value.display_name,
      displayNameRu: value.display_name_ru ?? value.display_name,
      displayNameEn: value.display_name_en ?? value.display_name,
      description: value.description,
      descriptionRu: value.description_ru ?? value.description,
      descriptionEn: value.description_en ?? value.description,
      productType: value.product_type, providerProductId: value.provider_product_id,
    }));
  }

  async createIntent(accountId: string, provider: string, providerProductId: string): Promise<PurchaseIntent> {
    assertName(provider, "provider"); assertName(providerProductId, "providerProductId");
    return this.transaction(async client => {
      const productResult = await client.query<ProductRow>(
        `SELECT p.product_id,p.product_type,p.currency_code,p.currency_amount,p.entitlement_code,p.scope_type,p.scope_id
           FROM commerce.provider_products AS pp
          JOIN commerce.products AS p ON p.product_id=pp.product_id
         WHERE pp.provider=$1 AND pp.provider_product_id=$2 AND pp.status='active' AND p.status='active'`,
        [provider, providerProductId],
      );
      const product = productResult.rows[0];
      if (!product) throw new CommerceInvalidRequestError("Product is unavailable");
      const account = await client.query("SELECT 1 FROM identity.accounts WHERE account_id=$1 AND status='active'", [accountId]);
      if (account.rows.length !== 1) throw new CommerceInvalidRequestError("Account is unavailable");
      const intentId = randomUUID();
      const developerPayload = `vci1_${randomBytes(24).toString("base64url")}`;
      const expiresAt = new Date(Date.now() + this.intentLifetimeSeconds * 1_000);
      await client.query(
        `INSERT INTO commerce.purchase_intents(
           intent_id,account_id,provider,provider_product_id,product_id,product_type,currency_code,currency_amount,
           entitlement_code,scope_type,scope_id,payload_hash,expires_at)
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13)`,
        [intentId, accountId, provider, providerProductId, product.product_id, product.product_type, product.currency_code,
          product.currency_amount, product.entitlement_code, product.scope_type, product.scope_id, digest(developerPayload), expiresAt],
      );
      return { intentId, provider, providerProductId, developerPayload, expiresAt: expiresAt.toISOString() };
    });
  }

  async confirmVerifiedPurchase(
    accountId: string,
    purchase: VerifiedProviderPurchase,
    faultAfter?: CommerceFaultPoint,
    recoveryGraceSeconds = 0,
  ): Promise<PurchaseResult> {
    assertName(purchase.provider, "provider"); assertName(purchase.transactionId, "transactionId");
    assertName(purchase.providerProductId, "providerProductId");
    const purchasedAt = new Date(purchase.purchasedAt);
    if (Number.isNaN(purchasedAt.getTime())) throw new CommerceInvalidRequestError("purchasedAt is invalid");
    return this.transaction(async client => {
      const existing = await this.findPurchase(client, purchase.provider, purchase.transactionId, true);
      if (existing) {
        if (existing.account_id !== accountId || existing.provider_product_id !== purchase.providerProductId)
          throw new CommerceConflictError("Provider transaction is already bound to another purchase");
        return this.purchaseResult(existing, true);
      }

      const intent = await client.query<IntentRow>(
        `SELECT intent_id,account_id,consumed_by_purchase_id,product_id,product_type,currency_code,currency_amount,
                entitlement_code,scope_type,scope_id FROM commerce.purchase_intents
          WHERE payload_hash=$1 AND provider=$2 AND provider_product_id=$3
            AND (expires_at>current_timestamp OR created_at>current_timestamp-($4::text || ' seconds')::interval)
          FOR UPDATE`,
        [digest(purchase.developerPayload), purchase.provider, purchase.providerProductId, recoveryGraceSeconds],
      );
      const bound = intent.rows[0];
      if (!bound || bound.account_id !== accountId) throw new CommerceInvalidRequestError("Purchase intent is missing, expired or belongs to another account");
      if (bound.consumed_by_purchase_id) {
        const replay = await this.findPurchaseById(client, bound.consumed_by_purchase_id);
        if (!replay || replay.provider_transaction_id !== purchase.transactionId) throw new CommerceConflictError("Purchase intent was already consumed");
        return this.purchaseResult(replay, true);
      }

      const product: ProductRow = bound;
      const purchaseId = randomUUID();
      await client.query(
        `INSERT INTO commerce.purchases(
           purchase_id,account_id,product_id,provider,provider_transaction_id,provider_product_id,provider_evidence_hash,
           product_type,currency_code,currency_amount,entitlement_code,scope_type,scope_id,status,purchased_at)
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,'granted',$14)`,
        [purchaseId, accountId, product.product_id, purchase.provider, purchase.transactionId, purchase.providerProductId,
          digest(purchase.evidence), product.product_type, product.currency_code, product.currency_amount, product.entitlement_code,
          product.scope_type, product.scope_id, purchasedAt.toISOString()],
      );
      this.fault(faultAfter, "after_purchase");
      await this.applyGrant(client, purchaseId, accountId, product);
      await this.bumpAccountStateVersion(client, accountId);
      this.fault(faultAfter, "after_grant");
      await client.query("UPDATE commerce.purchase_intents SET consumed_by_purchase_id=$2 WHERE intent_id=$1", [bound.intent_id, purchaseId]);
      await this.record(client, purchaseId, "purchase.granted", { accountId, productId: product.product_id, provider: purchase.provider });
      this.fault(faultAfter, "after_outbox");
      return { purchaseId, provider: purchase.provider, providerTransactionId: purchase.transactionId, providerProductId: purchase.providerProductId, productId: product.product_id, status: "granted", duplicate: false, consumable: product.product_type === "currency" };
    });
  }

  async reversePurchase(provider: string, transactionId: string, reason: "refund" | "chargeback", actor: string): Promise<PurchaseResult> {
    assertName(provider, "provider"); assertName(transactionId, "transactionId");
    if (!actor || actor.length > 128) throw new CommerceInvalidRequestError("actor is invalid");
    const targetStatus = reason === "refund" ? "refunded" : "chargeback";
    return this.transaction(async client => {
      const purchase = await this.findPurchase(client, provider, transactionId, true);
      if (!purchase) throw new CommerceInvalidRequestError("Purchase was not found");
      if (purchase.status === targetStatus) return this.purchaseResult(purchase, true);
      if (purchase.status !== "granted") throw new CommerceConflictError(`Purchase is already ${purchase.status}`);
      if (purchase.product_type === "currency") {
        const amount = BigInt(purchase.currency_amount ?? "0");
        await client.query(
          `INSERT INTO commerce.wallet_ledger(entry_id,account_id,currency_code,delta,reason,purchase_id)
           VALUES ($1,$2,$3,$4,$5,$6)`,
          [randomUUID(), purchase.account_id, purchase.currency_code, (-amount).toString(), reason, purchase.purchase_id],
        );
        await client.query(
          `UPDATE commerce.wallet_balances SET balance=balance+$3::bigint,updated_at=current_timestamp
            WHERE account_id=$1 AND currency_code=$2`,
          [purchase.account_id, purchase.currency_code, (-amount).toString()],
        );
      } else {
        await client.query(
          "UPDATE commerce.entitlements SET status='revoked',revoked_at=current_timestamp WHERE source_purchase_id=$1 AND status='active'",
          [purchase.purchase_id],
        );
      }
      await client.query("UPDATE commerce.purchases SET status=$2,reversed_at=current_timestamp WHERE purchase_id=$1", [purchase.purchase_id, targetStatus]);
      await this.bumpAccountStateVersion(client, purchase.account_id);
      await this.record(client, purchase.purchase_id, `purchase.${targetStatus}`, { actor, reason });
      return { ...this.purchaseResult(purchase, false), status: targetStatus };
    });
  }

  async getState(accountId: string): Promise<CommerceState> {
    const [balances, entitlements] = await Promise.all([
      this.pool.query<{ currency_code: string; balance: string }>(
        "SELECT currency_code,balance FROM commerce.wallet_balances WHERE account_id=$1 ORDER BY currency_code", [accountId]),
      this.pool.query<{ entitlement_code: string; scope_type: "cluster" | "mode" | "world"; scope_id: string | null }>(
        `SELECT entitlement_code,scope_type,scope_id FROM commerce.entitlements
          WHERE account_id=$1 AND status='active' ORDER BY entitlement_code,scope_type,scope_id NULLS FIRST`, [accountId]),
    ]);
    return {
      balances: balances.rows.map(row => ({ currencyCode: row.currency_code, balance: row.balance })),
      entitlements: entitlements.rows.map(row => ({ code: row.entitlement_code, scopeType: row.scope_type, ...(row.scope_id ? { scopeId: row.scope_id } : {}) })),
    };
  }

  async hasEntitlement(accountId: string, entitlementCode: string, serverId: string): Promise<boolean> {
    assertName(entitlementCode, "entitlementCode");
    const result = await this.pool.query(
      `SELECT 1 FROM commerce.entitlements AS e CROSS JOIN registry.servers AS s
        WHERE e.account_id=$1 AND e.entitlement_code=$2 AND e.status='active' AND s.server_id=$3
          AND (e.scope_type='cluster' OR (e.scope_type='mode' AND e.scope_id=s.mode_id) OR
               (e.scope_type='world' AND e.scope_id=s.world_id::text)) LIMIT 1`,
      [accountId, entitlementCode, serverId],
    );
    return result.rows.length === 1;
  }

  /**
   * A game server may read only state applicable to its own registered
   * mode/world. This is deliberately separate from the browser-facing state
   * route: the service principal, not a client-supplied server id, defines the
   * scope.
   */
  async getStateForServer(accountId: string, serverId: string): Promise<GameServerAccountSnapshot> {
    assertName(serverId, "serverId");
    const server = await this.pool.query<{ mode_id: string; world_id: string }>(
      `SELECT s.mode_id,s.world_id
         FROM registry.servers AS s JOIN identity.accounts AS a ON a.account_id=$2
        WHERE s.server_id=$1 AND s.status='active' AND a.status='active'`,
      [serverId, accountId],
    );
    if (server.rows.length !== 1) throw new CommerceInvalidRequestError("Account or server is unavailable");
    const [version, balances, entitlements] = await Promise.all([
      this.pool.query<{ revision: string; updated_at: Date }>(
        "SELECT revision,updated_at FROM commerce.account_state_versions WHERE account_id=$1", [accountId]),
      this.pool.query<{ currency_code: string; balance: string }>(
        "SELECT currency_code,balance FROM commerce.wallet_balances WHERE account_id=$1 ORDER BY currency_code LIMIT 32", [accountId]),
      this.pool.query<{ entitlement_code: string }>(
        `SELECT entitlement_code FROM commerce.entitlements
          WHERE account_id=$1 AND status='active' AND (
            scope_type='cluster' OR (scope_type='mode' AND scope_id=$2) OR (scope_type='world' AND scope_id=$3::text)
          ) ORDER BY entitlement_code LIMIT 64`,
        [accountId, server.rows[0].mode_id, server.rows[0].world_id],
      ),
    ]);
    const state = version.rows[0];
    return {
      revision: state?.revision ?? "0",
      updatedAt: state?.updated_at?.toISOString() ?? new Date(0).toISOString(),
      balances: balances.rows.map(row => ({ currencyCode: row.currency_code, balance: row.balance })),
      entitlements: entitlements.rows.map(row => row.entitlement_code),
    };
  }

  private async applyGrant(client: PoolClient, purchaseId: string, accountId: string, product: ProductRow): Promise<void> {
    if (product.product_type === "currency") {
      await client.query(
        `INSERT INTO commerce.wallet_ledger(entry_id,account_id,currency_code,delta,reason,purchase_id)
         VALUES ($1,$2,$3,$4,'purchase_grant',$5)`,
        [randomUUID(), accountId, product.currency_code, product.currency_amount, purchaseId],
      );
      await client.query(
        `INSERT INTO commerce.wallet_balances(account_id,currency_code,balance) VALUES ($1,$2,$3)
         ON CONFLICT (account_id,currency_code) DO UPDATE SET balance=commerce.wallet_balances.balance+EXCLUDED.balance,updated_at=current_timestamp`,
        [accountId, product.currency_code, product.currency_amount],
      );
    } else {
      await client.query(
        `INSERT INTO commerce.entitlements(entitlement_id,account_id,entitlement_code,scope_type,scope_id,source_purchase_id)
         VALUES ($1,$2,$3,$4,$5,$6)`,
        [randomUUID(), accountId, product.entitlement_code, product.scope_type, product.scope_id, purchaseId],
      );
    }
  }

  private async bumpAccountStateVersion(client: PoolClient, accountId: string): Promise<void> {
    await client.query(
      `INSERT INTO commerce.account_state_versions(account_id,revision) VALUES ($1,1)
       ON CONFLICT (account_id) DO UPDATE
         SET revision=commerce.account_state_versions.revision+1,updated_at=current_timestamp`,
      [accountId],
    );
  }

  private async record(client: PoolClient, purchaseId: string, eventType: string, details: Record<string, unknown>): Promise<void> {
    await client.query(
      `INSERT INTO commerce.outbox(event_id,aggregate_type,aggregate_id,event_type,payload) VALUES ($1,'purchase',$2,$3,$4::jsonb)`,
      [randomUUID(), purchaseId, eventType, JSON.stringify(details)],
    );
    await client.query(
      `INSERT INTO operations.commerce_audit(audit_id,actor,action,purchase_id,details) VALUES ($1,$2,$3,$4,$5::jsonb)`,
      [randomUUID(), String(details.actor ?? `provider:${String(details.provider ?? "unknown")}`), eventType, purchaseId, JSON.stringify(details)],
    );
  }

  private async findPurchase(client: PoolClient, provider: string, transactionId: string, lock: boolean): Promise<PurchaseRow | undefined> {
    const result = await client.query<PurchaseRow>(
      `SELECT pu.purchase_id,pu.account_id,pu.provider,pu.provider_transaction_id,pu.provider_product_id,pu.status,
              pu.product_id,pu.product_type,pu.currency_code,pu.currency_amount,pu.entitlement_code,pu.scope_type,pu.scope_id
         FROM commerce.purchases AS pu
        WHERE pu.provider=$1 AND pu.provider_transaction_id=$2${lock ? " FOR UPDATE OF pu" : ""}`,
      [provider, transactionId],
    );
    return result.rows[0];
  }

  private async findPurchaseById(client: PoolClient, purchaseId: string): Promise<PurchaseRow | undefined> {
    const result = await client.query<PurchaseRow>(
      `SELECT pu.purchase_id,pu.account_id,pu.provider,pu.provider_transaction_id,pu.provider_product_id,pu.status,
              pu.product_id,pu.product_type,pu.currency_code,pu.currency_amount,pu.entitlement_code,pu.scope_type,pu.scope_id
         FROM commerce.purchases AS pu WHERE pu.purchase_id=$1`, [purchaseId]);
    return result.rows[0];
  }

  private purchaseResult(row: PurchaseRow, duplicate: boolean): PurchaseResult {
    return { purchaseId: row.purchase_id, provider: row.provider, providerTransactionId: row.provider_transaction_id, providerProductId: row.provider_product_id, productId: row.product_id, status: row.status, duplicate, consumable: row.product_type === "currency" };
  }
  private fault(selected: CommerceFaultPoint | undefined, point: CommerceFaultPoint): void {
    if (selected === point) throw new Error(`commerce_fault_${point}`);
  }
}

export class CommerceService {
  private readonly providers = new Map<string, CommerceProviderAdapter>();
  constructor(private readonly store: CommerceStore, providers: readonly CommerceProviderAdapter[], private readonly recoveryGraceSeconds = 2_592_000) {
    for (const provider of providers) this.providers.set(provider.provider, provider);
  }
  createIntent(accountId: string, provider: string, providerProductId: string): Promise<PurchaseIntent> {
    if (!this.providers.has(provider)) throw new CommerceInvalidRequestError("Provider is unavailable");
    return this.store.createIntent(accountId, provider, providerProductId);
  }
  async confirmPurchase(accountId: string, provider: string, proof: unknown): Promise<PurchaseResult> {
    const adapter = this.providers.get(provider);
    if (!adapter) throw new CommerceInvalidRequestError("Provider is unavailable");
    const verified = await adapter.verify(proof);
    if (verified.provider !== provider) throw new CommerceInvalidRequestError("Provider mismatch");
    return this.store.confirmVerifiedPurchase(accountId, verified);
  }
  async recoverPurchases(accountId: string, provider: string, proof: unknown): Promise<PurchaseRecoveryResult> {
    const adapter = this.providers.get(provider);
    if (!adapter?.verifyMany) throw new CommerceInvalidRequestError("Provider recovery is unavailable");
    const verified = await adapter.verifyMany(proof);
    const purchases: PurchaseResult[] = []; let rejected = 0;
    for (const purchase of verified) {
      if (purchase.provider !== provider) throw new CommerceInvalidRequestError("Provider mismatch");
      try { purchases.push(await this.store.confirmVerifiedPurchase(accountId, purchase, undefined, this.recoveryGraceSeconds)); }
      catch (error) {
        if (error instanceof CommerceInvalidRequestError || error instanceof CommerceConflictError) { rejected += 1; continue; }
        throw error;
      }
    }
    return { purchases, rejected };
  }
  getState(accountId: string): Promise<CommerceState> { return this.store.getState(accountId); }
  listCatalog(serverId: string, provider: string): Promise<CommerceCatalogProduct[]> {
    return this.store.listCatalog(serverId, provider);
  }
  hasEntitlement(accountId: string, entitlementCode: string, serverId: string): Promise<boolean> {
    return this.store.hasEntitlement(accountId, entitlementCode, serverId);
  }
  getStateForServer(accountId: string, serverId: string): Promise<GameServerAccountSnapshot> {
    return this.store.getStateForServer(accountId, serverId);
  }
}
