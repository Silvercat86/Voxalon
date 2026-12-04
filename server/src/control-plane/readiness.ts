export const CONTROL_PLANE_SCHEMA_VERSION = 18;

export type DatabaseReadinessReason =
  | "ready"
  | "database_unavailable"
  | "schema_missing"
  | "schema_outdated";

export interface DatabaseReadiness {
  ready: boolean;
  reason: DatabaseReadinessReason;
  expectedMigrationVersion: number;
  migrationVersion?: number;
}

export interface QueryResultLike<Row> {
  rows: Row[];
}

export interface DatabaseQuery {
  query<Row>(text: string, values?: readonly unknown[]): Promise<QueryResultLike<Row>>;
}

interface SchemaVersionRow {
  version: number | string;
}

export async function checkDatabaseReadiness(
  database: DatabaseQuery,
  expectedMigrationVersion = CONTROL_PLANE_SCHEMA_VERSION,
): Promise<DatabaseReadiness> {
  try {
    const result = await database.query<SchemaVersionRow>(
      `SELECT version
         FROM operations.schema_metadata
        WHERE component = $1`,
      ["control-plane"],
    );
    if (result.rows.length !== 1) {
      return { ready: false, reason: "schema_missing", expectedMigrationVersion };
    }

    const migrationVersion = Number(result.rows[0].version);
    if (!Number.isSafeInteger(migrationVersion) || migrationVersion !== expectedMigrationVersion) {
      return {
        ready: false,
        reason: "schema_outdated",
        expectedMigrationVersion,
        ...(Number.isSafeInteger(migrationVersion) ? { migrationVersion } : {}),
      };
    }

    return { ready: true, reason: "ready", expectedMigrationVersion, migrationVersion };
  } catch (error) {
    const code = typeof error === "object" && error !== null && "code" in error
      ? String((error as { code?: unknown }).code ?? "")
      : "";
    if (code === "42P01" || code === "3F000") {
      return { ready: false, reason: "schema_missing", expectedMigrationVersion };
    }
    return { ready: false, reason: "database_unavailable", expectedMigrationVersion };
  }
}
