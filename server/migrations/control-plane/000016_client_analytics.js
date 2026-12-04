exports.up = pgm => {
  pgm.sql(`CREATE TABLE analytics.client_events (
    event_id uuid PRIMARY KEY,
    schema_version smallint NOT NULL DEFAULT 1,
    source text NOT NULL CHECK (source IN ('client','identity')),
    installation text NOT NULL CHECK (installation ~ '^[0-9a-f]{64}$'),
    launch_id uuid,
    attempt_id uuid,
    account_id uuid,
    server_id text,
    cluster_id text,
    event_name text NOT NULL,
    occurred_at timestamptz NOT NULL,
    received_at timestamptz NOT NULL,
    detail text,
    client_build text,
    platform text,
    device_type text,
    language text,
    ingested_at timestamptz NOT NULL DEFAULT current_timestamp
  )`);
  pgm.sql("CREATE INDEX client_events_occurred_idx ON analytics.client_events (occurred_at)");
  pgm.sql("CREATE INDEX client_events_attempt_idx ON analytics.client_events (installation,launch_id,attempt_id) WHERE attempt_id IS NOT NULL");
  pgm.sql("CREATE INDEX client_events_account_idx ON analytics.client_events (account_id,occurred_at) WHERE account_id IS NOT NULL");
  pgm.sql("UPDATE operations.schema_metadata SET version=16, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
