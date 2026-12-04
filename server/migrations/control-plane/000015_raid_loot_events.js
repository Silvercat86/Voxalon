exports.up = pgm => {
  pgm.sql("ALTER TABLE analytics.gameplay_events DROP CONSTRAINT gameplay_events_type_allowed");
  pgm.sql("ALTER TABLE analytics.gameplay_events ADD CONSTRAINT gameplay_events_type_allowed CHECK (event_type IN ('craft','block_break','block_place','death','meteor_started','meteor_chest_looted','meteor_ended','meteor_exposed','meteor_arrived','meteor_chest_opened','meteor_loot_taken','resource_mined','resource_sold','item_bought','region_core_bought','region_created','raid_started','region_core_damaged','region_breached','breach_ended','breached_container_opened','raid_loot_taken','pvp_kill','player_encountered','pvp_engaged','meteor_shard_taken','meteor_shard_dropped','meteor_shard_picked_up','meteor_shard_sold'))");
  pgm.sql("UPDATE operations.schema_metadata SET version=15, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
