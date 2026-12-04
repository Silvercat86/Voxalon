exports.up = pgm => {
  for (const table of [{ schema: "registry", name: "servers" }, { schema: "commerce", name: "products" }]) {
    pgm.addColumns(table, {
      display_name_ru: { type: "text" },
      display_name_en: { type: "text" },
      description_ru: { type: "text" },
      description_en: { type: "text" },
    });
  }
};

exports.down = pgm => {
  for (const table of [{ schema: "commerce", name: "products" }, { schema: "registry", name: "servers" }])
    pgm.dropColumns(table, ["display_name_ru", "display_name_en", "description_ru", "description_en"]);
};
