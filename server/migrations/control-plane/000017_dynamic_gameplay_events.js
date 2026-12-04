exports.up = pgm => {
  pgm.sql("ALTER TABLE analytics.gameplay_events DROP CONSTRAINT gameplay_events_type_allowed");
  pgm.sql("ALTER TABLE analytics.gameplay_events ADD CONSTRAINT gameplay_events_type_allowed CHECK (event_type ~ '^[a-z][a-z0-9_]{0,63}$')");
  pgm.sql("UPDATE operations.schema_metadata SET version=17, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
