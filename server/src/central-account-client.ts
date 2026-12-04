export class CentralAccountUnavailableError extends Error { constructor() { super("Central account service is unavailable"); } }
export class CentralAccountCredentialError extends Error { constructor() { super("Central account credential is invalid"); } }
export class CentralServerUnavailableError extends Error { constructor() { super("Requested server is unavailable"); } }
export class CentralCommerceRequestError extends Error { constructor() { super("Commerce request is invalid"); } }
export class CentralCommerceConflictError extends Error { constructor() { super("Commerce request conflicts with existing state"); } }
export class CentralNicknameTakenError extends Error { constructor() { super("Nickname is already taken"); } }
export class CentralNicknameInvalidError extends Error { constructor() { super("Invalid nickname"); } }

export interface CentralAccountCredential { accountId: string; credential: string; expiresAt: number; }
export interface CentralAccountIdentity { accountId: string; expiresAt: number; }
export interface CentralRegisteredServer {
  id: string; clusterId: string; name: string; nameI18n?: { ru: string; en: string };
  description: string; descriptionI18n?: { ru: string; en: string }; modeId: string; worldId: string;
  webSocketUrl: string; protocolVersion: number; clientVersion: string; sessionApiUrl: string;
  onlinePlayers?: number;
}
export interface CentralPurchaseIntent {
  intentId: string; provider: string; providerProductId: string; developerPayload: string; expiresAt: string;
}
export interface CentralPurchaseResult {
  purchaseId: string; provider: string; providerTransactionId: string; providerProductId: string; productId: string;
  status: "granted" | "refunded" | "chargeback"; duplicate: boolean; consumable: boolean;
}
export interface CentralPurchaseRecoveryResult { purchases: CentralPurchaseResult[]; rejected: number; }
export interface CentralCommerceState {
  balances: Array<{ currencyCode: string; balance: string }>;
  entitlements: Array<{ code: string; scopeType: "cluster" | "mode" | "world"; scopeId?: string }>;
}
export interface CentralGameServerAccountSnapshot {
  revision: string;
  updatedAt: string;
  balances: Array<{ currencyCode: string; balance: string }>;
  entitlements: string[];
}

export class CentralAccountClient {
  constructor(private readonly baseUrl: string, private readonly serviceToken: string, private readonly timeoutMs = 2_000) {}
  private async request<T>(path: string, input: Record<string, unknown>): Promise<T> {
    let response: Response;
    try {
      response = await fetch(new URL(path, this.baseUrl), {
        method: "POST", headers: { authorization: `Bearer ${this.serviceToken}`, "content-type": "application/json" },
        body: JSON.stringify(input), signal: AbortSignal.timeout(this.timeoutMs),
      });
    } catch { throw new CentralAccountUnavailableError(); }
    if (response.status === 401) throw new CentralAccountCredentialError();
    if (response.status === 404) throw new CentralServerUnavailableError();
    if (response.status === 400) throw path.includes("/profile") ? new CentralNicknameInvalidError() : new CentralCommerceRequestError();
    if (response.status === 409) throw path.includes("/profile") ? new CentralNicknameTakenError() : new CentralCommerceConflictError();
    if (!response.ok) throw new CentralAccountUnavailableError();
    return await response.json() as T;
  }
  private async get<T>(path: string): Promise<T> {
    let response: Response;
    try { response = await fetch(new URL(path, this.baseUrl), { signal: AbortSignal.timeout(this.timeoutMs) }); }
    catch { throw new CentralAccountUnavailableError(); }
    if (!response.ok) throw new CentralAccountUnavailableError();
    return await response.json() as T;
  }
  createGuest(): Promise<CentralAccountCredential> { return this.request("/internal/v1/accounts/guest", {}); }
  migrateLegacyAccount(accountId: string): Promise<CentralAccountCredential> { return this.request("/internal/v1/accounts/legacy", { accountId }); }
  authenticateRefreshCredential(credential: string): Promise<CentralAccountIdentity> { return this.request("/internal/v1/accounts/refresh", { credential }); }
  async getOrCreateNickname(accountId: string): Promise<string> {
    return (await this.request<{ nickname: string }>("/internal/v1/accounts/profile", { accountId })).nickname;
  }
  async renameNickname(accountId: string, nickname: unknown): Promise<string> {
    return (await this.request<{ nickname: string }>("/internal/v1/accounts/profile/rename", { accountId, nickname })).nickname;
  }
  async listServers(clientVersion: string): Promise<CentralRegisteredServer[]> {
    return (await this.get<{ servers: CentralRegisteredServer[] }>(`/v1/servers?clientVersion=${encodeURIComponent(clientVersion)}`)).servers;
  }
  resolveServer(serverId: string, clientVersion: string): Promise<CentralRegisteredServer> {
    return this.request("/internal/v1/registry/resolve", { serverId, clientVersion });
  }
  createCommerceIntent(accountId: string, provider: string, providerProductId: string): Promise<CentralPurchaseIntent> {
    return this.request("/internal/v1/commerce/intents", { accountId, provider, providerProductId });
  }
  confirmCommercePurchase(accountId: string, provider: string, proof: unknown): Promise<CentralPurchaseResult> {
    return this.request("/internal/v1/commerce/purchases/confirm", { accountId, provider, proof });
  }
  recoverCommercePurchases(accountId: string, provider: string, proof: unknown): Promise<CentralPurchaseRecoveryResult> {
    return this.request("/internal/v1/commerce/purchases/recover", { accountId, provider, proof });
  }
  linkProviderIdentity(accountId: string, provider: string, proof: unknown): Promise<{ provider: string; linked: boolean }> {
    return this.request("/internal/v1/accounts/providers/link", { accountId, provider, proof });
  }
  getCommerceState(accountId: string): Promise<CentralCommerceState> {
    return this.request("/internal/v1/commerce/state", { accountId });
  }
  getGameServerAccountSnapshot(accountId: string): Promise<CentralGameServerAccountSnapshot> {
    return this.request("/internal/v1/commerce/account-snapshot", { accountId });
  }
}
