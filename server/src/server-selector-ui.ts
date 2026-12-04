import { createHash } from "node:crypto";
import type { CentralRegisteredServer } from "./central-account-client";
import type { ServerUiPrimitivePayload, ServerUiWindowPayload } from "./application/server-ui-service";

type Text = { ru: string; en: string };
const t = (ru: string, en: string): Text => ({ ru, en });

function text(id: string, parentId: string, x: number, y: number, width: number, height: number,
  value: Text, fontSize: number, extra: Partial<ServerUiPrimitivePayload> = {}): ServerUiPrimitivePayload {
  return { id, parentId, kind: "text", x, y, width, height, text: value.ru, textI18n: value,
    fontSize, ...extra };
}

const modeName = (id: string): Text => {
  if (id === "survival") return t("Выживание", "Survival");
  if (id === "creative") return t("Творчество", "Creative");
  return t(id, id);
};

export function serverSelectorModes(servers: readonly CentralRegisteredServer[]): string[] {
  return [...new Set(servers.map(server => server.modeId).filter(Boolean))].sort().slice(0, 7);
}

/** Builds the complete startup server selector. The client only draws this window and dispatches its button IDs. */
export function buildServerSelectorWindow(servers: readonly CentralRegisteredServer[], recentServerId: string,
  selectedMode = ""): ServerUiWindowPayload {
  const modes = serverSelectorModes(servers);
  const options = ["all", ...modes];
  const shown = selectedMode ? servers.filter(server => server.modeId === selectedMode) : servers;
  const modeLabels = [t("Все", "All"), ...modes.map(modeName)];
  const modeGap = 8;
  const modeWidth = (1004 - modeGap * (options.length - 1)) / options.length;
  const primitives: ServerUiPrimitivePayload[] = [
    { id: "identity.servers.scroll", kind: "scroll", x: 48, y: 160, width: 1004, height: 440,
      text: "", fontSize: 0, spacing: 12, padding: 8, color: "#00000035" },
    { id: "identity.servers.refresh", kind: "button", x: 48, y: 624, width: 250, height: 64,
      text: "Обновить", textI18n: t("Обновить", "Refresh"), fontSize: 24,
      autoSize: true, minFontSize: 16, fontStyle: "bold", enabled: true, behavior: "server",
      actionId: "identity.refresh", selection: "refresh", asset: "button" },
    { id: "identity.servers.back", kind: "button", x: 752, y: 624, width: 300, height: 64,
      text: "На главный экран", textI18n: t("На главный экран", "Back to menu"), fontSize: 24,
      autoSize: true, minFontSize: 16, fontStyle: "bold", enabled: true, behavior: "server",
      actionId: "identity.back", selection: "main_menu", asset: "button" },
  ];

  for (const [index, option] of options.entries()) {
    const selected = option === (selectedMode || "all");
    primitives.push({ id: `identity.servers.mode.${index}`, kind: "button",
      x: 48 + index * (modeWidth + modeGap), y: 98, width: modeWidth, height: 48,
      text: modeLabels[index].ru, textI18n: modeLabels[index], fontSize: 18,
      autoSize: true, minFontSize: 14, enabled: !selected, behavior: "server",
      actionId: `identity.mode.${index}`, selection: option,
      asset: selected ? "button_pressed" : "button" });
  }

  if (shown.length === 0) primitives.push(text("identity.servers.empty", "identity.servers.scroll",
    20, 16, 930, 42, t("Серверов этого режима сейчас нет", "No servers in this mode"), 22));

  for (const [index, server] of shown.entries()) {
    const id = `identity.server.${index}`;
    const mode = server.modeId || server.worldId || "";
    const description = server.descriptionI18n ?? { ru: server.description, en: server.description };
    const details = mode
      ? t(`${description.ru} • ${mode}`, `${description.en} • ${mode}`)
      : t(description.ru, description.en);
    const online = Math.max(0, Math.floor(server.onlinePlayers ?? 0));
    const isRecent = server.id === recentServerId;
    primitives.push({ id: `${id}.button`, kind: "button", parentId: "identity.servers.scroll",
      x: 0, y: 0, width: 970, height: 104, text: "", fontSize: 12, enabled: true,
      behavior: "server", actionId: "identity.connect", selection: server.id, asset: "button" });
    primitives.push(text(`${id}.name`, `${id}.button`, 22, 12, 610, 38,
      server.nameI18n ?? { ru: server.name, en: server.name }, 28,
      { fontStyle: "bold", autoSize: true, minFontSize: 18 }));
    primitives.push(text(`${id}.details`, `${id}.button`, 22, 55, 650, 28, details, 18,
      { color: "#D5DCE8", autoSize: true, minFontSize: 14 }));
    primitives.push({ id: `${id}.online`, kind: "badge", parentId: `${id}.button`, x: 724, y: 27,
      width: isRecent ? 130 : 220, height: 48, text: `Игроков: ${online}`,
      textI18n: t(`Игроков: ${online}`, `Players: ${online}`), fontSize: 18,
      autoSize: true, minFontSize: 14, color: "#355B78" });
    if (isRecent) primitives.push({ id: `${id}.recent`, kind: "badge", parentId: `${id}.button`,
      x: 862, y: 27, width: 92, height: 48, text: "Недавний", textI18n: t("Недавний", "Recent"),
      fontSize: 14, autoSize: true, minFontSize: 12, color: "#7C5A1A" });
  }

  return {
    id: "identity.server_selector", template: "primitive_canvas", title: "Выбор сервера",
    titleI18n: t("Выбор сервера", "Select a server"), size: "normal", width: 1100, height: 720,
    summary: "", summaryI18n: t("", ""), items: [], primitives,
    titleStyle: { x: 50, y: 30, width: 1000, height: 56, fontSize: 38, fontStyle: "bold", align: "center" },
    closeStyle: { anchor: "top_right", pivot: "top_left", x: 20, y: 0,
      width: 100.8, height: 100.8, fontSize: 56, text: "?", hidden: true },
  };
}

export function serverSelectorRevision(window: ServerUiWindowPayload,
  servers: readonly CentralRegisteredServer[]): number {
  const value = createHash("sha256").update(JSON.stringify({ window, servers })).digest().readUInt32BE(0);
  return value || 1;
}
