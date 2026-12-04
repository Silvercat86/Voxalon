export interface HeaderWriter {
  setHeader(name: string, value: string): unknown;
}

export function applyPublicCors(response: HeaderWriter): void {
  response.setHeader("Access-Control-Allow-Origin", "*");
  response.setHeader("Access-Control-Allow-Headers", "Authorization, Content-Type");
  response.setHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
}
