exports.up = pgm => {
  pgm.createTable({ schema: "sessions", name: "play_sessions" }, {
    play_session_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    mode_id: { type: "text", notNull: true, references: '"registry"."modes"', onDelete: "RESTRICT" },
    first_server_id: { type: "text", notNull: true, references: '"registry"."servers"', onDelete: "RESTRICT" },
    started_at: { type: "timestamptz", notNull: true },
    last_seen_at: { type: "timestamptz", notNull: true },
    ended_at: { type: "timestamptz" },
    end_reason: { type: "text" },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.createIndex({ schema: "sessions", name: "play_sessions" }, ["account_id", "mode_id", "last_seen_at"]);
  pgm.createIndex({ schema: "sessions", name: "play_sessions" }, ["ended_at", "last_seen_at"]);

  pgm.createTable({ schema: "sessions", name: "connection_segments" }, {
    connection_id: { type: "uuid", primaryKey: true },
    play_session_id: { type: "uuid", notNull: true, references: '"sessions"."play_sessions"', onDelete: "RESTRICT" },
    server_id: { type: "text", notNull: true, references: '"registry"."servers"', onDelete: "RESTRICT" },
    connected_at: { type: "timestamptz", notNull: true },
    last_heartbeat_at: { type: "timestamptz", notNull: true },
    disconnected_at: { type: "timestamptz" },
    end_reason: { type: "text" },
  });
  pgm.createIndex({ schema: "sessions", name: "connection_segments" }, ["play_session_id", "connected_at"]);

  pgm.createTable({ schema: "analytics", name: "ingested_events" }, {
    event_id: { type: "uuid", primaryKey: true },
    service_id: { type: "text", notNull: true, references: '"identity"."service_identities"', onDelete: "RESTRICT" },
    received_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.createTable({ schema: "analytics", name: "gameplay_events" }, {
    event_id: { type: "uuid", primaryKey: true, references: '"analytics"."ingested_events"', onDelete: "RESTRICT" },
    play_session_id: { type: "uuid", references: '"sessions"."play_sessions"', onDelete: "RESTRICT" },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    server_id: { type: "text", notNull: true, references: '"registry"."servers"', onDelete: "RESTRICT" },
    mode_id: { type: "text", notNull: true, references: '"registry"."modes"', onDelete: "RESTRICT" },
    event_type: { type: "text", notNull: true },
    occurred_at: { type: "timestamptz", notNull: true },
    payload: { type: "jsonb", notNull: true, default: pgm.func("'{}'::jsonb") },
  });
  pgm.createIndex({ schema: "analytics", name: "gameplay_events" }, ["mode_id", "occurred_at"]);
  pgm.createIndex({ schema: "analytics", name: "gameplay_events" }, ["account_id", "occurred_at"]);
  pgm.sql("ALTER TABLE analytics.gameplay_events ADD CONSTRAINT gameplay_events_type_allowed CHECK (event_type IN ('craft','block_break','block_place','death'))");
  pgm.sql("UPDATE operations.schema_metadata SET version=4, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
