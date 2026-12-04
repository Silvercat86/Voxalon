export type ServerLogLevel = "info" | "warn" | "error";

type LogSink = (line: string) => void;

/**
 * Structured operational logs. Credentials must never be passed through to the sink:
 * field names commonly used for secrets are redacted recursively before serialization.
 */
export class ServerOperationalLogger {
  public constructor(private readonly sink: LogSink = console.log) {}

  public info(event: string, fields: Record<string, unknown> = {}): void {
    this.write("info", event, fields);
  }

  public warn(event: string, fields: Record<string, unknown> = {}): void {
    this.write("warn", event, fields);
  }

  public error(event: string, error: unknown, fields: Record<string, unknown> = {}): void {
    const normalized = error instanceof Error
      ? { name: error.name, message: error.message }
      : { name: "UnknownError", message: String(error) };
    this.write("error", event, { ...fields, error: normalized });
  }

  private write(level: ServerLogLevel, event: string, fields: Record<string, unknown>): void {
    this.sink(JSON.stringify({ level, event, ...sanitizeFields(fields), at: Date.now() }));
  }
}

function sanitizeFields(fields: Record<string, unknown>): Record<string, unknown> {
  return Object.fromEntries(Object.entries(fields).map(([key, value]) => [key, sanitizeValue(key, value)]));
}

function sanitizeValue(key: string, value: unknown): unknown {
  if (/(token|secret|password|credential|authorization)/i.test(key)) return "[redacted]";
  if (Array.isArray(value)) return value.map(item => sanitizeValue("", item));
  if (value !== null && typeof value === "object") return sanitizeFields(value as Record<string, unknown>);
  return value;
}
