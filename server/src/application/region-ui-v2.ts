import { Claim, claimRadius } from "../claim-store";
import { createHash } from "node:crypto";
import { PrimitiveUiPack, ServerUiPrimitivePayload, ServerUiWindowPayload } from "./server-ui-service";

export interface RegionUiSessionState {
  selectedRegionKey?: string;
  regionPage: number;
  memberPage: number;
  candidatePage: number;
  query: string;
  pending?: { kind: "add" | "remove"; playerId: string };
}

export interface KnownPlayer { playerId: string; nickname: string; }

const pageSize = 6;
export const playerActionToken = (playerId: string): string =>
  createHash("sha256").update(playerId).digest("hex").slice(0, 32);
const regionKey = (claim: Claim): string =>
  `${claim.center.x},${claim.center.y},${claim.center.z}`;
const localized = (ru: string, en: string) => ({ ru, en });
const panel = (id: string, x: number, y: number, width: number, height: number,
  color = "#202934EE"): ServerUiPrimitivePayload =>
  ({ id, kind: "panel", x, y, width, height, text: "", color, fontSize: 0 });
const label = (id: string, ru: string, en: string, x: number, y: number,
  width: number, height = 45, fontSize = 25): ServerUiPrimitivePayload =>
  ({ id, kind: "text", x, y, width, height, text: ru, textI18n: localized(ru, en),
    color: "#FFFFFFFF", fontSize, align: "left" });
const button = (id: string, ru: string, en: string, x: number, y: number,
  width: number, height: number, actionId: string, selection = "", enabled = true): ServerUiPrimitivePayload =>
  ({ id, kind: "button", x, y, width, height, text: ru, textI18n: localized(ru, en),
    fontSize: 24, enabled, behavior: "server", actionId, selection });
const navigation = (id: string, ru: string, en: string, x: number, y: number,
  targetWindowId: string): ServerUiPrimitivePayload =>
  ({ id, kind: "button", x, y, width: 245, height: 60, text: ru,
    textI18n: localized(ru, en), fontSize: 23, enabled: true, behavior: "navigate", targetWindowId });
const pageControls = (prefix: string, page: number, total: number): ServerUiPrimitivePayload[] => [
  button(`${prefix}.previous`, "←", "←", 595, 590, 100, 55, `${prefix}.previous`, "", page > 0),
  label(`${prefix}.page`, `${page + 1} / ${Math.max(1, Math.ceil(total / pageSize))}`,
    `${page + 1} / ${Math.max(1, Math.ceil(total / pageSize))}`, 715, 595, 125, 45, 22),
  button(`${prefix}.next`, "→", "→", 875, 590, 100, 55, `${prefix}.next`, "",
    (page + 1) * pageSize < total),
];

function window(id: string, titleRu: string, titleEn: string,
  primitives: ServerUiPrimitivePayload[], modalPrimitives: ServerUiPrimitivePayload[] = []): ServerUiWindowPayload {
  return { id, template: "primitive_canvas", title: titleRu,
    titleI18n: localized(titleRu, titleEn), size: "normal", summary: "", items: [],
    primitives, modalPrimitives };
}

function modal(state: RegionUiSessionState, kind: "add" | "remove",
  players: readonly KnownPlayer[]): ServerUiPrimitivePayload[] {
  if (state.pending?.kind !== kind) return [];
  const remove = kind === "remove";
  const name = players.find(player => player.playerId === state.pending?.playerId)?.nickname ??
    state.pending.playerId;
  return [
    panel("modal.panel", 270, 245, 700, 270, "#2C3440FF"),
    label("modal.question", remove ? `Удалить ${name} из региона?` : `Добавить ${name} в регион?`,
      remove ? `Remove ${name} from the region?` : `Add ${name} to the region?`, 310, 285, 620, 75, 29),
    button("modal.cancel", "Отмена", "Cancel", 315, 410, 260, 65, "regions.cancel"),
    button("modal.confirm", "Подтвердить", "Confirm", 665, 410, 260, 65,
      remove ? "regions.confirmRemove" : "regions.confirmAdd"),
  ];
}

export function selectedOwnedRegion(claims: readonly Claim[], playerId: string | undefined,
  state: RegionUiSessionState): Claim | undefined {
  return claims.find(claim => claim.ownerId === playerId && regionKey(claim) === state.selectedRegionKey);
}

export function regionUiV2PackForPlayer(base: PrimitiveUiPack, playerId: string | undefined,
  claims: readonly Claim[], players: readonly KnownPlayer[], state: RegionUiSessionState): PrimitiveUiPack {
  const owned = claims.filter(claim => claim.ownerId === playerId)
    .sort((a, b) => a.center.x - b.center.x || a.center.z - b.center.z || a.center.y - b.center.y);
  const regionPage = Math.min(state.regionPage, Math.max(0, Math.ceil(owned.length / pageSize) - 1));
  const list: ServerUiPrimitivePayload[] = [panel("list.panel", 35, 100, 1170, 565),
    label("list.count", `Ваших регионов: ${owned.length}`, `Your regions: ${owned.length}`, 65, 125, 1080, 55, 30)];
  for (const [index, claim] of owned.slice(regionPage * pageSize, (regionPage + 1) * pageSize).entries()) {
    const coords = `${claim.center.x}, ${claim.center.y}, ${claim.center.z}`;
    list.push(button(`list.region.${index}`, `${coords} · ${claim.tier} · радиус ${claimRadius(claim.tier)}`,
      `${coords} · ${claim.tier} · radius ${claimRadius(claim.tier)}`, 65, 190 + index * 64,
      1080, 56, `regions.open.${index}`, regionKey(claim)));
  }
  if (owned.length === 0) list.push(label("list.empty", "У вас пока нет регионов.",
    "You have no regions yet.", 65, 195, 1080));
  list.push(...pageControls("regions.list", regionPage, owned.length));

  const selected = selectedOwnedRegion(claims, playerId, state);
  const members = selected?.memberIds ?? [];
  const memberPage = Math.min(state.memberPage, Math.max(0, Math.ceil(members.length / pageSize) - 1));
  const details: ServerUiPrimitivePayload[] = [panel("details.panel", 35, 100, 1170, 565),
    label("details.coords", selected ? `Центр: ${regionKey(selected)} · ${selected.tier}` : "Регион больше недоступен",
      selected ? `Center: ${regionKey(selected)} · ${selected.tier}` : "Region is no longer available", 65, 125, 1080, 48, 28),
    label("details.members", `Участники: ${members.length}`, `Members: ${members.length}`, 65, 177, 1080),
    navigation("details.back", "← Мои регионы", "← My regions", 65, 590, "server.regions")];
  if (selected) {
    details.push(navigation("details.add", "+ Добавить", "+ Add player", 320, 590, "server.region.add"));
    for (const [index, memberId] of members.slice(memberPage * pageSize, (memberPage + 1) * pageSize).entries()) {
      const name = players.find(player => player.playerId === memberId)?.nickname ?? memberId;
      details.push(button(`details.member.${index}`, name, name, 65, 235 + index * 57,
        965, 51, `regions.memberRow.${index}`, "", false));
      details.push(button(`details.remove.${index}`, "×", "×", 1045, 235 + index * 57,
        100, 51, `regions.remove.${index}`, playerActionToken(memberId)));
    }
    if (members.length === 0) details.push(label("details.empty", "Список участников пуст.",
      "No members yet.", 65, 245, 900));
    details.push(...pageControls("regions.members", memberPage, members.length));
  }

  const query = state.query.trim().toLocaleLowerCase();
  const candidates = selected ? players.filter(player => player.playerId !== playerId &&
    !members.includes(player.playerId) &&
    (query.length === 0 || player.nickname.toLocaleLowerCase().includes(query) ||
      player.playerId.toLocaleLowerCase().includes(query)))
    .sort((a, b) => a.nickname.localeCompare(b.nickname)) : [];
  const candidatePage = Math.min(state.candidatePage, Math.max(0, Math.ceil(candidates.length / pageSize) - 1));
  const add: ServerUiPrimitivePayload[] = [panel("add.panel", 35, 100, 1170, 565),
    label("add.count", selected ? `Найдено игроков: ${candidates.length}` : "Регион больше недоступен",
      selected ? `Players found: ${candidates.length}` : "Region is no longer available",
      65, 115, 1080, 42, 27),
    { id: "add.search", kind: "input", x: 65, y: 165, width: 1080, height: 58,
      text: "Поиск по имени", textI18n: localized("Поиск по имени", "Search by name"),
      fontSize: 25, maxLength: 80, changeActionId: "regions.search" },
    navigation("add.back", "← К региону", "← Region", 65, 590, "server.region.details")];
  for (const [index, player] of candidates.slice(candidatePage * pageSize, (candidatePage + 1) * pageSize).entries()) {
    add.push(button(`add.player.${index}`, player.nickname, player.nickname, 65, 238 + index * 55,
      965, 49, `regions.candidateRow.${index}`, "", false));
    add.push(button(`add.select.${index}`, "+", "+", 1045, 238 + index * 55,
      100, 49, `regions.select.${index}`, playerActionToken(player.playerId)));
  }
  if (selected && candidates.length === 0) add.push(label("add.empty", "Игроки не найдены.",
    "No players found.", 65, 260, 900));
  add.push(...pageControls("regions.candidates", candidatePage, candidates.length));

  return { ...base, windows: [...base.windows.filter(value =>
    !["server.regions", "server.region.details", "server.region.add"].includes(value.id)),
    window("server.regions", "Мои регионы", "My regions", list),
    window("server.region.details", "Настройки региона", "Region settings", details,
      selected ? modal(state, "remove", players) : []),
    window("server.region.add", "Добавить участника", "Add member", add,
      selected ? modal(state, "add", players) : [])] };
}
