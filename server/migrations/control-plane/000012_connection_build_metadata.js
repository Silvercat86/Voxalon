exports.up = pgm => {
  pgm.addColumn({ schema: "sessions", name: "connection_segments" }, {
    metadata: { type: "jsonb", notNull: true, default: pgm.func("'{}'::jsonb") },
  });
  pgm.sql("UPDATE operations.schema_metadata SET version=12, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
