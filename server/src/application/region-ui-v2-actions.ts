import { ClaimStore } from "../claim-store";
import { KnownPlayer, RegionUiSessionState, playerActionToken, selectedOwnedRegion } from "./region-ui-v2";

export interface RegionUiActionResult {
  kind: "handled" | "rejected" | "unknown";
  openWindowId?: string;
  membershipChanged?: boolean;
}

const handled = (openWindowId?: string, membershipChanged = false): RegionUiActionResult =>
  ({ kind: "handled", openWindowId, membershipChanged });
const rejected = (): RegionUiActionResult => ({ kind: "rejected" });

/** Domain actions stay server-side; the client only reports validated generic controls. */
export function performRegionUiV2Action(state: RegionUiSessionState, ownerId: string | undefined,
  actionId: string, selection: string, store: ClaimStore,
  knownPlayers: readonly KnownPlayer[]): RegionUiActionResult {
  if (!actionId.startsWith("regions.")) return { kind: "unknown" };
  if (ownerId === undefined) return rejected();
  const owned = store.all().filter(claim => claim.ownerId === ownerId);
  const selected = selectedOwnedRegion(owned, ownerId, state);
  if (/^regions\.open\.[0-5]$/.test(actionId)) {
    if (!owned.some(claim => `${claim.center.x},${claim.center.y},${claim.center.z}` === selection)) return rejected();
    state.selectedRegionKey = selection;
    state.memberPage = 0;
    state.candidatePage = 0;
    state.query = "";
    state.pending = undefined;
    return handled("server.region.details");
  }
  if (actionId === "regions.list.previous" || actionId === "regions.list.next") {
    state.regionPage += actionId.endsWith("next") ? 1 : -1;
    state.regionPage = Math.max(0, Math.min(state.regionPage, Math.max(0, Math.ceil(owned.length / 6) - 1)));
    return handled();
  }
  if (selected === undefined) return rejected();
  if (actionId === "regions.members.previous" || actionId === "regions.members.next") {
    state.memberPage += actionId.endsWith("next") ? 1 : -1;
    state.memberPage = Math.max(0, Math.min(state.memberPage,
      Math.max(0, Math.ceil(selected.memberIds.length / 6) - 1)));
    return handled();
  }
  if (/^regions\.remove\.[0-5]$/.test(actionId)) {
    const memberId = selected.memberIds.find(value => playerActionToken(value) === selection);
    if (!memberId) return rejected();
    state.pending = { kind: "remove", playerId: memberId };
    return handled();
  }
  if (actionId === "regions.search") {
    state.query = selection;
    state.candidatePage = 0;
    return handled();
  }
  if (actionId === "regions.candidates.previous" || actionId === "regions.candidates.next") {
    const query = state.query.trim().toLocaleLowerCase();
    const count = knownPlayers.filter(player => player.playerId !== ownerId &&
      !selected.memberIds.includes(player.playerId) &&
      (query.length === 0 || player.nickname.toLocaleLowerCase().includes(query) ||
        player.playerId.toLocaleLowerCase().includes(query))).length;
    state.candidatePage += actionId.endsWith("next") ? 1 : -1;
    state.candidatePage = Math.max(0, Math.min(state.candidatePage, Math.max(0, Math.ceil(count / 6) - 1)));
    return handled();
  }
  if (/^regions\.select\.[0-5]$/.test(actionId)) {
    const candidate = knownPlayers.find(player => playerActionToken(player.playerId) === selection);
    if (!candidate || candidate.playerId === ownerId || selected.memberIds.includes(candidate.playerId)) return rejected();
    state.pending = { kind: "add", playerId: candidate.playerId };
    return handled();
  }
  if (actionId === "regions.cancel") {
    state.pending = undefined;
    return handled();
  }
  if (actionId === "regions.confirmRemove" && state.pending?.kind === "remove") {
    const playerId = state.pending.playerId;
    state.pending = undefined;
    return store.removeMember(ownerId, selected.center, playerId) ? handled(undefined, true) : rejected();
  }
  if (actionId === "regions.confirmAdd" && state.pending?.kind === "add") {
    const playerId = state.pending.playerId;
    state.pending = undefined;
    if (!knownPlayers.some(player => player.playerId === playerId)) return rejected();
    return store.addMember(ownerId, selected.center, playerId) ? handled(undefined, true) : rejected();
  }
  return rejected();
}
