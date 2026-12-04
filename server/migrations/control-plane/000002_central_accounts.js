exports.up = pgm => {
  pgm.createTable({ schema: "identity", name: "accounts" }, {
    account_id: { type: "uuid", primaryKey: true },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql("ALTER TABLE identity.accounts ADD CONSTRAINT accounts_status_allowed CHECK (status IN ('active', 'disabled'))");
  pgm.createTable({ schema: "identity", name: "identities" }, {
    identity_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    provider: { type: "text", notNull: true }, provider_subject: { type: "text", notNull: true },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.addConstraint({ schema: "identity", name: "identities" }, "identities_provider_subject_unique", { unique: ["provider", "provider_subject"] });
  pgm.createTable({ schema: "identity", name: "refresh_credentials" }, {
    credential_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    token_hash: { type: "char(64)", notNull: true, unique: true }, expires_at: { type: "timestamptz", notNull: true }, last_used_at: { type: "timestamptz" },
    revoked_at: { type: "timestamptz" }, revocation_reason: { type: "text" }, replaced_by: { type: "char(64)" },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.createIndex({ schema: "identity", name: "refresh_credentials" }, ["account_id", "expires_at"]);
  pgm.sql("UPDATE operations.schema_metadata SET version=2, updated_at=current_timestamp WHERE component='control-plane'");
};
exports.down = false;
