exports.up = pgm => {
  pgm.createTable({ schema: "registry", name: "modes" }, {
    mode_id: { type: "text", primaryKey: true },
    display_name: { type: "text", notNull: true },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql("ALTER TABLE registry.modes ADD CONSTRAINT modes_status_allowed CHECK (status IN ('active', 'disabled'))");

  pgm.createTable({ schema: "registry", name: "worlds" }, {
    world_id: { type: "uuid", primaryKey: true },
    package_sha256: { type: "char(64)", notNull: true },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql("ALTER TABLE registry.worlds ADD CONSTRAINT worlds_status_allowed CHECK (status IN ('active', 'disabled'))");

  pgm.createTable({ schema: "registry", name: "servers" }, {
    server_id: { type: "text", primaryKey: true },
    mode_id: { type: "text", notNull: true, references: '"registry"."modes"', onDelete: "RESTRICT" },
    world_id: { type: "uuid", notNull: true, references: '"registry"."worlds"', onDelete: "RESTRICT" },
    display_name: { type: "text", notNull: true },
    description: { type: "text", notNull: true, default: pgm.func("''") },
    websocket_url: { type: "text", notNull: true },
    protocol_version: { type: "integer", notNull: true, default: 1 },
    client_version: { type: "text", notNull: true },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql("ALTER TABLE registry.servers ADD CONSTRAINT servers_status_allowed CHECK (status IN ('active', 'disabled'))");
  pgm.createIndex({ schema: "registry", name: "servers" }, ["status", "client_version"]);

  pgm.createTable({ schema: "identity", name: "service_identities" }, {
    service_id: { type: "text", primaryKey: true },
    server_id: { type: "text", references: '"registry"."servers"', onDelete: "RESTRICT" },
    token_hash: { type: "char(64)", notNull: true, unique: true },
    role: { type: "text", notNull: true, default: pgm.func("'identity-service'") },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    revoked_at: { type: "timestamptz" },
  });
  pgm.sql("ALTER TABLE identity.service_identities ADD CONSTRAINT service_identities_role_allowed CHECK (role IN ('identity-service', 'game-server'))");
  pgm.sql("ALTER TABLE identity.service_identities ADD CONSTRAINT service_identities_status_allowed CHECK (status IN ('active', 'disabled'))");

  pgm.createTable({ schema: "operations", name: "registry_audit" }, {
    audit_id: { type: "uuid", primaryKey: true },
    actor: { type: "text", notNull: true }, action: { type: "text", notNull: true },
    object_type: { type: "text", notNull: true }, object_id: { type: "text", notNull: true },
    before_state: { type: "jsonb" }, after_state: { type: "jsonb" },
    occurred_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.createIndex({ schema: "operations", name: "registry_audit" }, ["object_type", "object_id", "occurred_at"]);
  pgm.sql("UPDATE operations.schema_metadata SET version=3, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
