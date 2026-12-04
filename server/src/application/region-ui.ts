import { Claim, claimRadius } from "../claim-store";
import { PrimitiveUiPack, ServerUiPrimitivePayload } from "./server-ui-service";

const rowCount = 6;
const regionWindowId = "server.regions";

function regionLine(claim: Claim): { ru: string; en: string } {
  const tierRu = claim.tier === "gold" ? "Золотой" : claim.tier === "diamond" ? "Алмазный" : "Незеритовый";
  const tierEn = claim.tier === "gold" ? "Gold" : claim.tier === "diamond" ? "Diamond" : "Netherite";
  const point = `${claim.center.x}, ${claim.center.y}, ${claim.center.z}`;
  const radius = claimRadius(claim.tier);
  return {
    ru: `${tierRu} · ${point} · радиус ${radius} · участников ${claim.memberIds.length}`,
    en: `${tierEn} · ${point} · radius ${radius} · members ${claim.memberIds.length}`,
  };
}

/** Fill an operator-defined primitive window with this player's current authoritative claims. */
export function regionUiPackForPlayer(pack: PrimitiveUiPack, playerId: string | undefined,
  claims: readonly Claim[]): PrimitiveUiPack {
  if (!pack.windows.some(window => window.id === regionWindowId)) return pack;
  const owned = playerId === undefined ? [] : claims.filter(claim => claim.ownerId === playerId)
    .sort((left, right) => left.center.x - right.center.x || left.center.z - right.center.z ||
      left.center.y - right.center.y);
  const countRu = `Ваших регионов: ${owned.length}${owned.length > rowCount ? ` · показано ${rowCount}` : ""}`;
  const countEn = `Your regions: ${owned.length}${owned.length > rowCount ? ` · showing ${rowCount}` : ""}`;
  const rows = owned.slice(0, rowCount).map(regionLine);
  if (owned.length === 0) rows.push({ ru: "У вас пока нет регионов.", en: "You have no regions yet." });
  const windows = pack.windows.map(window => {
    if (window.id !== regionWindowId) return window;
    const primitives = (window.primitives ?? []).map((element): ServerUiPrimitivePayload => {
      let text: { ru: string; en: string } | undefined;
      if (element.id === "regions.count") text = { ru: countRu, en: countEn };
      else if (/^regions\.row\.[0-5]$/.test(element.id))
        text = rows[Number(element.id.slice(-1))] ?? { ru: "", en: "" };
      return text === undefined ? element : { ...element, text: text.ru, textI18n: text };
    });
    return { ...window, primitives };
  });
  return { ...pack, windows };
}
