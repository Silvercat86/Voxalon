export function normalizeChatMessage(value: unknown, maximumLength = 256): string | undefined {
  if (typeof value !== "string") return undefined;
  const text = value.normalize("NFC").trim();
  if (text.length === 0 || text.length > maximumLength || /[\u0000-\u001f\u007f]/.test(text)) return undefined;
  return text;
}
export function isChatRateLimited(lastMessageAt: number, now: number, minimumIntervalMs = 350): boolean {
  return now - lastMessageAt < minimumIntervalMs;
}
