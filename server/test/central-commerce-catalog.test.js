const assert = require("node:assert/strict");
const { CentralCommerceCatalog } = require("../dist/central-commerce-catalog");

const originalFetch = global.fetch;
global.fetch = async (url, options) => {
  assert.equal(String(url), "http://control-plane:3200/internal/v1/commerce/catalog");
  assert.equal(options.headers.authorization, "Bearer game-service-token");
  assert.deepEqual(JSON.parse(options.body), { provider: "yandex-games" });
  return new Response(JSON.stringify({ products: [{
    productId: "c5_test_badge",
    displayName: "Тестовый значок Voxalon",
    description: "Техническая проверка покупки. Не даёт игровых преимуществ.",
    productType: "entitlement",
    providerProductId: "voxalon_c5_test_badge_1",
  }] }), { status: 200, headers: { "content-type": "application/json" } });
};

(async () => {
  try {
    const catalog = new CentralCommerceCatalog({
      baseUrl: "http://control-plane:3200", serviceToken: "game-service-token", provider: "yandex-games",
      refreshIntervalMs: 60_000, requestTimeoutMs: 1_000,
    });
    await catalog.refresh();
    assert.deepEqual(catalog.current(), [{
      id: "c5_test_badge", title: "Тестовый значок Voxalon", titleEn: "Тестовый значок Voxalon",
      description: "Техническая проверка покупки. Не даёт игровых преимуществ.",
      descriptionEn: "Техническая проверка покупки. Не даёт игровых преимуществ.",
      itemId: 1805, priceLabel: "Итоговая цена — в окне Яндекс Игр",
      providerProductId: "voxalon_c5_test_badge_1",
    }]);
    console.log("Central commerce catalog: OK");
  } finally {
    global.fetch = originalFetch;
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
