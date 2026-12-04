import { createHmac, randomUUID, timingSafeEqual } from "node:crypto";
import { readFileSync } from "node:fs";
import { createServer, IncomingMessage, ServerResponse } from "node:http";
import { FixedWindowRateLimiter } from "./fixed-window-rate-limiter";
import { applyPublicCors } from "./public-cors";
import { CentralAccountClient, CentralAccountCredentialError, CentralAccountUnavailableError, CentralCommerceConflictError, CentralCommerceRequestError, CentralNicknameInvalidError, CentralNicknameTakenError, CentralServerUnavailableError, type CentralRegisteredServer } from "./central-account-client";
import { issueSignedToken, verifySignedToken } from "./signed-token";
import { LocalAccountProfiles } from "./local-account-profiles";
import { InvalidNicknameError, NicknameTakenError } from "./nickname-policy";
import { buildServerSelectorWindow, serverSelectorModes, serverSelectorRevision } from "./server-selector-ui";
import { ClientAnalyticsStore, InvalidClientAnalyticsError, parseClientAnalyticsBatch } from "./client-analytics";
import { ClientAnalyticsForwarder } from "./client-analytics-forwarder";

const port = Number.parseInt(process.env.PORT ?? "3100", 10);
const issuer = process.env.IDENTITY_ISSUER ?? "voxalon-identity";
const keyId = process.env.IDENTITY_KEY_ID ?? "primary-1";
const privateKeyPath = process.env.IDENTITY_PRIVATE_KEY_PATH;
const publicKeyPath = process.env.IDENTITY_PUBLIC_KEY_PATH;
if (!privateKeyPath || !publicKeyPath) throw new Error("Identity signing key paths are required");
const privateKey = readFileSync(privateKeyPath);
const publicKey = readFileSync(publicKeyPath);
const serverId = process.env.GAME_SERVER_ID ?? "voxalon-survival-1";
const webSocketUrl = process.env.GAME_WEBSOCKET_URL ?? "ws://localhost:3000";
const clientVersion = process.env.GAME_CLIENT_VERSION ?? "0.1.0";
const localClusterId = process.env.CLUSTER_ID ?? "local";
const configuredLaunchMode = process.env.IDENTITY_SERVER_SELECTION_MODE ?? "auto";
if (!["auto", "direct", "select"].includes(configuredLaunchMode))
  throw new Error("IDENTITY_SERVER_SELECTION_MODE must be auto, direct or select");
const configuredDefaultServerId = process.env.IDENTITY_DEFAULT_SERVER_ID ?? "";
const identityLifetimeSeconds = Math.max(86_400, Number.parseInt(process.env.IDENTITY_LIFETIME_SECONDS ?? "157680000", 10));
const sessionLifetimeSeconds = Math.max(30, Math.min(600, Number.parseInt(process.env.SESSION_LIFETIME_SECONDS ?? "120", 10)));
const requestLimiter = new FixedWindowRateLimiter(
  Math.max(10, Number.parseInt(process.env.IDENTITY_REQUESTS_PER_MINUTE ?? "120", 10)),
  60_000,
);
const newGuestLimiter = new FixedWindowRateLimiter(
  Math.max(1, Number.parseInt(process.env.IDENTITY_NEW_GUESTS_PER_WINDOW ?? "5", 10)),
  Math.max(60_000, Number.parseInt(process.env.IDENTITY_NEW_GUEST_WINDOW_MS ?? "600000", 10)),
);
const clientAnalyticsLimiter = new FixedWindowRateLimiter(60, 60_000);
const analyticsHashKey = process.env.ANALYTICS_INSTALLATION_HMAC_KEY;
if (analyticsHashKey && analyticsHashKey.length < 32)
  throw new Error("ANALYTICS_INSTALLATION_HMAC_KEY must contain at least 32 characters");
const clientAnalytics = new ClientAnalyticsStore(process.env.CLIENT_ANALYTICS_PATH ?? "data/client-analytics",
  analyticsHashKey ? Buffer.from(analyticsHashKey, "utf8") : privateKey);
const analyticsUuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
function analyticsAttemptIds(body: Record<string, unknown>): { installationId: string; launchId: string; attemptId: string } | null {
  return typeof body.installationId === "string" && analyticsUuid.test(body.installationId) &&
    typeof body.launchId === "string" && analyticsUuid.test(body.launchId) &&
    typeof body.attemptId === "string" && analyticsUuid.test(body.attemptId)
    ? { installationId: body.installationId, launchId: body.launchId, attemptId: body.attemptId } : null;
}
const controlPlaneUrl = process.env.CONTROL_PLANE_URL;
const controlPlaneToken = process.env.CONTROL_PLANE_IDENTITY_SERVICE_TOKEN;
if (Boolean(controlPlaneUrl) !== Boolean(controlPlaneToken)) throw new Error("CONTROL_PLANE_URL and CONTROL_PLANE_IDENTITY_SERVICE_TOKEN must be configured together");
const centralAccounts = controlPlaneUrl && controlPlaneToken
  ? new CentralAccountClient(controlPlaneUrl, controlPlaneToken, Math.max(250, Number.parseInt(process.env.CONTROL_PLANE_REQUEST_TIMEOUT_MS ?? "2000", 10)))
  : undefined;
const analyticsForwarder = controlPlaneUrl && controlPlaneToken
  ? new ClientAnalyticsForwarder(process.env.CLIENT_ANALYTICS_PATH ?? "data/client-analytics",
    controlPlaneUrl, controlPlaneToken) : undefined;
analyticsForwarder?.start();
const localProfiles = centralAccounts ? undefined : new LocalAccountProfiles(process.env.IDENTITY_PROFILE_PATH ?? "data/identity-profiles.json");
class InvalidIdentityError extends Error { constructor() { super("Invalid identity"); } }

function json(response: ServerResponse, status: number, body: unknown): void {
  response.writeHead(status, { "content-type": "application/json", "cache-control": "no-store" });
  response.end(JSON.stringify(body));
}

function clientAddress(request: IncomingMessage): string {
  const forwarded = request.headers["x-forwarded-for"];
  const value = Array.isArray(forwarded) ? forwarded.at(-1) : forwarded;
  return value?.split(",").at(-1)?.trim() || request.socket.remoteAddress || "unknown";
}

function applyRateLimit(response: ServerResponse, limiter: FixedWindowRateLimiter, key: string): boolean {
  const result = limiter.consume(key);
  if (result.allowed) return true;
  response.setHeader("Retry-After", result.retryAfterSeconds.toString());
  json(response, 429, { error: "rate_limited", retryAfterSeconds: result.retryAfterSeconds });
  return false;
}

const selectorWindowId = "identity.server_selector";
interface SelectorState { version: 1; clientVersion: string; modeId: string; recentServerId: string; }

function encodeSelectorState(state: SelectorState): string {
  const payload = Buffer.from(JSON.stringify(state)).toString("base64url");
  const signature = createHmac("sha256", privateKey).update(payload).digest("base64url");
  return `${payload}.${signature}`;
}

function decodeSelectorState(token: unknown): SelectorState | null {
  if (typeof token !== "string" || token.length > 512 || !/^[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+$/.test(token))
    return null;
  const [payload, signature] = token.split(".");
  const received = Buffer.from(signature, "base64url");
  const expected = createHmac("sha256", privateKey).update(payload).digest();
  if (received.length !== expected.length || !timingSafeEqual(received, expected)) return null;
  try {
    const value = JSON.parse(Buffer.from(payload, "base64url").toString("utf8")) as SelectorState;
    return value?.version === 1 && typeof value.clientVersion === "string" && value.clientVersion.length <= 32 &&
      typeof value.modeId === "string" && value.modeId.length <= 80 &&
      typeof value.recentServerId === "string" && value.recentServerId.length <= 80 ? value : null;
  } catch { return null; }
}

async function listDirectoryServers(version: string): Promise<CentralRegisteredServer[]> {
  if (centralAccounts) return centralAccounts.listServers(version);
  return [{ id: serverId, clusterId: localClusterId,
    name: "Voxalon Survival", nameI18n: { ru: "Voxalon Выживание", en: "Voxalon Survival" },
    description: "Основной survival-сервер",
    descriptionI18n: { ru: "Основной survival-сервер", en: "Main survival server" },
    modeId: "survival", worldId: "", webSocketUrl, clientVersion, protocolVersion: 1,
    sessionApiUrl: "", onlinePlayers: 0 }];
}

function directoryPayload(servers: readonly CentralRegisteredServer[],
  uiVersion: number, recentServerId: string, requestedVersion: string) {
  if (servers.length === 0)
    return { servers, launchMode: "unavailable", directServerId: "", uiRevision: 1 };
  const launchMode = configuredLaunchMode === "select" ? "select"
    : configuredLaunchMode === "direct" || servers.length === 1 ? "direct" : "select";
  const directServerId = launchMode === "direct"
    ? (servers.some(server => server.id === configuredDefaultServerId)
      ? configuredDefaultServerId : servers[0].id)
    : "";
  const selector = launchMode === "select" && uiVersion >= 1
    ? buildServerSelectorWindow(servers, recentServerId) : null;
  return {
    servers,
    launchMode,
    directServerId,
    uiRevision: selector ? serverSelectorRevision(selector, servers) : 1,
    ...(selector ? { serverSelectorWindow: selector,
      uiState: encodeSelectorState({ version: 1, clientVersion: requestedVersion,
        modeId: "", recentServerId }) } : {}),
  };
}

async function readJson(request: IncomingMessage): Promise<Record<string, unknown>> {
  const chunks: Buffer[] = [];
  let length = 0;
  for await (const chunk of request) {
    const value = Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk);
    length += value.length;
    if (length > 16_384) throw new Error("request_too_large");
    chunks.push(value);
  }
  if (chunks.length === 0) return {};
  return JSON.parse(Buffer.concat(chunks).toString("utf8")) as Record<string, unknown>;
}

const httpServer = createServer(async (request, response) => {
  // Browser origins are distribution locations, not an authentication boundary.
  // Credentials are explicit Bearer values, while guest creation is protected by
  // server-owned identities and rate limits, so the API can be used from any host.
  applyPublicCors(response);
  if (request.method === "OPTIONS") { response.writeHead(204); response.end(); return; }
  const path = request.url?.split("?", 1)[0];
  if (request.method === "GET" && (path === "/healthz" || path === "/readyz")) {
    const analytics = clientAnalytics.status();
    json(response, 200, { status: "ready", analytics,
      ...(analyticsForwarder ? { analyticsForwarder: analyticsForwarder.status() } : {}) }); return;
  }
  if (request.method === "POST" && path === "/v1/analytics/events") {
    if (!applyRateLimit(response, clientAnalyticsLimiter, `analytics:${clientAddress(request)}`)) return;
    try {
      const batch = parseClientAnalyticsBatch(await readJson(request));
      json(response, 202, { accepted: await clientAnalytics.append(batch) });
    } catch (error) {
      if (error instanceof InvalidClientAnalyticsError || error instanceof SyntaxError ||
          error instanceof Error && error.message === "request_too_large") {
        json(response, 400, { error: "invalid_analytics_batch" }); return;
      }
      console.error(JSON.stringify({ level: "error", event: "client_analytics_write_failed",
        message: error instanceof Error ? error.message : "unknown" }));
      json(response, 503, { error: "analytics_unavailable" });
    }
    return;
  }
  if (request.method === "GET" && path === "/v1/servers") {
    const directoryRequest = new URL(request.url ?? "/v1/servers", "http://identity.invalid");
    const requestedVersion = directoryRequest.searchParams.get("clientVersion") ?? clientVersion;
    const uiVersion = Math.max(0, Number.parseInt(directoryRequest.searchParams.get("uiVersion") ?? "0", 10) || 0);
    const recentServerId = (directoryRequest.searchParams.get("recentServerId") ?? "").slice(0, 80);
    try { json(response, 200, directoryPayload(await listDirectoryServers(requestedVersion),
      uiVersion, recentServerId, requestedVersion)); }
    catch { json(response, 503, { error: "registry_unavailable" }); }
    return;
  }
  if (request.method === "POST" && path === "/v1/ui/refresh") {
    if (!applyRateLimit(response, requestLimiter, `ui:${clientAddress(request)}`)) return;
    try {
      const input = await readJson(request);
      const state = decodeSelectorState(input.uiState);
      if (input.windowId !== selectorWindowId || input.uiVersion !== 1 ||
          typeof input.clientVersion !== "string" || input.clientVersion !== state?.clientVersion ||
          !Number.isInteger(input.revision) || (input.revision as number) < 0 ||
          (input.revision as number) > 0xffffffff ||
          typeof input.actionId !== "string" || input.actionId.length > 80 ||
          typeof input.selection !== "string" || input.selection.length > 80 || !state) {
        json(response, 400, { error: "invalid_ui_request" }); return;
      }
      const servers = await listDirectoryServers(state.clientVersion);
      let modeId = state.modeId;
      const modes = ["all", ...serverSelectorModes(servers)];
      const modeAction = /^identity\.mode\.(\d+)$/.exec(input.actionId);
      if (input.actionId === "identity.mode" || modeAction) {
        if (modeAction && modes[Number(modeAction[1])] !== input.selection) {
          json(response, 400, { error: "invalid_ui_action" }); return;
        }
        modeId = input.selection === "all" ? "" : input.selection;
        if (modeId && !modes.includes(modeId)) {
          json(response, 400, { error: "invalid_ui_action" }); return;
        }
      } else if (input.actionId !== "" &&
          !(input.actionId === "identity.refresh" && input.selection === "refresh")) {
        json(response, 400, { error: "invalid_ui_action" }); return;
      }
      if (modeId && !serverSelectorModes(servers).includes(modeId)) modeId = "";
      const window = buildServerSelectorWindow(servers, state.recentServerId, modeId);
      const revision = serverSelectorRevision(window, servers);
      const changed = revision !== input.revision;
      json(response, 200, { windowId: selectorWindowId, uiRevision: revision,
        uiState: encodeSelectorState({ ...state, modeId }), changed,
        ...(changed ? { window, servers } : {}) });
    } catch (error) {
      if (error instanceof SyntaxError || error instanceof Error && /request_too_large/.test(error.message))
        json(response, 400, { error: "invalid_ui_request" });
      else json(response, 503, { error: "registry_unavailable" });
    }
    return;
  }
  if (request.method === "POST" && path === "/v1/account/nickname") {
    const address = clientAddress(request);
    if (!applyRateLimit(response, requestLimiter, `nickname:${address}`)) return;
    const authorization = request.headers.authorization;
    const credential = authorization?.startsWith("Bearer ") ? authorization.slice(7).trim() : "";
    if (!credential) { json(response, 401, { error: "invalid_identity" }); return; }
    try {
      let accountId: string;
      try {
        accountId = centralAccounts
          ? (await centralAccounts.authenticateRefreshCredential(credential)).accountId
          : verifySignedToken(credential, publicKey, { issuer, audience: "voxalon-identity", type: "identity" }).sub;
      } catch (error) {
        if (error instanceof CentralAccountUnavailableError) throw error;
        throw new InvalidIdentityError();
      }
      const input = await readJson(request);
      const nickname = centralAccounts
        ? await centralAccounts.renameNickname(accountId, input.nickname)
        : localProfiles!.rename(accountId, input.nickname);
      json(response, 200, { nickname });
    } catch (error) {
      if (error instanceof InvalidNicknameError || error instanceof CentralNicknameInvalidError) { json(response, 400, { error: "invalid_nickname" }); return; }
      if (error instanceof NicknameTakenError || error instanceof CentralNicknameTakenError) { json(response, 409, { error: "nickname_taken" }); return; }
      if (error instanceof InvalidIdentityError) { json(response, 401, { error: "invalid_identity" }); return; }
      if (error instanceof CentralAccountUnavailableError) { json(response, 503, { error: "account_service_unavailable" }); return; }
      if (error instanceof SyntaxError || error instanceof Error && /request_too_large/.test(error.message)) {
        json(response, 400, { error: "invalid_request" }); return;
      }
      json(response, 503, { error: "account_service_unavailable" });
    }
    return;
  }
  if (request.method === "POST" && (path?.startsWith("/v1/commerce/") || path === "/v1/identity/providers/link")) {
    const address = clientAddress(request);
    if (!applyRateLimit(response, requestLimiter, `commerce:${address}`)) return;
    if (!centralAccounts) { json(response, 503, { error: "commerce_unavailable" }); return; }
    const authorization = request.headers.authorization;
    const credential = authorization?.startsWith("Bearer ") ? authorization.slice(7).trim() : "";
    if (!credential) { json(response, 401, { error: "invalid_identity" }); return; }
    try {
      const input = await readJson(request);
      const requestedClusterId = typeof input.clusterId === "string" ? input.clusterId : "";
      if (requestedClusterId !== localClusterId) { json(response, 409, { error: "cluster_mismatch" }); return; }
      const account = await centralAccounts.authenticateRefreshCredential(credential);
      if (path === "/v1/identity/providers/link") {
        const provider = typeof input.provider === "string" ? input.provider : "";
        json(response, 200, await centralAccounts.linkProviderIdentity(account.accountId, provider, input.proof)); return;
      }
      if (path === "/v1/commerce/intents") {
        const provider = typeof input.provider === "string" ? input.provider : "";
        const providerProductId = typeof input.providerProductId === "string" ? input.providerProductId : "";
        json(response, 201, await centralAccounts.createCommerceIntent(account.accountId, provider, providerProductId)); return;
      }
      if (path === "/v1/commerce/purchases/confirm") {
        const provider = typeof input.provider === "string" ? input.provider : "";
        json(response, 200, await centralAccounts.confirmCommercePurchase(account.accountId, provider, input.proof)); return;
      }
      if (path === "/v1/commerce/purchases/recover") {
        const provider = typeof input.provider === "string" ? input.provider : "";
        json(response, 200, await centralAccounts.recoverCommercePurchases(account.accountId, provider, input.proof)); return;
      }
      if (path === "/v1/commerce/state") {
        json(response, 200, await centralAccounts.getCommerceState(account.accountId)); return;
      }
      json(response, 404, { error: "not_found" }); return;
    } catch (error) {
      if (error instanceof CentralAccountCredentialError) { json(response, 401, { error: "invalid_identity" }); return; }
      if (error instanceof CentralCommerceRequestError) { json(response, 400, { error: "invalid_request" }); return; }
      if (error instanceof CentralCommerceConflictError) { json(response, 409, { error: "commerce_conflict" }); return; }
      if (error instanceof SyntaxError || error instanceof Error && /request_too_large/.test(error.message)) {
        json(response, 400, { error: "invalid_request" }); return;
      }
      json(response, 503, { error: "commerce_unavailable" }); return;
    }
  }
  if (request.method === "POST" && path === "/v1/guest/session") {
    const address = clientAddress(request);
    if (!applyRateLimit(response, requestLimiter, `session:${address}`)) return;
    const authorization = request.headers.authorization;
    const existingCredential = authorization?.startsWith("Bearer ") ? authorization.slice(7).trim() : "";
    if (!existingCredential && !applyRateLimit(response, newGuestLimiter, `new-guest:${address}`)) return;
    try {
      const body = await readJson(request);
      const requestedServerId = typeof body.serverId === "string" ? body.serverId : "";
      const requestedClientVersion = typeof body.clientVersion === "string" ? body.clientVersion : clientVersion;
      let targetServerId = serverId;
      let targetWebSocketUrl = webSocketUrl;
      let targetClusterId = localClusterId;
      if (centralAccounts) {
        const target = await centralAccounts.resolveServer(requestedServerId, requestedClientVersion);
        const requestedClusterId = typeof body.clusterId === "string" ? body.clusterId : "";
        if (requestedClusterId && requestedClusterId !== target.clusterId) { json(response, 409, { error: "cluster_mismatch" }); return; }
        targetServerId = target.id;
        targetWebSocketUrl = target.webSocketUrl;
        targetClusterId = target.clusterId;
      } else if (requestedServerId !== serverId) { json(response, 404, { error: "server_not_found" }); return; }
      const now = Math.floor(Date.now() / 1000);
      let playerId: string;
      let identityCredential: string;
      let identityReset = false;
      if (existingCredential) {
        if (centralAccounts) {
          try {
            const account = await centralAccounts.authenticateRefreshCredential(existingCredential);
            playerId = account.accountId;
            identityCredential = existingCredential;
          } catch (error) {
            if (error instanceof CentralAccountUnavailableError) throw error;
            if (!(error instanceof CentralAccountCredentialError)) throw error;
            let legacyPlayerId: string | undefined;
            try {
              legacyPlayerId = verifySignedToken(existingCredential, publicKey, {
                issuer, audience: "voxalon-identity", type: "identity", now,
              }).sub;
            } catch { /* Not a valid legacy credential. */ }
            if (legacyPlayerId !== undefined) {
              const migrated = await centralAccounts.migrateLegacyAccount(legacyPlayerId);
              playerId = migrated.accountId;
              identityCredential = migrated.credential;
            } else {
              // A stale opaque credential cannot prove ownership after expiry,
              // revocation or an operator reset. Treat it like an anonymous first
              // visit, under the same creation limit, and return its replacement
              // so existing clients recover without clearing browser storage.
              if (!applyRateLimit(response, newGuestLimiter, `new-guest:${address}`)) return;
              const replacement = await centralAccounts.createGuest();
              playerId = replacement.accountId;
              identityCredential = replacement.credential;
              identityReset = true;
            }
          }
        } else {
          try {
            const claims = verifySignedToken(existingCredential, publicKey, {
              issuer, audience: "voxalon-identity", type: "identity", now,
            });
            playerId = claims.sub;
            identityCredential = existingCredential;
          } catch {
            if (!applyRateLimit(response, newGuestLimiter, `new-guest:${address}`)) return;
            playerId = randomUUID();
            identityCredential = issueSignedToken({
              iss: issuer, aud: "voxalon-identity", sub: playerId, typ: "identity",
              iat: now, exp: now + identityLifetimeSeconds,
            }, privateKey, keyId);
            identityReset = true;
          }
        }
      } else {
        if (centralAccounts) {
          const account = await centralAccounts.createGuest();
          playerId = account.accountId;
          identityCredential = account.credential;
        } else {
          playerId = randomUUID();
          identityCredential = issueSignedToken({
            iss: issuer, aud: "voxalon-identity", sub: playerId, typ: "identity",
            iat: now, exp: now + identityLifetimeSeconds,
          }, privateKey, keyId);
        }
      }
      const nickname = centralAccounts
        ? await centralAccounts.getOrCreateNickname(playerId)
        : localProfiles!.getOrCreate(playerId);
      const expiresAt = now + sessionLifetimeSeconds;
      const attemptIds = analyticsAttemptIds(body);
      const sessionTicket = issueSignedToken({
        iss: issuer, aud: "voxalon-game", sub: playerId, typ: "session",
        serverId: targetServerId, clusterId: targetClusterId, nickname, iat: now, exp: expiresAt,
        ...(attemptIds ? { launchId: attemptIds.launchId, attemptId: attemptIds.attemptId,
          installation: clientAnalytics.installationHash(attemptIds.installationId) } : {}),
      }, privateKey, keyId);
      if (attemptIds) {
        try { await clientAnalytics.appendSessionLink(attemptIds, playerId, targetServerId, targetClusterId); }
        catch (error) {
          console.error(JSON.stringify({ level: "error", event: "analytics_identity_link_write_failed",
            message: error instanceof Error ? error.message : "unknown" }));
        }
      }
      json(response, 200, { playerId, nickname, identityCredential, identityReset, clusterId: targetClusterId, sessionTicket, expiresAt, webSocketUrl: targetWebSocketUrl });
    } catch (error) {
      if (error instanceof CentralServerUnavailableError) { json(response, 404, { error: "server_not_found" }); return; }
      if (error instanceof CentralAccountUnavailableError) { json(response, 503, { error: "account_service_unavailable" }); return; }
      if (error instanceof SyntaxError || error instanceof Error && /request_too_large/.test(error.message)) {
        json(response, 400, { error: "invalid_request" }); return;
      }
      json(response, 503, { error: "account_service_unavailable" });
    }
    return;
  }
  json(response, 404, { error: "not_found" });
});

httpServer.listen(port, "127.0.0.1", () => console.log(`Voxalon identity service listening on http://127.0.0.1:${port}`));
