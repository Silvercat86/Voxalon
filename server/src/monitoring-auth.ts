import { createHash, timingSafeEqual } from "node:crypto";

export interface MonitoringTokenHash {
  label: string;
  digest: Buffer;
}

const tokenLabelPattern = /^[a-z][a-z0-9_-]{0,31}$/;
const sha256Pattern = /^[a-f0-9]{64}$/i;

export function parseMonitoringTokenHashes(value: string | undefined): MonitoringTokenHash[] {
  if (value === undefined || value.trim() === "") return [];

  const entries: MonitoringTokenHash[] = [];
  const labels = new Set<string>();
  for (const rawEntry of value.split(",")) {
    const entry = rawEntry.trim();
    const separator = entry.indexOf(":");
    const label = separator < 0 ? "" : entry.slice(0, separator).trim();
    const hash = separator < 0 ? "" : entry.slice(separator + 1).trim();
    if (!tokenLabelPattern.test(label) || !sha256Pattern.test(hash))
      throw new Error("MONITORING_TOKEN_HASHES must contain comma-separated label:sha256 entries");
    if (labels.has(label)) throw new Error(`MONITORING_TOKEN_HASHES contains duplicate label '${label}'`);
    labels.add(label);
    entries.push({ label, digest: Buffer.from(hash, "hex") });
  }
  return entries;
}

export function isLoopbackAddress(address: string | undefined): boolean {
  if (address === undefined) return false;
  if (address === "::1" || address === "0:0:0:0:0:0:0:1") return true;
  const ipv4 = address.startsWith("::ffff:") ? address.slice(7) : address;
  return /^127(?:\.[0-9]{1,3}){3}$/.test(ipv4);
}

export function authenticateMonitoringRequest(
  authorization: string | string[] | undefined,
  configuredTokens: readonly MonitoringTokenHash[],
): string | undefined {
  if (typeof authorization !== "string" || !authorization.startsWith("Bearer ")) return undefined;

  const token = authorization.slice("Bearer ".length);
  if (token.length < 32 || token.length > 4096 || token.trim() !== token) return undefined;
  const presentedDigest = createHash("sha256").update(token, "utf8").digest();
  for (const configured of configuredTokens) {
    if (timingSafeEqual(presentedDigest, configured.digest)) return configured.label;
  }
  return undefined;
}
