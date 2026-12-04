function quoteIdentifier(value) {
  if (!/^[a-z_][a-z0-9_]*$/.test(value)) throw new Error(`Invalid PostgreSQL role name: ${value}`);
  return `"${value}"`;
}

exports.up = pgm => {
  const applicationRole = quoteIdentifier(process.env.CONTROL_PLANE_DB_USER ?? "voxalon_control_plane");
  pgm.createTable({ schema: "commerce", name: "products" }, {
    product_id: { type: "text", primaryKey: true },
    display_name: { type: "text", notNull: true },
    description: { type: "text", notNull: true, default: pgm.func("''") },
    product_type: { type: "text", notNull: true },
    currency_code: { type: "text" },
    currency_amount: { type: "bigint" },
    entitlement_code: { type: "text" },
    scope_type: { type: "text", notNull: true, default: pgm.func("'cluster'") },
    scope_id: { type: "text" },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql(`
    ALTER TABLE commerce.products
      ADD CONSTRAINT products_id_format CHECK (product_id ~ '^[a-z0-9][a-z0-9_.-]{1,63}$'),
      ADD CONSTRAINT products_type_allowed CHECK (product_type IN ('currency', 'entitlement')),
      ADD CONSTRAINT products_scope_allowed CHECK (scope_type IN ('cluster', 'mode', 'world')),
      ADD CONSTRAINT products_status_allowed CHECK (status IN ('active', 'disabled')),
      ADD CONSTRAINT products_scope_valid CHECK (
        (scope_type='cluster' AND scope_id IS NULL) OR
        (scope_type IN ('mode','world') AND scope_id IS NOT NULL AND length(scope_id)>0)
      ),
      ADD CONSTRAINT products_grant_valid CHECK (
        (product_type='currency' AND currency_code ~ '^[A-Z][A-Z0-9_]{1,15}$' AND currency_amount>0 AND entitlement_code IS NULL) OR
        (product_type='entitlement' AND entitlement_code ~ '^[a-z0-9][a-z0-9_.-]{1,63}$' AND currency_code IS NULL AND currency_amount IS NULL)
      );
  `);

  pgm.createTable({ schema: "commerce", name: "provider_products" }, {
    provider: { type: "text", notNull: true },
    provider_product_id: { type: "text", notNull: true },
    product_id: { type: "text", notNull: true, references: '"commerce"."products"', onDelete: "RESTRICT" },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.addConstraint({ schema: "commerce", name: "provider_products" }, "provider_products_pk", { primaryKey: ["provider", "provider_product_id"] });
  pgm.sql("ALTER TABLE commerce.provider_products ADD CONSTRAINT provider_products_status_allowed CHECK (status IN ('active','disabled'))");

  pgm.createTable({ schema: "commerce", name: "purchase_intents" }, {
    intent_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    provider: { type: "text", notNull: true },
    provider_product_id: { type: "text", notNull: true },
    product_id: { type: "text", notNull: true, references: '"commerce"."products"', onDelete: "RESTRICT" },
    product_type: { type: "text", notNull: true },
    currency_code: { type: "text" },
    currency_amount: { type: "bigint" },
    entitlement_code: { type: "text" },
    scope_type: { type: "text", notNull: true },
    scope_id: { type: "text" },
    payload_hash: { type: "char(64)", notNull: true, unique: true },
    expires_at: { type: "timestamptz", notNull: true },
    consumed_by_purchase_id: { type: "uuid" },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.addConstraint({ schema: "commerce", name: "purchase_intents" }, "purchase_intents_provider_product_fk", {
    foreignKeys: { columns: ["provider", "provider_product_id"], references: '"commerce"."provider_products"(provider, provider_product_id)', onDelete: "RESTRICT" },
  });
  pgm.sql(`ALTER TABLE commerce.purchase_intents
    ADD CONSTRAINT purchase_intents_type_allowed CHECK (product_type IN ('currency','entitlement')),
    ADD CONSTRAINT purchase_intents_scope_allowed CHECK (scope_type IN ('cluster','mode','world')),
    ADD CONSTRAINT purchase_intents_grant_snapshot_valid CHECK (
      (product_type='currency' AND currency_code IS NOT NULL AND currency_amount>0 AND entitlement_code IS NULL) OR
      (product_type='entitlement' AND entitlement_code IS NOT NULL AND currency_code IS NULL AND currency_amount IS NULL)
    )`);
  pgm.createIndex({ schema: "commerce", name: "purchase_intents" }, ["account_id", "expires_at"]);

  pgm.createTable({ schema: "commerce", name: "purchases" }, {
    purchase_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    product_id: { type: "text", notNull: true, references: '"commerce"."products"', onDelete: "RESTRICT" },
    provider: { type: "text", notNull: true },
    provider_transaction_id: { type: "text", notNull: true },
    provider_product_id: { type: "text", notNull: true },
    provider_evidence_hash: { type: "char(64)", notNull: true },
    product_type: { type: "text", notNull: true },
    currency_code: { type: "text" },
    currency_amount: { type: "bigint" },
    entitlement_code: { type: "text" },
    scope_type: { type: "text", notNull: true },
    scope_id: { type: "text" },
    status: { type: "text", notNull: true },
    purchased_at: { type: "timestamptz", notNull: true },
    granted_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    reversed_at: { type: "timestamptz" },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.addConstraint({ schema: "commerce", name: "purchases" }, "purchases_provider_transaction_unique", { unique: ["provider", "provider_transaction_id"] });
  pgm.sql(`ALTER TABLE commerce.purchases
    ADD CONSTRAINT purchases_status_allowed CHECK (status IN ('granted','refunded','chargeback')),
    ADD CONSTRAINT purchases_type_allowed CHECK (product_type IN ('currency','entitlement')),
    ADD CONSTRAINT purchases_scope_allowed CHECK (scope_type IN ('cluster','mode','world')),
    ADD CONSTRAINT purchases_grant_snapshot_valid CHECK (
      (product_type='currency' AND currency_code IS NOT NULL AND currency_amount>0 AND entitlement_code IS NULL) OR
      (product_type='entitlement' AND entitlement_code IS NOT NULL AND currency_code IS NULL AND currency_amount IS NULL)
    )`);
  pgm.addConstraint({ schema: "commerce", name: "purchase_intents" }, "purchase_intents_consumed_purchase_fk", {
    foreignKeys: { columns: "consumed_by_purchase_id", references: '"commerce"."purchases"(purchase_id)', onDelete: "RESTRICT" },
  });
  pgm.createIndex({ schema: "commerce", name: "purchases" }, ["account_id", "created_at"]);

  pgm.createTable({ schema: "commerce", name: "wallet_ledger" }, {
    entry_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    currency_code: { type: "text", notNull: true },
    delta: { type: "bigint", notNull: true },
    reason: { type: "text", notNull: true },
    purchase_id: { type: "uuid", notNull: true, references: '"commerce"."purchases"', onDelete: "RESTRICT" },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.addConstraint({ schema: "commerce", name: "wallet_ledger" }, "wallet_ledger_purchase_reason_unique", { unique: ["purchase_id", "reason"] });
  pgm.sql(`ALTER TABLE commerce.wallet_ledger
    ADD CONSTRAINT wallet_ledger_delta_nonzero CHECK (delta<>0),
    ADD CONSTRAINT wallet_ledger_reason_allowed CHECK (reason IN ('purchase_grant','refund','chargeback'))`);
  pgm.createIndex({ schema: "commerce", name: "wallet_ledger" }, ["account_id", "currency_code", "created_at"]);

  pgm.createTable({ schema: "commerce", name: "wallet_balances" }, {
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    currency_code: { type: "text", notNull: true },
    balance: { type: "bigint", notNull: true, default: 0 },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.addConstraint({ schema: "commerce", name: "wallet_balances" }, "wallet_balances_pk", { primaryKey: ["account_id", "currency_code"] });

  pgm.createTable({ schema: "commerce", name: "entitlements" }, {
    entitlement_id: { type: "uuid", primaryKey: true },
    account_id: { type: "uuid", notNull: true, references: '"identity"."accounts"', onDelete: "RESTRICT" },
    entitlement_code: { type: "text", notNull: true },
    scope_type: { type: "text", notNull: true },
    scope_id: { type: "text" },
    source_purchase_id: { type: "uuid", notNull: true, unique: true, references: '"commerce"."purchases"', onDelete: "RESTRICT" },
    status: { type: "text", notNull: true, default: pgm.func("'active'") },
    granted_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    revoked_at: { type: "timestamptz" },
  });
  pgm.sql(`ALTER TABLE commerce.entitlements
    ADD CONSTRAINT entitlements_scope_allowed CHECK (scope_type IN ('cluster','mode','world')),
    ADD CONSTRAINT entitlements_status_allowed CHECK (status IN ('active','revoked'))`);
  pgm.createIndex({ schema: "commerce", name: "entitlements" }, ["account_id", "entitlement_code", "status"]);

  pgm.createTable({ schema: "commerce", name: "outbox" }, {
    event_id: { type: "uuid", primaryKey: true },
    aggregate_type: { type: "text", notNull: true },
    aggregate_id: { type: "uuid", notNull: true },
    event_type: { type: "text", notNull: true },
    payload: { type: "jsonb", notNull: true },
    attempts: { type: "integer", notNull: true, default: 0 },
    created_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
    published_at: { type: "timestamptz" },
  });
  pgm.createIndex({ schema: "commerce", name: "outbox" }, ["published_at", "created_at"]);

  pgm.createTable({ schema: "operations", name: "commerce_audit" }, {
    audit_id: { type: "uuid", primaryKey: true },
    actor: { type: "text", notNull: true },
    action: { type: "text", notNull: true },
    purchase_id: { type: "uuid", references: '"commerce"."purchases"', onDelete: "RESTRICT" },
    details: { type: "jsonb", notNull: true, default: pgm.func("'{}'::jsonb") },
    occurred_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.createIndex({ schema: "operations", name: "commerce_audit" }, ["purchase_id", "occurred_at"]);

  pgm.sql(`
    CREATE FUNCTION commerce.reject_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
    BEGIN RAISE EXCEPTION 'append-only commerce record'; END $$;
    CREATE TRIGGER wallet_ledger_append_only BEFORE UPDATE OR DELETE ON commerce.wallet_ledger
      FOR EACH ROW EXECUTE FUNCTION commerce.reject_mutation();
    CREATE TRIGGER purchases_no_delete BEFORE DELETE ON commerce.purchases
      FOR EACH ROW EXECUTE FUNCTION commerce.reject_mutation();
    CREATE TRIGGER commerce_audit_append_only BEFORE UPDATE OR DELETE ON operations.commerce_audit
      FOR EACH ROW EXECUTE FUNCTION commerce.reject_mutation();
    GRANT SELECT, INSERT ON operations.commerce_audit TO ${applicationRole};
    UPDATE operations.schema_metadata SET version=6, updated_at=current_timestamp WHERE component='control-plane';
  `);
};

exports.down = false;
