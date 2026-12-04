import type { ServerUiBuiltInButtonPayload, ServerUiEntryPointPayload, ServerUiHudWidgetPayload, ServerUiPrimitivePayload, ServerUiStatePayload,
  ServerUiWindowPayload } from "./server-ui-service";

export interface ServerUiWindowDelta {
  id: string;
  primitives: ServerUiPrimitivePayload[];
  modalPrimitives: ServerUiPrimitivePayload[];
}

export interface ServerUiDelta {
  baseRevision: number;
  uiRevision: number;
  coins: number;
  openWindowId?: string;
  windows: ServerUiWindowPayload[];
  removedWindowIds: string[];
  windowPatches: ServerUiWindowDelta[];
  entryPoints: ServerUiEntryPointPayload[];
  builtInButtons?: ServerUiBuiltInButtonPayload[];
  removedEntryPointIds: string[];
  hudWidgets: ServerUiHudWidgetPayload[];
  removedHudWidgetIds: string[];
}

const same = (left: unknown, right: unknown): boolean =>
  left === right || JSON.stringify(left) === JSON.stringify(right);

function changedPrimitives(previous: readonly ServerUiPrimitivePayload[] | undefined,
  next: readonly ServerUiPrimitivePayload[] | undefined): ServerUiPrimitivePayload[] | undefined {
  const before = previous ?? [], after = next ?? [];
  if (before.length !== after.length || before.some((value, index) => value.id !== after[index].id))
    return undefined;
  return after.filter((value, index) => !same(before[index], value));
}

function primitiveDelta(previous: ServerUiWindowPayload, next: ServerUiWindowPayload): ServerUiWindowDelta | undefined {
  const { primitives: previousPrimitives, modalPrimitives: previousModal, ...previousFrame } = previous;
  const { primitives: nextPrimitives, modalPrimitives: nextModal, ...nextFrame } = next;
  if (!same(previousFrame, nextFrame)) return undefined;
  const primitives = changedPrimitives(previousPrimitives, nextPrimitives);
  const modalPrimitives = changedPrimitives(previousModal, nextModal);
  return primitives === undefined || modalPrimitives === undefined ? undefined
    : { id: next.id, primitives, modalPrimitives };
}

export function diffServerUi(previous: ServerUiStatePayload, next: ServerUiStatePayload): ServerUiDelta {
  const oldWindows = new Map(previous.windows.map(window => [window.id, window]));
  const newWindows = new Set(next.windows.map(window => window.id));
  const windows: ServerUiWindowPayload[] = [];
  const windowPatches: ServerUiWindowDelta[] = [];
  for (const window of next.windows) {
    const old = oldWindows.get(window.id);
    if (old !== undefined && same(old, window)) continue;
    const delta = old === undefined ? undefined : primitiveDelta(old, window);
    if (delta === undefined) windows.push(window);
    else windowPatches.push(delta);
  }
  const oldEntries = new Map(previous.entryPoints.map(entry => [entry.id, entry]));
  const newEntries = new Set(next.entryPoints.map(entry => entry.id));
  const oldWidgets = new Map((previous.hudWidgets ?? []).map(widget => [widget.id, widget]));
  const newWidgets = new Set((next.hudWidgets ?? []).map(widget => widget.id));
  return {
    baseRevision: previous.uiRevision,
    uiRevision: next.uiRevision,
    coins: next.coins,
    ...(next.openWindowId ? { openWindowId: next.openWindowId } : {}),
    windows,
    removedWindowIds: previous.windows.filter(window => !newWindows.has(window.id)).map(window => window.id),
    windowPatches,
    entryPoints: next.entryPoints.filter(entry => !same(oldEntries.get(entry.id), entry)),
    ...(same(previous.builtInButtons, next.builtInButtons) ? {} : { builtInButtons: next.builtInButtons }),
    removedEntryPointIds: previous.entryPoints.filter(entry => !newEntries.has(entry.id)).map(entry => entry.id),
    hudWidgets: (next.hudWidgets ?? []).filter(widget => !same(oldWidgets.get(widget.id), widget)),
    removedHudWidgetIds: (previous.hudWidgets ?? []).filter(widget => !newWidgets.has(widget.id)).map(widget => widget.id),
  };
}
