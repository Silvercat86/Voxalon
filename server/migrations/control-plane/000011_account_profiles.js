exports.up = pgm => {
  pgm.createTable({ schema: "identity", name: "account_profiles" }, {
    account_id: { type: "uuid", primaryKey: true, references: '"identity"."accounts"', onDelete: "CASCADE" },
    nickname: { type: "text", notNull: true },
    nickname_key: { type: "text", notNull: true, unique: true },
    skin_id: { type: "text" },
    updated_at: { type: "timestamptz", notNull: true, default: pgm.func("current_timestamp") },
  });
  pgm.sql("UPDATE operations.schema_metadata SET version=11, updated_at=current_timestamp WHERE component='control-plane'");
};

exports.down = false;
