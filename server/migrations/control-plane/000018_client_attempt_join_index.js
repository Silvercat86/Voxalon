exports.up = pgm => {
  pgm.sql(`CREATE INDEX connection_segments_attempt_idx
    ON sessions.connection_segments ((metadata->>'attempt_id'), (metadata->>'launch_id'), (metadata->>'installation'), server_id)
    WHERE metadata ? 'attempt_id'`);
  pgm.sql("UPDATE operations.schema_metadata SET version=18, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
