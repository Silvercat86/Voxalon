const assert = require("node:assert/strict");
const { PlayerInventory } = require("../dist/player-inventory");
const { createServerUiState, performServerUiAction } = require("../dist/application/server-ui-service");
const { shopCatalog, shopListingsById } = require("../dist/shop-catalog");
const { enchantmentLevel } = require("../dist/enchantments");
const { decodeItemComponents } = require("../dist/item-tag-codec");
const { performShopTransaction } = require("../dist/application/shop-service");

const listing = {
  id: "coal", title: "Уголь", itemId: 1802, count: 1,
  buyCoins: 6, buyRubies: 0, sellCoins: 1,
};
const listings = new Map([[listing.id, listing]]);
const donation = {
  id: "c5_test_badge", title: "Тестовый значок Voxalon", description: "Тест", itemId: 1805,
  priceLabel: "1 ян", providerProductId: "voxalon_c5_test_badge_1",
};
const runtime = {
  joined: true, lifeState: "alive", inventory: new PlayerInventory(), coins: 12, rubies: 0,
  lastShopAt: 0, uiRevision: 7, realMoneyPurchasesEnabled: true,
};

let state = createServerUiState(runtime, [listing], [donation]);
assert.equal(state.uiRevision, 7);
assert.deepEqual(state.windows.map(value => value.id), ["shop.buy", "shop.sell", "commerce.donate"]);
assert.deepEqual(state.entryPoints.map(value => value.targetWindowId),
  ["shop.buy", "shop.sell", "commerce.donate"]);
assert.ok(state.entryPoints.every(value => value.template === "hud_button" && value.zone === "top_right_actions"));
assert.equal(state.entryPoints.find(value => value.id === "buyer.open").recommendedHotkey, "B");
assert.equal(state.entryPoints.find(value => value.id === "donation.open").recommendedHotkey, "");
assert.equal(state.windows[0].template, "catalog_details");
assert.equal(state.windows[0].items[0].actions[0].id, "primary");
assert.equal(state.windows[1].items[0].actions.length, 3);
assert.equal(state.windows[1].items[0].fields.at(-1).source, "inventory_count");
assert.equal(state.windows[2].items[0].key, "account.snapshot");
assert.equal(state.windows[2].items[0].actions[0].id, "refresh");
assert.equal(state.windows[2].items[1].actions[0].behavior, "platform_purchase");
assert.equal(state.windows[2].items[1].actions[0].argument, "voxalon_c5_test_badge_1");
assert.equal(state.windows.find(value => value.id === "shop.sell").items.some(value =>
  value.key === "meteor_shard"), false, "Meteor Shard is hidden from the buyer outside Spawn");
const foodListings = shopCatalog.filter(item => [1701, 1702, 1705].includes(item.itemId));
assert.deepEqual(foodListings.map(item => [item.title, item.count, item.buyCoins]),
  [["Яблоко", 16, 50], ["Хлеб", 16, 100], ["Жареная говядина", 16, 160]]);
const foodWindow = createServerUiState({ ...runtime, realMoneyPurchasesEnabled: false }, foodListings)
  .windows.find(value => value.id === "shop.buy");
assert.deepEqual(foodWindow.items.map(item => item.fields.find(field => field.label === "Описание")?.value),
  ["Восстанавливает 2 ед. сытости", "Восстанавливает 5 ед. сытости", "Восстанавливает 8 ед. сытости"]);

const buyWindow = createServerUiState({ ...runtime, realMoneyPurchasesEnabled: false }, shopCatalog)
  .windows.find(value => value.id === "shop.buy");
const keys = buyWindow.items.map(item => item.key);
assert.deepEqual(keys.slice(0, 4), ["apple_stack", "food_stack", "beef_stack", "obsidian_stack"]);
assert.equal(buyWindow.items[3].fields.find(field => field.label === "Описание")?.value,
  "Разрушается только с помощью Tier Black");
assert.deepEqual(keys.slice(4, 8), ["region_core_gold", "region_core_diamond", "region_core", "glass_stack"]);
assert.deepEqual(keys.slice(8, 12), ["dynamite", "dynamite_white", "dynamite_black", "oak_log_stack"]);
assert.deepEqual(keys.slice(12), ["iron_pickaxe", "iron_axe", "iron_shovel", "iron_sword",
  "iron_helmet", "iron_chestplate", "iron_leggings", "iron_boots",
  "diamond_pickaxe", "diamond_axe", "diamond_shovel", "diamond_sword",
  "diamond_helmet", "diamond_chestplate", "diamond_leggings", "diamond_boots",
  "netherite_pickaxe", "netherite_axe", "netherite_shovel", "netherite_sword",
  "netherite_helmet", "netherite_chestplate", "netherite_leggings", "netherite_boots"]);
assert.equal(buyWindow.items.some(item => item.kind === "empty"), false);
assert.deepEqual(["obsidian_stack", "glass_stack", "oak_log_stack"].map(id => {
  const item = shopListingsById.get(id);
  return [item.itemId, item.count, item.buyCoins];
}), [[16, 16, 300], [11, 16, 20], [5, 16, 50]]);
assert.ok(shopCatalog.every(item => !item.id.endsWith("_hoe")));
assert.deepEqual(["iron_pickaxe", "iron_sword", "iron_chestplate"].map(id => shopListingsById.get(id).buyCoins),
  [250, 300, 400]);
for (const tier of ["diamond", "netherite"]) {
  const level = tier === "diamond" ? 2 : 4;
  const kind = tier === "diamond" ? "ангела" : "демона";
  for (const [part, partRu] of [["helmet", "Шлем"], ["chestplate", "Нагрудник"],
    ["leggings", "Поножи"], ["boots", "Ботинки"], ["pickaxe", "Кирка"],
    ["axe", "Топор"], ["shovel", "Лопата"], ["sword", "Меч"]]) {
    const name = `${partRu} ${kind}`;
    const offer = shopListingsById.get(`${tier}_${part}`);
    assert.equal(offer.title, name);
    assert.equal(offer.components.value["game:custom_name"].value, name);
    const enchantment = ["helmet", "chestplate", "leggings", "boots"].includes(part)
      ? "minecraft:protection" : part === "sword" ? "minecraft:sharpness" : "minecraft:efficiency";
    assert.equal(enchantmentLevel(offer.components, enchantment), level);
    const uiItem = buyWindow.items.find(item => item.key === offer.id);
    const uiComponents = decodeItemComponents(Buffer.from(uiItem.componentsNbt, "base64"));
    assert.deepEqual(uiComponents, offer.components, "Shop UI must carry the complete purchased NBT");
    const buyer = { joined: true, lifeState: "alive", inventory: new PlayerInventory(), coins: 10000,
      rubies: 0, lastShopAt: 0 };
    assert.equal(performShopTransaction(buyer, { listingId: offer.id, mode: "buy" }, 100,
      shopListingsById).kind, "applied");
    assert.equal(enchantmentLevel(buyer.inventory.slot(0).components, enchantment), level);
  }
}
assert.equal(buyWindow.items.find(item => item.key === "iron_helmet").componentsNbt, "");
const primitiveShop = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
  selectedShopItemKey: "diamond_pickaxe", inventoryCountForListing: key => key === "diamond_pickaxe" ? 2 : 0 },
shopCatalog).windows.find(value => value.id === "shop.buy");
assert.equal(primitiveShop.template, "primitive_canvas");
assert.equal(primitiveShop.items.length, 0);
assert.ok(primitiveShop.primitives.length <= 128);
const shopOfferButtons = primitiveShop.primitives.filter(value => value.id.startsWith("shop.offer."));
assert.equal(new Set(shopOfferButtons.map(value => value.actionId)).size, shopOfferButtons.length,
  "each shop card needs a distinct action so the client can select it");
assert.equal(primitiveShop.primitives.filter(value => value.kind === "item_icon").length, 37,
  "each catalog cell and the selected item use shared item-icon primitives");
const primitiveDiamondIcon = primitiveShop.primitives.find(value => value.id === "shop.icon.diamond_pickaxe");
assert.ok(primitiveDiamondIcon.componentsNbt, "primitive icons carry item components for glint");
assert.deepEqual(decodeItemComponents(Buffer.from(primitiveDiamondIcon.componentsNbt, "base64")),
  shopCatalog.find(value => value.id === "diamond_pickaxe").components);
assert.equal(primitiveShop.primitives.find(value => value.id === "shop.selected.title").autoSize, true);
const shopSurfaces = primitiveShop.primitives.filter(value =>
  value.id.startsWith("shop.selected.surface."));
assert.equal(shopSurfaces.length, shopOfferButtons.length);
assert.deepEqual(shopSurfaces.filter(value => !value.hidden).map(value =>
  [value.parentId, value.asset]), [["shop.offer.diamond_pickaxe", "button_pressed"]],
"only the selected shop surface is visible, while primitive IDs stay stable");
const otherShopSelection = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
  selectedShopItemKey: "apple_stack", inventoryCountForListing: () => 0 }, shopCatalog)
  .windows.find(value => value.id === "shop.buy");
assert.deepEqual(otherShopSelection.primitives.map(value => value.id),
  primitiveShop.primitives.map(value => value.id), "shop selection preserves the primitive tree");
for (const item of shopCatalog) {
  const selectedWindow = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
    selectedShopItemKey: item.id, inventoryCountForListing: () => 0 }, shopCatalog)
    .windows.find(value => value.id === "shop.buy");
  assert.deepEqual(selectedWindow.primitives.map(value => value.id),
    primitiveShop.primitives.map(value => value.id),
    `shop selection ${item.id} must keep the primitive tree stable`);
  assert.ok(selectedWindow.primitives.length <= 128);
}
assert.equal(primitiveShop.primitives.find(value => value.id === "shop.inventory.count").text, "В инвентаре: 2");
assert.equal(primitiveShop.primitives.find(value => value.id === "shop.buy").selection, "diamond_pickaxe");
const buyerInventory = new PlayerInventory();
buyerInventory.add(1802, 65);
const primitiveBuyer = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
  inventory: buyerInventory, selectedSellItemKey: "coal",
  inventoryCountForListing: key => buyerInventory.count(shopListingsById.get(key).itemId,
    shopListingsById.get(key).components) }, shopCatalog).windows.find(value => value.id === "shop.sell");
assert.equal(primitiveBuyer.template, "primitive_canvas");
assert.deepEqual(primitiveBuyer.items, []);
assert.ok(primitiveBuyer.primitives.length <= 128);
const buyerOfferButtons = primitiveBuyer.primitives.filter(value => value.id.startsWith("buyer.offer."));
assert.equal(new Set(buyerOfferButtons.map(value => value.actionId)).size, buyerOfferButtons.length,
  "each buyer card needs a distinct action so the client can select it");
assert.ok(primitiveBuyer.primitives.every(value => !value.id.startsWith("buyer.name.") &&
  !value.id.startsWith("buyer.price.")), "buyer cards show icons without extra text");
assert.equal(primitiveBuyer.primitives.find(value => value.id === "buyer.selected.icon").itemId, 1802);
const buyerSurfaces = primitiveBuyer.primitives.filter(value =>
  value.id.startsWith("buyer.selected.surface."));
assert.equal(buyerSurfaces.length, buyerOfferButtons.length);
assert.deepEqual(buyerSurfaces.filter(value => !value.hidden).map(value =>
  [value.parentId, value.asset]), [["buyer.offer.coal", "button_pressed"]]);
const otherBuyerSelection = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
  selectedSellItemKey: "diamond", inventoryCountForListing: () => 0 }, shopCatalog)
  .windows.find(value => value.id === "shop.sell");
assert.deepEqual(otherBuyerSelection.primitives.map(value => value.id),
  primitiveBuyer.primitives.map(value => value.id), "buyer selection preserves the primitive tree");
for (const offer of buyerOfferButtons) {
  const selectedWindow = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
    selectedSellItemKey: offer.selection, inventoryCountForListing: () => 0 }, shopCatalog)
    .windows.find(value => value.id === "shop.sell");
  assert.deepEqual(selectedWindow.primitives.map(value => value.id),
    primitiveBuyer.primitives.map(value => value.id),
    `buyer selection ${offer.selection} must keep the primitive tree stable`);
}
assert.equal(primitiveBuyer.primitives.find(value => value.id === "buyer.inventory.count").text, "В инвентаре: 65");
assert(primitiveBuyer.primitives.some(value => value.id.startsWith("buyer.field.") &&
  value.textI18n?.en === "Quantity: 1"));
assert(primitiveBuyer.primitives.some(value => value.id.startsWith("buyer.field.") &&
  value.textI18n?.en.startsWith("Sell price: ")));
assert.equal(primitiveBuyer.primitives.find(value => value.id === "buyer.sell.one").enabled, true);
assert.equal(primitiveBuyer.primitives.find(value => value.id === "buyer.sell.stack").enabled, true);
assert.equal(primitiveBuyer.primitives.find(value => value.id === "buyer.sell.all").enabled, true);
const buyerWithoutItems = createServerUiState({ ...runtime, supportsPrimitiveUiV6: true,
  inventoryCountForListing: () => 0 }, shopCatalog).windows.find(value => value.id === "shop.sell");
assert.equal(buyerWithoutItems.primitives.find(value => value.id === "buyer.sell.one").enabled, false);
assert.equal(buyerWithoutItems.primitives.find(value => value.id === "buyer.sell.stack").enabled, false);
assert.equal(buyerWithoutItems.primitives.find(value => value.id === "buyer.sell.all").enabled, false);
const materialsRuntime = { ...runtime, inventory: new PlayerInventory(), coins: 370, lastShopAt: 0 };
for (const [selection, itemId, now] of [
  ["obsidian_stack", 16, 100], ["glass_stack", 11, 300], ["oak_log_stack", 5, 500],
]) {
  const purchase = performServerUiAction(materialsRuntime,
    { windowId: "shop.buy", revision: 7, actionId: "primary", selection }, now, shopListingsById);
  assert.equal(purchase.kind, "applied", `${selection} must be purchasable`);
  assert.equal(materialsRuntime.inventory.count(itemId), 16);
}
assert.equal(materialsRuntime.coins, 0);

runtime.accountSnapshot = {
  revision: "7", updatedAt: "2026-09-22T00:00:00.000Z",
  balances: [{ currencyCode: "TEST", balance: "10" }], entitlements: ["c5_test_badge"],
};
state = createServerUiState(runtime, [listing], [donation]);
assert.equal(state.windows[2].summary.includes("7"), true);
assert.equal(state.windows[2].items[0].fields[0].value, "TEST: 10");
assert.equal(state.windows[2].items[0].fields[1].value, "c5_test_badge");

const disabledPayments = createServerUiState({ ...runtime, realMoneyPurchasesEnabled: false }, [listing], [donation]);
assert.equal(disabledPayments.windows.some(value => value.id === "commerce.donate"), false,
  "MVP UI must not expose real-money purchases by default");

let result;
const { meteorShardTraderListing: shard } = require("../dist/shop-catalog");
const { meteorScrapComponents, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap");
const spawnRuntime = { ...runtime, position: { x: 800, z: 800 }, inventory: new PlayerInventory(), coins: 0, lastShopAt: 0 };
spawnRuntime.inventory.add(NETHERITE_SCRAP_ITEM_ID, 1);
const spawnState = createServerUiState(spawnRuntime, [listing]);
assert.equal(spawnState.windows.some(value => value.id === "spawn.trader"), false);
assert.equal(spawnState.entryPoints.some(value => value.targetWindowId === "spawn.trader"), false);
assert.deepEqual(spawnState.windows.find(value => value.id === "shop.sell").items.map(value => value.key),
  ["coal", "meteor_shard"]);
const primitiveMeteorBuyer = createServerUiState({ ...spawnRuntime, supportsPrimitiveUiV6: true,
  selectedSellItemKey: "meteor_shard", inventoryCountForListing: key =>
    spawnRuntime.inventory.count(shopListingsById.get(key).itemId,
      shopListingsById.get(key).components) }, [listing]).windows.find(value => value.id === "shop.sell");
assert.ok(primitiveMeteorBuyer.primitives.length <= 128);
assert.ok(primitiveMeteorBuyer.primitives.some(value => value.id === "buyer.offer.meteor_shard"));
assert.equal(primitiveMeteorBuyer.primitives.find(value => value.id === "buyer.selected.icon").itemId,
  NETHERITE_SCRAP_ITEM_ID);
const spawnListings = new Map([["coal", listing], ["meteor_shard", shard]]);
result = performServerUiAction(spawnRuntime,
  { windowId: "shop.sell", revision: 7, actionId: "primary", selection: "meteor_shard" }, 100, spawnListings);
assert.equal(result.kind, "rejected", "Ordinary scrap cannot be sold as a Meteor trophy");
spawnRuntime.inventory.add(NETHERITE_SCRAP_ITEM_ID, 1, meteorScrapComponents());
result = performServerUiAction(spawnRuntime,
  { windowId: "shop.sell", revision: 7, actionId: "primary", selection: "meteor_shard" }, 250, spawnListings);
assert.equal(result.kind, "applied");
assert.equal(spawnRuntime.coins, 500);
assert.equal(spawnRuntime.inventory.count(NETHERITE_SCRAP_ITEM_ID, meteorScrapComponents()), 0,
  "Buyer sale removes only tagged scrap");
assert.equal(spawnRuntime.inventory.count(NETHERITE_SCRAP_ITEM_ID), 1);
result = performServerUiAction(spawnRuntime,
  { windowId: "shop.sell", revision: 7, actionId: "primary", selection: "meteor_shard" }, 400, spawnListings);
assert.equal(result.kind, "rejected", "A repeated buyer sale cannot duplicate currency");
spawnRuntime.inventory.add(NETHERITE_SCRAP_ITEM_ID, 1, meteorScrapComponents());
spawnRuntime.position = { x: 850, z: 800 };
result = performServerUiAction(spawnRuntime,
  { windowId: "shop.sell", revision: 7, actionId: "primary", selection: "meteor_shard" }, 550, spawnListings);
assert.equal(result.kind, "rejected", "Server checks the live position for Meteor Shard sales");
assert.equal(createServerUiState(spawnRuntime, [listing]).windows.find(value =>
  value.id === "shop.sell").items.some(value => value.key === "meteor_shard"), false);

result = performServerUiAction(runtime, {
  windowId: "shop.buy", revision: 7, actionId: "primary", selection: "coal",
}, 100, listings);
assert.equal(result.kind, "applied");
assert.equal(runtime.inventory.count(1802), 1);
assert.equal(runtime.coins, 6);

result = performServerUiAction(runtime, {
  windowId: "shop.sell", revision: 6, actionId: "primary", selection: "coal",
}, 300, listings);
assert.equal(result.kind, "rejected");
assert.equal(result.code, "invalid_state");

result = performServerUiAction(runtime, {
  windowId: "shop.sell", revision: 7, actionId: "forged", selection: "coal",
}, 300, listings);
assert.equal(result.kind, "rejected");
assert.equal(result.code, "invalid_state");

result = performServerUiAction(runtime, {
  windowId: "shop.sell", revision: 7, actionId: "primary", selection: "coal",
}, 300, listings);
assert.equal(result.kind, "applied");
assert.equal(runtime.inventory.count(1802), 0);
assert.equal(runtime.coins, 7);

state = createServerUiState(runtime, [listing], [donation]);
assert.equal(state.windows[0].items[0].actions[0].enabled, true);
assert.equal(state.windows[1].items[0].actions[0].enabled, true,
  "Client applies the generic requiredItemCount constraint to its authoritative inventory projection");

console.log("Server-driven UI service: OK");
