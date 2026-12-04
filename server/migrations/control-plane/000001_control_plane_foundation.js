const CONTROL_PLANE_SCHEMA_VERSION = 1;

function quoteIdentifier(value) {
  if (!/^[a-z_][a-z0-9_]*$/.test(value)) throw new Error(`Invalid PostgreSQL role name: ${value}`);
  return `"${value}"`;
}

function quoteLiteral(value) {
  return `'${value.replaceAll("'", "''")}'`;
}

exports.up = pgm => {
  const applicationRole = process.env.CONTROL_PLANE_DB_USER ?? "voxalon_control_plane";
  const applicationPassword = process.env.CONTROL_PLANE_DB_PASSWORD;
  if (!applicationPassword || applicationPassword.length < 16) {
    throw new Error("CONTROL_PLANE_DB_PASSWORD must contain at least 16 characters");
  }

  const role = quoteIdentifier(applicationRole);
  const roleLiteral = quoteLiteral(applicationRole);
  const passwordLiteral = quoteLiteral(applicationPassword);
  pgm.sql(`
    DO $bootstrap$
    BEGIN
      IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = ${roleLiteral}) THEN
        EXECUTE format(
          'CREATE ROLE %I LOGIN PASSWORD %L NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT',
          ${roleLiteral},
          ${passwordLiteral}
        );
      ELSE
        EXECUTE format('ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT', ${roleLiteral});
      END IF;
    END
    $bootstrap$;

    DO $bootstrap$
    BEGIN
      IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'voxalon_analytics_reader') THEN
        CREATE ROLE voxalon_analytics_reader NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE;
      END IF;
    END
    $bootstrap$;
  `);

  for (const schema of ["identity", "registry", "sessions", "analytics", "commerce", "moderation"]) {
    pgm.createSchema(schema, { ifNotExists: true });
  }

  pgm.createTable({ schema: "operations", name: "schema_metadata" }, {
    component: { type: "text", primaryKey: true },
    version: { type: "integer", notNull: true, check: "version > 0" },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  }, { ifNotExists: true });
  pgm.sql(`
    INSERT INTO operations.schema_metadata(component, version)
    VALUES ('control-plane', ${CONTROL_PLANE_SCHEMA_VERSION})
    ON CONFLICT (component) DO UPDATE
      SET version = EXCLUDED.version,
          updated_at = current_timestamp;

    REVOKE ALL ON SCHEMA public FROM PUBLIC;
    REVOKE ALL ON SCHEMA operations, identity, registry, sessions, analytics, commerce, moderation FROM PUBLIC;
    GRANT USAGE ON SCHEMA operations, identity, registry, sessions, analytics, commerce, moderation TO ${role};
    GRANT SELECT ON operations.schema_metadata TO ${role};
    GRANT USAGE ON SCHEMA analytics TO voxalon_analytics_reader;

    ALTER DEFAULT PRIVILEGES IN SCHEMA identity, registry, sessions, analytics, commerce, moderation
      GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO ${role};
    ALTER DEFAULT PRIVILEGES IN SCHEMA identity, registry, sessions, analytics, commerce, moderation
      GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO ${role};
    ALTER DEFAULT PRIVILEGES IN SCHEMA analytics
      GRANT SELECT ON TABLES TO voxalon_analytics_reader;
  `);
};

exports.down = false;
