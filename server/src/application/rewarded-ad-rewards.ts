import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { isKnownItem, maximumStackForItem } from "../content-registry";

export interface RewardedAdCampaign {
  id: string;
  placementId: string;
  itemId: number;
  count: number;
  offerIntervalMs: number;
}

export interface RewardedAdOffer {
  offerId: string;
  placementId: string;
  itemId: number;
  count: number;
  issuedAt: number;
  redeemedAt?: number;
}

export type RewardedAdOffers = Record<string, RewardedAdOffer>;
const identifier = /^[a-z0-9][a-z0-9._-]{0,63}$/;
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function loadRewardedAdCampaigns(path: string): Map<string, RewardedAdCampaign> {
  const data = JSON.parse(readFileSync(path, "utf8")) as { version?: unknown; campaigns?: unknown };
  if (data.version !== 1 || !Array.isArray(data.campaigns) || data.campaigns.length > 32)
    throw new Error("Invalid rewarded-ad catalog: " + path);
  const campaigns = new Map<string, RewardedAdCampaign>();
  for (const raw of data.campaigns) {
    const value = raw as Partial<RewardedAdCampaign>;
    if (!value || typeof value.id !== "string" || !identifier.test(value.id) ||
        typeof value.placementId !== "string" || !identifier.test(value.placementId) ||
        !Number.isInteger(value.itemId) || !isKnownItem(value.itemId!) ||
        !Number.isInteger(value.count) || value.count! < 1 || value.count! > maximumStackForItem(value.itemId!) ||
        !Number.isSafeInteger(value.offerIntervalMs) || value.offerIntervalMs! < 60_000 ||
        value.offerIntervalMs! > 31 * 86_400_000 || campaigns.has(value.id))
      throw new Error("Invalid rewarded-ad campaign in " + path);
    campaigns.set(value.id, value as RewardedAdCampaign);
  }
  return campaigns;
}

export function normalizeRewardedAdOffers(value: unknown): RewardedAdOffers {
  if (value === undefined || value === null || typeof value !== "object" || Array.isArray(value)) return {};
  const result: RewardedAdOffers = {};
  for (const [campaignId, raw] of Object.entries(value)) {
    if (!identifier.test(campaignId) || !raw || typeof raw !== "object" || Array.isArray(raw)) continue;
    const offer = raw as Partial<RewardedAdOffer>;
    if (typeof offer.offerId !== "string" || !uuid.test(offer.offerId) ||
        typeof offer.placementId !== "string" || !identifier.test(offer.placementId) ||
        !Number.isInteger(offer.itemId) || !isKnownItem(offer.itemId!) ||
        !Number.isInteger(offer.count) || offer.count! < 1 || offer.count! > maximumStackForItem(offer.itemId!) ||
        !Number.isSafeInteger(offer.issuedAt) || offer.issuedAt! < 0 ||
        (offer.redeemedAt !== undefined && (!Number.isSafeInteger(offer.redeemedAt) ||
          offer.redeemedAt < offer.issuedAt!))) continue;
    result[campaignId] = { offerId: offer.offerId, placementId: offer.placementId,
      itemId: offer.itemId!, count: offer.count!, issuedAt: offer.issuedAt!,
      ...(offer.redeemedAt === undefined ? {} : { redeemedAt: offer.redeemedAt }) };
  }
  return result;
}

export function issueRewardedAdOffer(
  offers: RewardedAdOffers, campaign: RewardedAdCampaign, now: number,
): RewardedAdOffers {
  const previous = offers[campaign.id];
  if (previous && (previous.redeemedAt === undefined ||
      now - previous.issuedAt < campaign.offerIntervalMs)) return offers;
  return { ...offers, [campaign.id]: { offerId: randomUUID(), placementId: campaign.placementId,
    itemId: campaign.itemId, count: campaign.count, issuedAt: now } };
}

export function redeemRewardedAdOffer(
  offers: RewardedAdOffers, campaignId: string, offerId: string, now: number,
): RewardedAdOffers | undefined {
  const offer = offers[campaignId];
  if (!offer || offer.offerId !== offerId || offer.redeemedAt !== undefined) return undefined;
  return { ...offers, [campaignId]: { ...offer, redeemedAt: now } };
}

