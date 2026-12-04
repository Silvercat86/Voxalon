import { Pool } from "pg";
import { AccountStore } from "./control-plane/accounts";
import { createControlPlaneHttpServer } from "./control-plane/http-server";
import { checkDatabaseReadiness } from "./control-plane/readiness";
import { RegistryStore } from "./control-plane/registry";
import { ServiceIdentityStore } from "./control-plane/service-identities";
import { PlayAnalyticsStore } from "./control-plane/play-analytics";
import { ClientAnalyticsPgStore } from "./control-plane/client-analytics";
import { CommerceService, CommerceStore } from "./control-plane/commerce";
import { CommerceProviderAdapter, FakeCommerceProvider, YandexGamesCommerceProvider } from "./control-plane/commerce-providers";
import { IdentityLinkService, YandexGamesIdentityProvider } from "./control-plane/identity-providers";

function positiveInteger(value: string | undefined, fallback: number, name: string): number {
  const parsed = Number.parseInt(value ?? String(fallback), 10);
  if (!Number.isSafeInteger(parsed) || parsed <= 0) throw new Error(`${name} must be a positive integer`);
  return parsed;
}

const databaseUrl = process.env.CONTROL_PLANE_DATABASE_URL;
if (!databaseUrl) throw new Error("CONTROL_PLANE_DATABASE_URL is required");

const port = positiveInteger(process.env.PORT, 3200, "PORT");
const connectTimeoutMs = positiveInteger(
  process.env.CONTROL_PLANE_DB_CONNECT_TIMEOUT_MS,
  2_000,
  "CONTROL_PLANE_DB_CONNECT_TIMEOUT_MS",
);
const pool = new Pool({
  connectionString: databaseUrl,
  connectionTimeoutMillis: connectTimeoutMs,
  max: positiveInteger(process.env.CONTROL_PLANE_DB_POOL_SIZE, 5, "CONTROL_PLANE_DB_POOL_SIZE"),
  statement_timeout: positiveInteger(
    process.env.CONTROL_PLANE_DB_STATEMENT_TIMEOUT_MS,
    3_000,
    "CONTROL_PLANE_DB_STATEMENT_TIMEOUT_MS",
  ),
});
const identityServiceToken = process.env.CONTROL_PLANE_IDENTITY_SERVICE_TOKEN;
const refreshLifetimeSeconds = positiveInteger(
  process.env.CONTROL_PLANE_REFRESH_LIFETIME_SECONDS, 15_768_000, "CONTROL_PLANE_REFRESH_LIFETIME_SECONDS",
);
const analyticsReconnectGraceSeconds = positiveInteger(
  process.env.CONTROL_PLANE_ANALYTICS_RECONNECT_GRACE_SECONDS, 300, "CONTROL_PLANE_ANALYTICS_RECONNECT_GRACE_SECONDS",
);
const analyticsSweepIntervalMs = positiveInteger(
  process.env.CONTROL_PLANE_ANALYTICS_SWEEP_INTERVAL_MS, 60_000, "CONTROL_PLANE_ANALYTICS_SWEEP_INTERVAL_MS",
);
pool.on("error", error => {
  const code = typeof error === "object" && error !== null && "code" in error
    ? String((error as { code?: unknown }).code ?? "unknown")
    : "unknown";
  console.error(JSON.stringify({ level: "error", event: "control_plane_database_pool_error", code }));
});

const analytics = new PlayAnalyticsStore(pool, analyticsReconnectGraceSeconds);
const commerceStore = new CommerceStore(pool, positiveInteger(
  process.env.CONTROL_PLANE_COMMERCE_INTENT_LIFETIME_SECONDS, 900, "CONTROL_PLANE_COMMERCE_INTENT_LIFETIME_SECONDS",
));
const commerceProviders: CommerceProviderAdapter[] = [];
if (process.env.CONTROL_PLANE_FAKE_COMMERCE_SECRET)
  commerceProviders.push(new FakeCommerceProvider(process.env.CONTROL_PLANE_FAKE_COMMERCE_SECRET));
if (process.env.CONTROL_PLANE_YANDEX_GAMES_SECRET)
  commerceProviders.push(new YandexGamesCommerceProvider(
    process.env.CONTROL_PLANE_YANDEX_GAMES_SECRET,
    positiveInteger(process.env.CONTROL_PLANE_YANDEX_SIGNATURE_MAXIMUM_AGE_SECONDS, 900, "CONTROL_PLANE_YANDEX_SIGNATURE_MAXIMUM_AGE_SECONDS"),
  ));
const commerce = new CommerceService(commerceStore, commerceProviders, positiveInteger(
  process.env.CONTROL_PLANE_COMMERCE_RECOVERY_GRACE_SECONDS, 2_592_000, "CONTROL_PLANE_COMMERCE_RECOVERY_GRACE_SECONDS",
));
const accounts = new AccountStore(pool, refreshLifetimeSeconds);
const identityLinks = new IdentityLinkService(accounts, process.env.CONTROL_PLANE_YANDEX_GAMES_SECRET
  ? [new YandexGamesIdentityProvider(
    process.env.CONTROL_PLANE_YANDEX_GAMES_SECRET,
    positiveInteger(process.env.CONTROL_PLANE_YANDEX_SIGNATURE_MAXIMUM_AGE_SECONDS, 900, "CONTROL_PLANE_YANDEX_SIGNATURE_MAXIMUM_AGE_SECONDS"),
  )]
  : []);
const analyticsSweep = setInterval(() => {
  void analytics.closeExpiredSessions().catch(() => console.error(JSON.stringify({ level: "error", event: "control_plane_analytics_sweep_failed" })));
}, analyticsSweepIntervalMs);
analyticsSweep.unref();
const server = createControlPlaneHttpServer(
  () => checkDatabaseReadiness(pool),
  {
    commit: process.env.BUILD_COMMIT ?? "unknown",
    builtAt: process.env.BUILD_TIME ?? "unknown",
  },
  {
    token: identityServiceToken,
    authorizer: new ServiceIdentityStore(pool, identityServiceToken),
    accounts,
    identityLinks,
    registry: new RegistryStore(pool),
    analytics,
    clientAnalytics: new ClientAnalyticsPgStore(pool),
    commerce,
  },
);

let shuttingDown = false;
async function shutdown(signal: string): Promise<void> {
  if (shuttingDown) return;
  shuttingDown = true;
  console.log(JSON.stringify({ level: "info", event: "control_plane_shutdown_started", signal }));
  server.close(async () => {
    clearInterval(analyticsSweep);
    await pool.end();
    console.log(JSON.stringify({ level: "info", event: "control_plane_stopped" }));
    process.exit(0);
  });
  setTimeout(() => process.exit(1), 10_000).unref();
}

process.once("SIGTERM", () => void shutdown("SIGTERM"));
process.once("SIGINT", () => void shutdown("SIGINT"));
server.listen(port, "127.0.0.1", () => {
  console.log(JSON.stringify({ level: "info", event: "control_plane_listening", port }));
});
