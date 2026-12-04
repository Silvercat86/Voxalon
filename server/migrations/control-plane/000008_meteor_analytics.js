exports.up = pgm => {
  pgm.sql("ALTER TABLE analytics.gameplay_events DROP CONSTRAINT gameplay_events_type_allowed");
  pgm.sql(`ALTER TABLE analytics.gameplay_events ADD CONSTRAINT gameplay_events_type_allowed
    CHECK (event_type IN ('craft','block_break','block_place','death',
      'meteor_started','meteor_chest_looted','meteor_ended'))`);
  pgm.sql("UPDATE operations.schema_metadata SET version=8, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
