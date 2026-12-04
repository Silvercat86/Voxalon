function quoteIdentifier(value) {
  if (!/^[a-z_][a-z0-9_]*$/.test(value)) throw new Error(`Invalid PostgreSQL role name: ${value}`);
  return `"${value}"`;
}

// C6 deliberately versions only the cluster-account projection. Character state,
// world state, mode coins, claims and containers remain owned by game servers.
exports.up = pgm => {
  const applicationRole = quoteIdentifier(process.env.CONTROL_PLANE_DB_USER ?? "voxalon_control_plane");
  pgm.createTable({ schema: "commerce", name: "account_state_versions" }, {
    account_id: { type: "uuid", primaryKey: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    revision: { type: "bigint", notNull: true, default: 0 },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql(`
    ALTER TABLE commerce.account_state_versions
      ADD CONSTRAINT account_state_versions_revision_positive CHECK (revision >= 0);
    INSERT INTO commerce.account_state_versions(account_id, revision)
      SELECT a.account_id,
        CASE WHEN EXISTS (SELECT 1 FROM commerce.wallet_balances b WHERE b.account_id=a.account_id)
               OR EXISTS (SELECT 1 FROM commerce.entitlements e WHERE e.account_id=a.account_id)
             THEN 1 ELSE 0 END
        FROM identity.accounts AS a
      ON CONFLICT (account_id) DO NOTHING;
    GRANT SELECT, INSERT, UPDATE ON commerce.account_state_versions TO ${applicationRole};
    UPDATE operations.schema_metadata SET version=7, updated_at=current_timestamp WHERE component='control-plane';
  `);
};

exports.down = false;
