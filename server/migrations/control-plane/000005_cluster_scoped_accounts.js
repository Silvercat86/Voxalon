exports.up = pgm => {
  pgm.addColumns({ schema: "registry", name: "servers" }, {
    cluster_id: { type: "text", notNull: true, default: pgm.func("'default'") },
    session_api_url: { type: "text", notNull: true, default: pgm.func("''") },
  });
  pgm.sql("ALTER TABLE registry.servers ADD CONSTRAINT servers_cluster_id_format CHECK (cluster_id ~ '^[a-z0-9][a-z0-9-]{1,62}$')");
  pgm.createIndex({ schema: "registry", name: "servers" }, ["cluster_id", "status", "client_version"]);
  pgm.sql("UPDATE operations.schema_metadata SET version=5, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
