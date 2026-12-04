const assert = require("node:assert/strict");
const { mkdtemp, rm } = require("node:fs/promises");
const os = require("node:os");
const path = require("node:path");
const { InventoryStore } = require("../dist/inventory-store");
const { PlayerStateStore } = require("../dist/player-state-store");
const { OnlineAdSession } = require("../dist/application/online-ad-session");
const { issueRewardedAdOffer, redeemRewardedAdOffer, loadRewardedAdCampaigns } =
  require("../dist/application/rewarded-ad-rewards");

(async () => {
  const campaign = loadRewardedAdCampaigns(path.join(__dirname, "../content/RewardedAds/catalog.json"))
    .get("daily_iron_sword");
  assert.equal(campaign.offerIntervalMs, 86_400_000);
  const first = issueRewardedAdOffer({}, campaign, 1_000_000);
  const offer = first[campaign.id];
  assert.match(offer.offerId, /^[0-9a-f-]{36}$/);
  assert.strictEqual(issueRewardedAdOffer(first, campaign, 1_000_001), first);

  const ads = new OnlineAdSession(1_000_000);
  assert.equal(ads.offer("rewarded", offer.offerId, 1_000_001, campaign.id), true);
  assert.equal(ads.finish(offer.offerId, 1_000_002, true), undefined,
    "Completion without a started ad must not count");
  assert.equal(ads.start(offer.offerId, 1_000_003), true);
  assert.equal(ads.finish("wrong-id", 1_000_004, true), undefined);
  assert.equal(ads.finish(offer.offerId, 1_000_004, true).campaignId, campaign.id);
  assert.equal(ads.finish(offer.offerId, 1_000_005, true), undefined);

  const interstitial = new OnlineAdSession(1_000_000, 1_000);
  assert.equal(interstitial.canOffer("interstitial", 1_000_999), false);
  assert.equal(interstitial.offer("interstitial", "menu-1", 1_001_000), true);
  assert.equal(interstitial.canOffer("interstitial", 1_001_001), false);
  assert.equal(interstitial.finish("menu-1", 1_001_002).startedAt, undefined);
  assert.equal(interstitial.canOffer("interstitial", 1_001_002), true,
    "An unplayed offer must not consume the cooldown");
  assert.equal(interstitial.offer("interstitial", "menu-2", 1_001_003), true);
  assert.equal(interstitial.start("menu-2", 1_001_004), true);
  assert.equal(interstitial.finish("menu-2", 1_001_010, true).startedAt, 1_001_004);
  assert.equal(interstitial.canOffer("interstitial", 1_002_009), false);
  assert.equal(interstitial.canOffer("interstitial", 1_002_010), true);

  const redeemed = redeemRewardedAdOffer(first, campaign.id, offer.offerId, 1_000_004);
  assert.equal(redeemRewardedAdOffer(redeemed, campaign.id, offer.offerId, 1_000_005), undefined);
  assert.strictEqual(issueRewardedAdOffer(redeemed, campaign, 1_000_000 + 86_400_000 - 1), redeemed);
  const next = issueRewardedAdOffer(redeemed, campaign, 1_000_000 + 86_400_000);
  assert.notEqual(next[campaign.id].offerId, offer.offerId);
  assert.equal(redeemRewardedAdOffer(next, campaign.id, offer.offerId, 1_000_000 + 86_400_001), undefined);

  const root = await mkdtemp(path.join(os.tmpdir(), "rewarded-ad-"));
  try {
    const store = new PlayerStateStore(root, new InventoryStore(root));
    const player = await store.load("player");
    player.rewardedAdOffers = first;
    await store.save("player", player);
    const reloaded = await new PlayerStateStore(root, new InventoryStore(root)).load("player");
    assert.deepEqual(reloaded.rewardedAdOffers, first);
    assert.notEqual(reloaded.inventory.add(offer.itemId, offer.count), null);
    reloaded.rewardedAdOffers = redeemed;
    await store.save("player", reloaded);
    const afterClaim = await new PlayerStateStore(root, new InventoryStore(root)).load("player");
    assert.equal(afterClaim.inventory.count(offer.itemId), offer.count);
    assert.equal(redeemRewardedAdOffer(afterClaim.rewardedAdOffers, campaign.id, offer.offerId, 1_000_006),
      undefined);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
  console.log("Rewarded ad offer binding, replay protection, and persistence: OK");
})().catch(error => { console.error(error); process.exitCode = 1; });

