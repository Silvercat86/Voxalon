import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";

export interface ClaimPosition { x: number; y: number; z: number; }
export type ClaimTier = "gold" | "diamond" | "netherite";
function configuredInteger(name: string, fallback: number, minimum: number, maximum: number): number {
  const raw = process.env[name];
  if (raw === undefined || raw.trim() === "") return fallback;
  const value = Number(raw);
  if (!Number.isSafeInteger(value) || value < minimum || value > maximum)
    throw new Error(`${name} must be an integer from ${minimum} to ${maximum}`);
  return value;
}
export const REGION_CORE_MAX_HP = configuredInteger("REGION_CORE_MAX_HP", 100, 1, 100_000);
export const MAX_ACTIVE_REGIONS_PER_OWNER = configuredInteger("MAX_ACTIVE_REGIONS_PER_OWNER", 1, 1, 100);
// REGION_CORE_RADIUS remains the middle (diamond) radius for existing deployments.
export const REGION_CORE_RADIUS = configuredInteger("REGION_CORE_RADIUS", 7, 1, 64);
const REGION_CORE_GOLD_RADIUS = configuredInteger("REGION_CORE_GOLD_RADIUS", Math.max(1, REGION_CORE_RADIUS - 3), 1, 64);
const REGION_CORE_DIAMOND_RADIUS = configuredInteger("REGION_CORE_DIAMOND_RADIUS", REGION_CORE_RADIUS, 1, 64);
const REGION_CORE_NETHERITE_RADIUS = configuredInteger("REGION_CORE_NETHERITE_RADIUS", Math.min(64, REGION_CORE_RADIUS + 3), 1, 64);
export interface Claim {
  center: ClaimPosition;
  tier: ClaimTier;
  ownerId: string;
  memberIds: string[];
  coreHp?: number;
  breachedUntil?: number;
  antiRaidUntil?: number;
  lastRaidAt?: number;
}
export interface RaidCooldown { center: ClaimPosition; tier: ClaimTier; expiresAt: number; }
type ClaimDocument = { version: 2; claims: Claim[]; cooldowns: RaidCooldown[] };

export function claimRadius(tier: ClaimTier): number {
  return tier === "gold" ? REGION_CORE_GOLD_RADIUS : tier === "diamond" ? REGION_CORE_DIAMOND_RADIUS : REGION_CORE_NETHERITE_RADIUS;
}

export function containsClaimPosition(claim: Claim, point: ClaimPosition): boolean {
  const radius = claimRadius(claim.tier);
  return point.x >= claim.center.x - radius && point.x <= claim.center.x + radius &&
    point.y >= claim.center.y - radius && point.y <= claim.center.y + radius &&
    point.z >= claim.center.z - radius && point.z <= claim.center.z + radius;
}

export function claimsOverlap(left: Pick<Claim, "center" | "tier">, right: Pick<Claim, "center" | "tier">): boolean {
  const reach = claimRadius(left.tier) + claimRadius(right.tier);
  return Math.abs(left.center.x - right.center.x) <= reach &&
    Math.abs(left.center.y - right.center.y) <= reach &&
    Math.abs(left.center.z - right.center.z) <= reach;
}

function validIdentity(value: unknown): value is string {
  return typeof value === "string" && value.length > 0 && value.length <= 128;
}

function validClaim(value: unknown): value is Claim {
  if (value === null || typeof value !== "object") return false;
  const claim = value as Partial<Claim>;
  return (claim.tier === "gold" || claim.tier === "diamond" || claim.tier === "netherite") &&
    claim.center !== undefined && [claim.center.x, claim.center.y, claim.center.z].every(Number.isSafeInteger) &&
    validIdentity(claim.ownerId) && Array.isArray(claim.memberIds) &&
    claim.memberIds.every(validIdentity) && !claim.memberIds.includes(claim.ownerId) &&
    new Set(claim.memberIds).size === claim.memberIds.length &&
    (claim.coreHp === undefined || Number.isInteger(claim.coreHp) && claim.coreHp >= 0 && claim.coreHp <= REGION_CORE_MAX_HP) &&
    [claim.breachedUntil, claim.antiRaidUntil, claim.lastRaidAt].every(value => value === undefined || Number.isSafeInteger(value));
}

function cloneClaim(claim: Claim): Claim {
  return { ...claim, center: { ...claim.center }, memberIds: [...claim.memberIds] };
}

function validCooldown(value: unknown): value is RaidCooldown {
  if (value === null || typeof value !== "object") return false;
  const cooldown = value as Partial<RaidCooldown>;
  return (cooldown.tier === "gold" || cooldown.tier === "diamond" || cooldown.tier === "netherite") && cooldown.center !== undefined &&
    [cooldown.center.x, cooldown.center.y, cooldown.center.z, cooldown.expiresAt].every(Number.isSafeInteger) &&
    cooldown.expiresAt! > 0;
}

function cloneCooldown(cooldown: RaidCooldown): RaidCooldown {
  return { center: { ...cooldown.center }, tier: cooldown.tier, expiresAt: cooldown.expiresAt };
}

function samePosition(left: ClaimPosition, right: ClaimPosition): boolean {
  return left.x === right.x && left.y === right.y && left.z === right.z;
}

/** Persistent authority for claim geometry and membership. World/core transactions are a separate integration step. */
export class ClaimStore {
  private claims: Claim[] = [];
  private cooldowns: RaidCooldown[] = [];

  public constructor(private readonly filePath: string) {
    if (!existsSync(filePath)) return;
    const document = JSON.parse(readFileSync(filePath, "utf8")) as { version?: number; claims?: unknown; cooldowns?: unknown };
    if (![1, 2, 3].includes(document.version ?? 0) || !Array.isArray(document.claims) || !document.claims.every(validClaim) ||
        ((document.version === 2 || document.version === 3) && (!Array.isArray(document.cooldowns) || !document.cooldowns.every(validCooldown))))
      throw new Error("Invalid claim store");
    for (const claim of document.claims as Claim[]) {
      if (this.claims.some(existing => claimsOverlap(existing, claim)))
        throw new Error("Overlapping claims in claim store");
      this.claims.push(cloneClaim(claim));
    }
    this.cooldowns = (document.version === 2 || document.version === 3 ? document.cooldowns as RaidCooldown[] : []).map(cloneCooldown);
    if (document.version !== 3) this.commit(this.all(), this.cooldowns);
  }

  public all(): Claim[] { return this.claims.map(cloneClaim); }
  public activeCooldowns(now = Date.now()): RaidCooldown[] {
    return this.cooldowns.filter(cooldown => cooldown.expiresAt > now).map(cloneCooldown);
  }

  public at(point: ClaimPosition): Claim | undefined {
    const claim = this.claims.find(candidate => containsClaimPosition(candidate, point));
    return claim === undefined ? undefined : cloneClaim(claim);
  }

  public atCore(position: ClaimPosition): Claim | undefined {
    const claim = this.claims.find(candidate => samePosition(candidate.center, position));
    return claim === undefined ? undefined : cloneClaim(claim);
  }

  public canUse(playerId: string, point: ClaimPosition, now = Date.now()): boolean {
    const claim = this.at(point);
    if (claim !== undefined && (claim.breachedUntil ?? 0) > now) return true;
    return claim === undefined || claim.ownerId === playerId || claim.memberIds.includes(playerId);
  }

  public canBreakCore(playerId: string, position: ClaimPosition): boolean {
    const claim = this.atCore(position);
    return claim === undefined || claim.ownerId === playerId;
  }

  public create(claim: Claim, now = Date.now()): "created" | "invalid" | "overlap" | "raid_cooldown" | "owner_limit" {
    if (!validClaim(claim)) return "invalid";
    claim = { ...claim, coreHp: claim.coreHp ?? REGION_CORE_MAX_HP };
    if (this.claims.some(existing => claimsOverlap(existing, claim))) return "overlap";
    if (this.claims.filter(existing => existing.ownerId === claim.ownerId).length >= MAX_ACTIVE_REGIONS_PER_OWNER)
      return "owner_limit";
    if (this.cooldowns.some(cooldown => cooldown.expiresAt > now && claimsOverlap(cooldown, claim))) return "raid_cooldown";
    this.commit([...this.claims, cloneClaim(claim)], this.cooldowns.filter(cooldown => cooldown.expiresAt > now));
    return "created";
  }

  public damageCore(position: ClaimPosition, attackerId: string | undefined, damage: number, now: number,
      breachDurationMs: number, antiRaidDurationMs: number): { claim?: Claim; breached: boolean; rejected: boolean } {
    const index = this.claims.findIndex(claim => samePosition(claim.center, position));
    if (index < 0 || !Number.isSafeInteger(damage) || damage <= 0) return { breached: false, rejected: true };
    const current = this.claims[index];
    if ((current.breachedUntil ?? 0) > now || (current.antiRaidUntil ?? 0) > now)
      return { claim: cloneClaim(current), breached: false, rejected: true };
    const hp = Math.max(0, (current.coreHp ?? REGION_CORE_MAX_HP) - damage);
    const breached = hp === 0;
    const next = this.all();
    next[index] = { ...next[index], coreHp: hp, lastRaidAt: now,
      ...(breached ? { breachedUntil: now + breachDurationMs, antiRaidUntil: now + breachDurationMs + antiRaidDurationMs } : {}) };
    this.commit(next);
    return { claim: cloneClaim(next[index]), breached, rejected: false };
  }

  public tickRaid(now: number, recoveryDelayMs: number): Array<{ kind: "breach_ended" | "core_recovered"; claim: Claim }> {
    const events: Array<{ kind: "breach_ended" | "core_recovered"; claim: Claim }> = [];
    const next = this.all();
    let changed = false;
    for (let i = 0; i < next.length; i++) {
      const claim = next[i];
      if ((claim.breachedUntil ?? 0) > 0 && claim.breachedUntil! <= now) {
        next[i] = { ...claim, breachedUntil: 0, coreHp: REGION_CORE_MAX_HP };
        events.push({ kind: "breach_ended", claim: cloneClaim(next[i]) }); changed = true; continue;
      }
      if ((claim.coreHp ?? REGION_CORE_MAX_HP) < REGION_CORE_MAX_HP && (claim.breachedUntil ?? 0) <= now &&
          (claim.lastRaidAt ?? now) + recoveryDelayMs <= now) {
        next[i] = { ...claim, coreHp: REGION_CORE_MAX_HP, lastRaidAt: 0 };
        events.push({ kind: "core_recovered", claim: cloneClaim(next[i]) }); changed = true;
      }
    }
    if (changed) this.commit(next);
    return events;
  }

  /** Explosion only: manual owner removal deliberately does not start a raid cooldown. */
  public destroyByExplosion(position: ClaimPosition, now: number, cooldownMs: number): boolean {
    const index = this.claims.findIndex(claim => samePosition(claim.center, position));
    if (index < 0 || !Number.isSafeInteger(now) || !Number.isSafeInteger(cooldownMs) || cooldownMs <= 0) return false;
    const claim = this.claims[index];
    this.commit(this.claims.filter((_, candidate) => candidate !== index), [
      ...this.cooldowns.filter(cooldown => cooldown.expiresAt > now),
      { center: { ...claim.center }, tier: claim.tier, expiresAt: now + cooldownMs },
    ]);
    return true;
  }

  public addMember(ownerId: string, position: ClaimPosition, memberId: string): boolean {
    if (!validIdentity(memberId) || memberId === ownerId) return false;
    const index = this.claims.findIndex(claim => samePosition(claim.center, position) && claim.ownerId === ownerId);
    if (index < 0 || this.claims[index].memberIds.includes(memberId)) return false;
    const next = this.all();
    next[index].memberIds.push(memberId);
    this.commit(next);
    return true;
  }

  public removeMember(ownerId: string, position: ClaimPosition, memberId: string): boolean {
    const index = this.claims.findIndex(claim => samePosition(claim.center, position) && claim.ownerId === ownerId);
    if (index < 0 || !this.claims[index].memberIds.includes(memberId)) return false;
    const next = this.all();
    next[index].memberIds = next[index].memberIds.filter(id => id !== memberId);
    this.commit(next);
    return true;
  }

  public remove(ownerId: string, position: ClaimPosition): boolean {
    const index = this.claims.findIndex(claim => samePosition(claim.center, position) && claim.ownerId === ownerId);
    if (index < 0) return false;
    this.commit(this.claims.filter((_, candidate) => candidate !== index));
    return true;
  }

  private commit(next: Claim[], cooldowns = this.cooldowns): void {
    mkdirSync(dirname(this.filePath), { recursive: true });
    const temporaryPath = `${this.filePath}.tmp`;
    writeFileSync(temporaryPath, JSON.stringify({ version: 3, claims: next, cooldowns }));
    renameSync(temporaryPath, this.filePath);
    this.claims = next;
    this.cooldowns = cooldowns;
  }
}
