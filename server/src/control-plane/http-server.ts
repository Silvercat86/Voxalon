import { timingSafeEqual } from "node:crypto";
import { createServer, IncomingMessage, Server, ServerResponse } from "node:http";
import { AccountCredential, AccountIdentity, InvalidRefreshCredentialError, ProviderIdentityConflictError } from "./accounts";
import { RegisteredServer, ServerUnavailableError } from "./registry";
import { DatabaseReadiness } from "./readiness";
import { AnalyticsServicePrincipal, PlayAnalyticsEvent } from "./play-analytics";
import { ArchivedClientEvent, parseArchivedClientEvents } from "./client-analytics";
import { ServicePrincipal } from "./service-identities";
import { CommerceCatalogProduct, CommerceConflictError, CommerceInvalidRequestError, CommerceState, GameServerAccountSnapshot, PurchaseIntent, PurchaseRecoveryResult, PurchaseResult } from "./commerce";
import { InvalidProviderProofError } from "./commerce-providers";
import { InvalidNicknameError, NicknameTakenError } from "../nickname-policy";

export const CONTROL_PLANE_SERVICE_NAME = "voxalon-control-plane";

export interface ControlPlaneBuildIdentity {
  commit: string;
  builtAt: string;
}

type ReadinessProbe = () => Promise<DatabaseReadiness>;
export interface AccountApi {
  createGuest(): Promise<AccountCredential>;
  migrateLegacyAccount(accountId: string): Promise<AccountCredential>;
  authenticateRefreshCredential(credential: unknown): Promise<AccountIdentity>;
  revokeRefreshCredential(credential: unknown): Promise<void>;
  rotateRefreshCredential(credential: unknown): Promise<AccountCredential>;
  getOrCreateNickname(accountId: string): Promise<string>;
  renameNickname(accountId: string, nickname: unknown): Promise<string>;
}

export interface InternalAuthorizer { authenticate(token: string): Promise<ServicePrincipal | undefined>; }
export interface IdentityLinkApi { link(accountId: string, provider: string, proof: unknown): Promise<{ provider: string; linked: boolean }>; }
export interface ControlPlaneInternalApi { token?: string; authorizer?: InternalAuthorizer; accounts?: AccountApi; identityLinks?: IdentityLinkApi; }
export interface RegistryApi {
  listCompatibleServers(clientVersion: string): Promise<RegisteredServer[]>;
  resolveCompatibleServer(serverId: string, clientVersion: string): Promise<RegisteredServer>;
}
export interface AnalyticsApi {
  ingest(principal: AnalyticsServicePrincipal, events: readonly PlayAnalyticsEvent[]): Promise<{ accepted: number; duplicate: number }>;
}
export interface ClientAnalyticsApi {
  ingest(events: readonly ArchivedClientEvent[]): Promise<{ accepted: number; duplicate: number }>;
}
export interface CommerceApi {
  listCatalog(serverId: string, provider: string): Promise<CommerceCatalogProduct[]>;
  createIntent(accountId: string, provider: string, providerProductId: string): Promise<PurchaseIntent>;
  confirmPurchase(accountId: string, provider: string, proof: unknown): Promise<PurchaseResult>;
  recoverPurchases(accountId: string, provider: string, proof: unknown): Promise<PurchaseRecoveryResult>;
  getState(accountId: string): Promise<CommerceState>;
  getStateForServer(accountId: string, serverId: string): Promise<GameServerAccountSnapshot>;
  hasEntitlement(accountId: string, entitlementCode: string, serverId: string): Promise<boolean>;
}

function json(response: ServerResponse, status: number, body: unknown): void {
  response.writeHead(status, {
    "cache-control": "no-store",
    "content-type": "application/json; charset=utf-8",
  });
  response.end(JSON.stringify(body));
}

async function authenticated(request: IncomingMessage, internal: ControlPlaneInternalApi): Promise<ServicePrincipal | undefined> {
  const supplied = request.headers.authorization?.startsWith("Bearer ") ? request.headers.authorization.slice(7) : "";
  if (!supplied) return undefined;
  if (internal.token && supplied.length === internal.token.length && timingSafeEqual(Buffer.from(supplied), Buffer.from(internal.token)))
    return { serviceId: "bootstrap-identity-service", role: "identity-service" };
  return internal.authorizer ? internal.authorizer.authenticate(supplied) : undefined;
}

function hasInternalAuthorization(internal: ControlPlaneInternalApi): boolean {
  return Boolean(internal.token || internal.authorizer);
}

// A 100-event analytics batch with UUIDs and allow-listed payload fields is
// intentionally larger than an account request. The endpoint is authenticated
// before this body is read and remains on the private control-plane edge.
const MAX_INTERNAL_BODY_BYTES = 128 * 1024;
async function body(request: IncomingMessage): Promise<Record<string, unknown>> {
  const chunks: Buffer[] = []; let length = 0;
  for await (const chunk of request) {
    const value = Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk); length += value.length;
    if (length > MAX_INTERNAL_BODY_BYTES) throw new Error("request_too_large"); chunks.push(value);
  }
  if (chunks.length === 0) return {};
  const parsed: unknown = JSON.parse(Buffer.concat(chunks).toString("utf8"));
  if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) throw new Error("invalid_json_body");
  return parsed as Record<string, unknown>;
}

export function createControlPlaneHttpServer(
  probe: ReadinessProbe,
  build: ControlPlaneBuildIdentity,
  internal: ControlPlaneInternalApi & { registry?: RegistryApi; analytics?: AnalyticsApi;
    clientAnalytics?: ClientAnalyticsApi; commerce?: CommerceApi } = {},
): Server {
  return createServer(async (request, response) => {
    const path = request.url?.split("?", 1)[0];
    if (request.method === "GET" && path === "/healthz") {
      json(response, 200, { status: "alive", service: CONTROL_PLANE_SERVICE_NAME });
      return;
    }

    if (request.method === "GET" && (path === "/readyz" || path === "/versionz")) {
      const database = await probe();
      const status = database.ready ? 200 : 503;
      json(response, status, {
        status: database.ready ? "ready" : "not_ready",
        service: CONTROL_PLANE_SERVICE_NAME,
        build,
        database,
      });
      return;
    }

    if (request.method === "GET" && path === "/v1/servers") {
      const clientVersion = new URL(request.url ?? "/v1/servers", "http://control-plane.invalid").searchParams.get("clientVersion");
      if (!internal.registry || !clientVersion) { json(response, 400, { error: "client_version_required" }); return; }
      try {
        json(response, 200, { servers: await internal.registry.listCompatibleServers(clientVersion) });
      } catch {
        console.error(JSON.stringify({ level: "error", event: "control_plane_registry_list_failed" }));
        json(response, 503, { error: "registry_unavailable" });
      }
      return;
    }

    if (path?.startsWith("/internal/v1/accounts/")) {
      if (!internal.accounts || !hasInternalAuthorization(internal)) { json(response, 503, { error: "identity_integration_not_configured" }); return; }
      if ((await authenticated(request, internal))?.role !== "identity-service") { json(response, 401, { error: "unauthorized" }); return; }
      if (request.method !== "POST") { json(response, 405, { error: "method_not_allowed" }); return; }
      try {
        const input = await body(request);
        if (path === "/internal/v1/accounts/guest") {
          json(response, 201, await internal.accounts.createGuest()); return;
        }
        if (path === "/internal/v1/accounts/legacy") {
          json(response, 200, await internal.accounts.migrateLegacyAccount(String(input.accountId ?? ""))); return;
        }
        if (path === "/internal/v1/accounts/refresh") {
          json(response, 200, await internal.accounts.authenticateRefreshCredential(input.credential)); return;
        }
        if (path === "/internal/v1/accounts/profile") {
          json(response, 200, { nickname: await internal.accounts.getOrCreateNickname(String(input.accountId ?? "")) }); return;
        }
        if (path === "/internal/v1/accounts/profile/rename") {
          json(response, 200, { nickname: await internal.accounts.renameNickname(String(input.accountId ?? ""), input.nickname) }); return;
        }
        if (path === "/internal/v1/accounts/credentials/revoke") {
          await internal.accounts.revokeRefreshCredential(input.credential); json(response, 204, {}); return;
        }
        if (path === "/internal/v1/accounts/credentials/rotate") {
          json(response, 200, await internal.accounts.rotateRefreshCredential(input.credential)); return;
        }
        if (path === "/internal/v1/accounts/providers/link") {
          if (!internal.identityLinks) { json(response, 503, { error: "identity_linking_not_configured" }); return; }
          const accountId = typeof input.accountId === "string" ? input.accountId : "";
          const provider = typeof input.provider === "string" ? input.provider : "";
          json(response, 200, await internal.identityLinks.link(accountId, provider, input.proof)); return;
        }
      } catch (error) {
        if (error instanceof InvalidRefreshCredentialError) { json(response, 401, { error: "invalid_credential" }); return; }
        if (error instanceof ProviderIdentityConflictError) { json(response, 409, { error: "provider_identity_conflict" }); return; }
        if (error instanceof NicknameTakenError) { json(response, 409, { error: "nickname_taken" }); return; }
        if (error instanceof InvalidNicknameError) { json(response, 400, { error: "invalid_nickname" }); return; }
        if (error instanceof InvalidProviderProofError) { json(response, 400, { error: "invalid_provider_proof" }); return; }
        if (error instanceof SyntaxError || error instanceof Error && /Invalid legacy account ID|request_too_large|invalid_json_body/.test(error.message)) {
          json(response, 400, { error: "invalid_request" }); return;
        }
        console.error(JSON.stringify({ level: "error", event: "control_plane_account_request_failed" }));
        json(response, 503, { error: "account_service_unavailable" }); return;
      }
    }

    if (path === "/internal/v1/registry/resolve") {
      if (!internal.registry || !hasInternalAuthorization(internal)) { json(response, 503, { error: "registry_not_configured" }); return; }
      if ((await authenticated(request, internal))?.role !== "identity-service") { json(response, 401, { error: "unauthorized" }); return; }
      if (request.method !== "POST") { json(response, 405, { error: "method_not_allowed" }); return; }
      try {
        const input = await body(request);
        const serverId = typeof input.serverId === "string" ? input.serverId : "";
        const clientVersion = typeof input.clientVersion === "string" ? input.clientVersion : "";
        if (!serverId || !clientVersion) { json(response, 400, { error: "invalid_request" }); return; }
        json(response, 200, await internal.registry.resolveCompatibleServer(serverId, clientVersion));
      } catch (error) {
        if (error instanceof ServerUnavailableError) { json(response, 404, { error: "server_unavailable" }); return; }
        if (error instanceof SyntaxError || error instanceof Error && /request_too_large|invalid_json_body/.test(error.message)) {
          json(response, 400, { error: "invalid_request" }); return;
        }
        console.error(JSON.stringify({ level: "error", event: "control_plane_registry_resolve_failed" }));
        json(response, 503, { error: "registry_unavailable" });
      }
      return;
    }

    if (path === "/internal/v1/analytics/client-events") {
      if (!internal.clientAnalytics || !hasInternalAuthorization(internal)) {
        json(response, 503, { error: "analytics_not_configured" }); return;
      }
      if ((await authenticated(request, internal))?.role !== "identity-service") {
        json(response, 401, { error: "unauthorized" }); return;
      }
      if (request.method !== "POST") { json(response, 405, { error: "method_not_allowed" }); return; }
      try {
        const input = await body(request);
        json(response, 202, await internal.clientAnalytics.ingest(parseArchivedClientEvents(input.events)));
      } catch (error) {
        if (error instanceof SyntaxError || error instanceof Error &&
            /client_analytics_invalid|request_too_large|invalid_json_body/.test(error.message)) {
          json(response, 400, { error: "invalid_request" }); return;
        }
        console.error(JSON.stringify({ level: "error", event: "control_plane_client_analytics_ingest_failed",
          message: error instanceof Error ? error.message : "unknown" }));
        json(response, 503, { error: "analytics_unavailable" });
      }
      return;
    }

    if (path === "/internal/v1/analytics/events") {
      if (!internal.analytics || !hasInternalAuthorization(internal)) { json(response, 503, { error: "analytics_not_configured" }); return; }
      const principal = await authenticated(request, internal);
      if (principal?.role !== "game-server" || !principal.serverId) { json(response, 401, { error: "unauthorized" }); return; }
      if (request.method !== "POST") { json(response, 405, { error: "method_not_allowed" }); return; }
      try {
        const input = await body(request);
        const events = parseAnalyticsEvents(input.events);
        json(response, 202, await internal.analytics.ingest({ serviceId: principal.serviceId, serverId: principal.serverId, role: "game-server" }, events));
      } catch (error) {
        if (error instanceof SyntaxError || error instanceof Error && /analytics_invalid|analytics_unknown|analytics_server|request_too_large|invalid_json_body/.test(error.message)) {
          json(response, 400, { error: "invalid_request" }); return;
        }
        const databaseCode = typeof error === "object" && error !== null && "code" in error
          ? String((error as { code?: unknown }).code ?? "unknown") : "unknown";
        const constraint = typeof error === "object" && error !== null && "constraint" in error
          ? String((error as { constraint?: unknown }).constraint ?? "unknown") : "unknown";
        console.error(JSON.stringify({ level: "error", event: "control_plane_analytics_ingest_failed", databaseCode, constraint }));
        json(response, 503, { error: "analytics_unavailable" });
      }
      return;
    }

    if (path?.startsWith("/internal/v1/commerce/")) {
      if (!internal.commerce || !hasInternalAuthorization(internal)) { json(response, 503, { error: "commerce_not_configured" }); return; }
      const principal = await authenticated(request, internal);
      if (!principal) { json(response, 401, { error: "unauthorized" }); return; }
      if (request.method !== "POST") { json(response, 405, { error: "method_not_allowed" }); return; }
      try {
        const input = await body(request);
        if (path === "/internal/v1/commerce/catalog") {
          if (principal.role !== "game-server" || !principal.serverId) { json(response, 401, { error: "unauthorized" }); return; }
          const provider = typeof input.provider === "string" ? input.provider : "";
          json(response, 200, { products: await internal.commerce.listCatalog(principal.serverId, provider) }); return;
        }
        const accountId = typeof input.accountId === "string" && uuid.test(input.accountId) ? input.accountId : "";
        if (!accountId) throw new CommerceInvalidRequestError("accountId is invalid");
        if (path === "/internal/v1/commerce/account-snapshot") {
          if (principal.role !== "game-server" || !principal.serverId) { json(response, 401, { error: "unauthorized" }); return; }
          json(response, 200, await internal.commerce.getStateForServer(accountId, principal.serverId)); return;
        }
        if (path === "/internal/v1/commerce/intents") {
          if (principal.role !== "identity-service") { json(response, 401, { error: "unauthorized" }); return; }
          const provider = typeof input.provider === "string" ? input.provider : "";
          const providerProductId = typeof input.providerProductId === "string" ? input.providerProductId : "";
          json(response, 201, await internal.commerce.createIntent(accountId, provider, providerProductId)); return;
        }
        if (path === "/internal/v1/commerce/purchases/confirm") {
          if (principal.role !== "identity-service") { json(response, 401, { error: "unauthorized" }); return; }
          const provider = typeof input.provider === "string" ? input.provider : "";
          json(response, 200, await internal.commerce.confirmPurchase(accountId, provider, input.proof)); return;
        }
        if (path === "/internal/v1/commerce/purchases/recover") {
          if (principal.role !== "identity-service") { json(response, 401, { error: "unauthorized" }); return; }
          const provider = typeof input.provider === "string" ? input.provider : "";
          json(response, 200, await internal.commerce.recoverPurchases(accountId, provider, input.proof)); return;
        }
        if (path === "/internal/v1/commerce/state") {
          if (principal.role !== "identity-service") { json(response, 401, { error: "unauthorized" }); return; }
          json(response, 200, await internal.commerce.getState(accountId)); return;
        }
        if (path === "/internal/v1/commerce/entitlements/check") {
          if (principal.role !== "game-server" || !principal.serverId) { json(response, 401, { error: "unauthorized" }); return; }
          const entitlementCode = typeof input.entitlementCode === "string" ? input.entitlementCode : "";
          json(response, 200, { granted: await internal.commerce.hasEntitlement(accountId, entitlementCode, principal.serverId) }); return;
        }
        json(response, 404, { error: "not_found" }); return;
      } catch (error) {
        if (error instanceof CommerceConflictError) { json(response, 409, { error: "commerce_conflict" }); return; }
        if (error instanceof CommerceInvalidRequestError || error instanceof InvalidProviderProofError ||
            error instanceof SyntaxError || error instanceof Error && /request_too_large|invalid_json_body/.test(error.message)) {
          json(response, 400, { error: "invalid_request" }); return;
        }
        console.error(JSON.stringify({ level: "error", event: "control_plane_commerce_request_failed" }));
        json(response, 503, { error: "commerce_unavailable" }); return;
      }
    }

    json(response, 404, { error: "not_found" });
  });
}

const analyticsType = /^[a-z][a-z0-9_]{0,63}$/;
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
function parseAnalyticsEvents(value: unknown): PlayAnalyticsEvent[] {
  if (!Array.isArray(value) || value.length === 0 || value.length > 100) throw new Error("analytics_invalid_events");
  return value.map(raw => {
    if (typeof raw !== "object" || raw === null || Array.isArray(raw)) throw new Error("analytics_invalid_event");
    const event = raw as Record<string, unknown>;
    const type = typeof event.type === "string" && analyticsType.test(event.type)
      ? event.type : undefined;
    if (!type || typeof event.eventId !== "string" || !uuid.test(event.eventId) || typeof event.playerId !== "string" || !uuid.test(event.playerId) ||
        typeof event.connectionId !== "string" || !uuid.test(event.connectionId) || typeof event.occurredAt !== "string" || Number.isNaN(new Date(event.occurredAt).getTime()))
      throw new Error("analytics_invalid_event");
    let payload: Record<string, string | number | boolean> | undefined;
    if (event.payload !== undefined) {
      if (typeof event.payload !== "object" || event.payload === null || Array.isArray(event.payload) || Object.keys(event.payload).length > 12)
        throw new Error("analytics_invalid_payload");
      payload = {};
      for (const [key, item] of Object.entries(event.payload as Record<string, unknown>)) {
        if (!/^[a-z][a-z0-9_]{0,31}$/.test(key) || !(typeof item === "string" || typeof item === "number" || typeof item === "boolean") ||
          (typeof item === "string" && item.length > 96) || (typeof item === "number" && !Number.isFinite(item))) throw new Error("analytics_invalid_payload");
        payload[key] = item;
      }
    }
    return { eventId: event.eventId, type, playerId: event.playerId, connectionId: event.connectionId, occurredAt: event.occurredAt, ...(payload ? { payload } : {}) };
  });
}
