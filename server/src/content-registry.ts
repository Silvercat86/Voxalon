import { createHash } from "node:crypto";
import { readFileSync, readdirSync } from "node:fs";
import { resolve } from "node:path";
import { CompoundTag, validateItemComponents } from "./item-tags";

export interface BlockContentDefinition {
  key: string; id: number; breakTime: number; textures: string[];
  category?: string;
  blastResistance?: number;
  icon?: string;
  upperTextures?: string[];
  requiredTool?: ToolCategory;
  effectiveTool?: ToolCategory;
  requiredMiningLevel?: number;
  placement?: "horizontal_facing" | "axis";
  interaction?: "container" | "door";
}
export type ToolCategory = "Pickaxe" | "Axe" | "Shovel" | "Hoe" | "Shears";
export interface ItemContentDefinition {
  key: string; id: number; maxStack: number; tool?: ToolCategory; miningSpeed?: number; miningLevel?: number;
  attackDamage?: number; armor?: number; armorSlot?: "Helmet"|"Chestplate"|"Leggings"|"Boots"; armorMaterial?: string;
  food?: number; saturation?: number;
}
export interface RecipeStackDefinition { itemId: number; count: number; }
export interface RecipeResultDefinition extends RecipeStackDefinition { components?: CompoundTag; }
export interface RecipeContentDefinition { key: string; group?: string; type?: "shapeless"; station?: "inventory"|"crafting_table"|"furnace"; ingredients: RecipeStackDefinition[]; result: RecipeResultDefinition; }
export interface LootEntryDefinition { itemId: number; minCount: number; maxCount: number; chance: number; }
export interface LootPoolDefinition { rolls: number; entries: LootEntryDefinition[]; }
export interface LootTableDefinition { key: string; blockId: number; pools: LootPoolDefinition[]; }
export interface FurnaceRecipeDefinition { key: string; inputItemId: number; resultItemId: number; resultCount: number; cookTimeMs: number; }
export interface FuelDefinition { itemId: number; burnTimeMs: number; }
interface WorldgenBiomeDefinition {
  key: string; solidGroundHeight: number;
  noiseOctaves?: Array<{ noiseType: string; frequency: number; amplitude: number }>;
  surface: { topBlock: string; underBlock: string; baseBlock: string };
  trees: { treeZoneScale: number; treeZoneThreshold: number; treePlacementScale: number; treePlacementThreshold: number;
    entries?: Array<{ treeType: string; trunkBlock: string; leavesBlock: string; minTrunkHeight: number; maxTrunkHeight: number }> };
  lodes?: Array<{ block: string; minHeight: number; maxHeight: number; attemptsPerChunk: number; veinLength: number }>;
}
interface WorldgenDocument { format: number; biomes: WorldgenBiomeDefinition[]; specialBiomes?: WorldgenBiomeDefinition[]; }
interface ContentDocument {
  format: number; id: string; version: string; minecraftVersion: string;
  blocks: BlockContentDefinition[]; items: ItemContentDefinition[]; recipes: RecipeContentDefinition[];
  lootTables: LootTableDefinition[];
}
interface FurnaceRecipeDocument { format: number; recipes: FurnaceRecipeDefinition[]; }
interface FuelDocument { format: number; fuels: FuelDefinition[]; }

export function claimGlobalContentId(ids: Map<number, string>, id: number, owner: string): void {
  const existing = ids.get(id);
  if (existing !== undefined)
    throw new Error(`Duplicate numeric content ID ${id}: ${existing} conflicts with ${owner}`);
  ids.set(id, owner);
}

export function isVoxelEncodableBlockId(id: number): boolean {
  return Number.isInteger(id) && id >= 0 && id <= 0xff;
}

function loadContent(): { document: ContentDocument; furnaceRecipes: FurnaceRecipeDefinition[]; fuels: FuelDefinition[]; hash: string; baseHash: string } {
  const path = process.env.CONTENT_PATH ?? resolve(process.cwd(), "content/base-content.json");
  const source = readFileSync(path);
  const document = JSON.parse(source.toString("utf8")) as ContentDocument;
  if (document.format !== 1 || !Array.isArray(document.blocks) || !Array.isArray(document.items) || !Array.isArray(document.recipes))
    throw new Error("Unsupported content catalog");
  const customRecipeDirectory = process.env.CRAFTING_RECIPES_PATH;
  const recipeDirectory = customRecipeDirectory ?? resolve(path, "../Recipes");
  // A configured recipe directory replaces the bundled catalog completely.
  if (customRecipeDirectory) document.recipes = [];
  const recipeSources = readdirSync(recipeDirectory).filter(file => file.endsWith(".json")).sort()
    .map(file => readFileSync(resolve(recipeDirectory, file)));
  for (const recipeSource of recipeSources) {
    const recipeDocument = JSON.parse(recipeSource.toString("utf8")) as Pick<ContentDocument, "format"|"recipes">;
    if (recipeDocument.format !== 1 || !Array.isArray(recipeDocument.recipes))
      throw new Error("Unsupported recipe catalog");
    document.recipes.push(...recipeDocument.recipes);
  }
  document.lootTables ??= [];
  const lootDirectory = resolve(path, "../LootTables");
  const lootSources = readdirSync(lootDirectory).filter(file => file.endsWith(".json")).sort()
    .map(file => readFileSync(resolve(lootDirectory, file)));
  for (const lootSource of lootSources) {
    const lootDocument = JSON.parse(lootSource.toString("utf8")) as Pick<ContentDocument, "format"|"lootTables">;
    if (lootDocument.format !== 1 || !Array.isArray(lootDocument.lootTables)) throw new Error("Unsupported loot table catalog");
    document.lootTables.push(...lootDocument.lootTables);
  }
  const worldgenDirectory = resolve(path, "../Worldgen");
  const worldgenSources = readdirSync(worldgenDirectory).filter(file => file.endsWith(".json")).sort()
    .map(file => readFileSync(resolve(worldgenDirectory, file)));
  const worldgenDocuments = worldgenSources.map(source => JSON.parse(source.toString("utf8")) as WorldgenDocument);
  if (worldgenDocuments.some(document => document.format !== 1 || !Array.isArray(document.biomes) || document.biomes.length === 0))
    throw new Error("Unsupported worldgen catalog");
  const furnaceDirectory = resolve(path, "../Furnace");
  const furnaceSources = readdirSync(furnaceDirectory).filter(file => file.endsWith(".json")).sort()
    .map(file => readFileSync(resolve(furnaceDirectory, file)));
  let furnaceRecipes: FurnaceRecipeDefinition[] | undefined, fuels: FuelDefinition[] | undefined;
  for (const furnaceSource of furnaceSources) {
    const parsed = JSON.parse(furnaceSource.toString("utf8")) as Partial<FurnaceRecipeDocument & FuelDocument>;
    if (parsed.format !== 1) throw new Error("Unsupported furnace catalog");
    if (Array.isArray(parsed.recipes)) {
      if (furnaceRecipes !== undefined) throw new Error("Duplicate furnace recipe catalog");
      furnaceRecipes = parsed.recipes;
    } else if (Array.isArray(parsed.fuels)) {
      if (fuels !== undefined) throw new Error("Duplicate fuel catalog");
      fuels = parsed.fuels;
    } else throw new Error("Unsupported furnace catalog");
  }
  if (furnaceRecipes === undefined || fuels === undefined) throw new Error("Incomplete furnace content");
  const blockIds = new Set<number>(), itemIds = new Set<number>(), keys = new Set<string>();
  const allNumericIds = new Map<number, string>();
  const toolCategories = new Set<ToolCategory>(["Pickaxe", "Axe", "Shovel", "Hoe", "Shears"]);
  for (const block of document.blocks) {
    if (!isVoxelEncodableBlockId(block.id) || !block.key?.includes(":") ||
        !Number.isFinite(block.breakTime) || block.breakTime < -1 ||
        (block.blastResistance !== undefined && (!Number.isFinite(block.blastResistance) || block.blastResistance < 0)) ||
        (block.icon !== undefined && (typeof block.icon !== "string" || block.icon.length === 0)) ||
        (block.upperTextures !== undefined && block.upperTextures.length !== 1 && block.upperTextures.length !== 6) ||
        (block.requiredTool !== undefined && !toolCategories.has(block.requiredTool)) ||
        (block.effectiveTool !== undefined && !toolCategories.has(block.effectiveTool)) ||
        (block.requiredMiningLevel !== undefined && (!Number.isInteger(block.requiredMiningLevel) ||
          block.requiredMiningLevel < 1 || block.requiredMiningLevel > 5 || block.requiredTool === undefined)) ||
        blockIds.has(block.id) || keys.has(`block:${block.key}`)) throw new Error(`Invalid block: ${block.key}`);
    blockIds.add(block.id); keys.add(`block:${block.key}`);
    claimGlobalContentId(allNumericIds, block.id, `block ${block.key}`);
  }
  const blocksByKey = new Map(document.blocks.map(block => [block.key, block]));
  const worldgenBiomeKeys = new Set<string>();
  const knownNoiseTypes = new Set(["OpenSimplex2", "OpenSimplex2S", "Cellular", "Perlin", "ValueCubic", "Value"]);
  for (const worldgen of worldgenDocuments)
    for (const biome of [...worldgen.biomes, ...(worldgen.specialBiomes ?? [])]) {
      if (!biome || !biome.key?.includes(":") || worldgenBiomeKeys.has(biome.key) || !Number.isInteger(biome.solidGroundHeight) ||
          biome.solidGroundHeight < 0 || biome.solidGroundHeight >= 128 || !biome.surface || !biome.trees)
        throw new Error(`Invalid worldgen biome: ${biome?.key ?? "<null>"}`);
      worldgenBiomeKeys.add(biome.key);
      const requireBlock = (field: string, key: string) => {
        if (!blocksByKey.has(key)) throw new Error(`Worldgen biome ${biome.key} has unknown ${field}: ${key}`);
      };
      requireBlock("surface.topBlock", biome.surface.topBlock);
      requireBlock("surface.underBlock", biome.surface.underBlock);
      requireBlock("surface.baseBlock", biome.surface.baseBlock);
      if (biome.trees.treeZoneScale <= 0 || biome.trees.treePlacementScale <= 0 || biome.trees.treeZoneThreshold < 0 || biome.trees.treeZoneThreshold > 1 || biome.trees.treePlacementThreshold < 0 || biome.trees.treePlacementThreshold > 1)
        throw new Error(`Invalid tree placement settings in worldgen biome ${biome.key}`);
      for (const octave of biome.noiseOctaves ?? [])
        if (!knownNoiseTypes.has(octave.noiseType) || !(octave.frequency > 0) || !Number.isFinite(octave.amplitude))
          throw new Error(`Invalid noise octave in worldgen biome ${biome.key}`);
      for (const tree of biome.trees.entries ?? []) {
        if (!tree || !["Oak", "Birch", "Pine", "Palm", "Fir", "Jungle", "DarkOak", "Cactus", "MiceliumBirch", "MiceliumOak"].includes(tree.treeType) || tree.minTrunkHeight < 1 || tree.minTrunkHeight > tree.maxTrunkHeight)
          throw new Error(`Invalid tree in worldgen biome ${biome.key}`);
        requireBlock("trees.trunkBlock", tree.trunkBlock); requireBlock("trees.leavesBlock", tree.leavesBlock);
        if (tree.treeType === "Cactus" ? tree.trunkBlock !== "minecraft:cactus" || tree.leavesBlock !== "minecraft:cactus" : !tree.trunkBlock.endsWith("_log") || !tree.leavesBlock.endsWith("_leaves"))
          throw new Error(`Invalid semantic tree blocks in worldgen biome ${biome.key}`);
      }
      for (const lode of biome.lodes ?? []) {
        if (!lode || !Number.isInteger(lode.minHeight) || !Number.isInteger(lode.maxHeight) ||
            lode.minHeight < 0 || lode.minHeight > lode.maxHeight || lode.maxHeight >= 128 ||
            !Number.isInteger(lode.attemptsPerChunk) || lode.attemptsPerChunk < 0 || lode.attemptsPerChunk > 64 ||
            !Number.isInteger(lode.veinLength) || lode.veinLength < 1 || lode.veinLength > 16 ||
            !lode.block?.endsWith("_ore"))
          throw new Error(`Invalid lode in worldgen biome ${biome.key}`);
        requireBlock("lodes.block", lode.block);
      }
    }
  for (const item of document.items) {
    if (!Number.isInteger(item.id) || item.id <= 0 || item.id > 0xffff || !item.key?.includes(":") ||
        !Number.isInteger(item.maxStack) || item.maxStack <= 0 || item.maxStack > 64 ||
        (item.tool !== undefined && !toolCategories.has(item.tool)) ||
        (item.tool !== undefined && (!Number.isFinite(item.miningSpeed) || item.miningSpeed === undefined || item.miningSpeed <= 0 ||
          !Number.isInteger(item.miningLevel) || item.miningLevel === undefined || item.miningLevel < 1 || item.miningLevel > 5)) ||
        (item.tool === undefined && (item.miningSpeed !== undefined || item.miningLevel !== undefined)) ||
        (item.attackDamage !== undefined && (!Number.isInteger(item.attackDamage) || item.attackDamage < 1 || item.attackDamage > 20)) ||
        (item.armor !== undefined && (!Number.isInteger(item.armor) || item.armor < 0 || item.armor > 20)) ||
        itemIds.has(item.id) || keys.has(`item:${item.key}`)) throw new Error(`Invalid item: ${item.key}`);
    itemIds.add(item.id); keys.add(`item:${item.key}`);
    claimGlobalContentId(allNumericIds, item.id, `item ${item.key}`);
  }
  const recipeKeys = new Set<string>();
  const knownItem = (itemId: number) => blockIds.has(itemId) || itemIds.has(itemId);
  if (document.recipes.length > 512) throw new Error("Recipe catalog exceeds 512 entries");
  const maximumStackForDefinition = (itemId: number) => document.items.find(item => item.id === itemId)?.maxStack ?? 64;
  for (const recipe of document.recipes) {
    if (!recipe.key?.includes(":") || recipe.key.length > 128 || recipeKeys.has(recipe.key) || !Array.isArray(recipe.ingredients) ||
        recipe.ingredients.length === 0 || recipe.ingredients.length > 9 || !recipe.result ||
        !knownItem(recipe.result.itemId) || !Number.isInteger(recipe.result.count) || recipe.result.count <= 0 ||
        recipe.result.count > 64) throw new Error(`Invalid recipe: ${recipe.key}`);
    if (recipe.group !== undefined && (typeof recipe.group !== "string" || !recipe.group.includes(":") || recipe.group.length > 128))
      throw new Error(`Invalid recipe group: ${recipe.key}`);
    if (recipe.type !== undefined && recipe.type !== "shapeless") throw new Error(`Unsupported recipe type: ${recipe.key}`);
    if (recipe.station !== undefined && recipe.station !== "inventory" && recipe.station !== "crafting_table" && recipe.station !== "furnace")
      throw new Error(`Unsupported recipe station: ${recipe.key}`);
    try { recipe.result.components = validateItemComponents(recipe.result.components); }
    catch { throw new Error(`Invalid recipe result components: ${recipe.key}`); }
    for (const ingredient of recipe.ingredients)
      if (!ingredient || !knownItem(ingredient.itemId) || !Number.isInteger(ingredient.count) ||
          ingredient.count <= 0 || ingredient.count > 64) throw new Error(`Invalid recipe ingredient: ${recipe.key}`);
    recipeKeys.add(recipe.key);
  }
  const furnaceRecipeKeys = new Set<string>(), furnaceInputs = new Set<number>(), fuelItems = new Set<number>();
  for (const recipe of furnaceRecipes) {
    if (!recipe || !recipe.key?.includes(":") || furnaceRecipeKeys.has(recipe.key) || furnaceInputs.has(recipe.inputItemId) ||
        !knownItem(recipe.inputItemId) || !knownItem(recipe.resultItemId) || !Number.isInteger(recipe.resultCount) ||
        recipe.resultCount <= 0 || recipe.resultCount > maximumStackForDefinition(recipe.resultItemId) || !Number.isInteger(recipe.cookTimeMs) ||
        recipe.cookTimeMs <= 0 || recipe.cookTimeMs > 4 * 60 * 60 * 1000)
      throw new Error(`Invalid furnace recipe: ${recipe?.key ?? "<null>"}`);
    furnaceRecipeKeys.add(recipe.key); furnaceInputs.add(recipe.inputItemId);
  }
  for (const fuel of fuels) {
    if (!fuel || fuelItems.has(fuel.itemId) || !knownItem(fuel.itemId) || !Number.isInteger(fuel.burnTimeMs) ||
        fuel.burnTimeMs <= 0 || fuel.burnTimeMs > 4 * 60 * 60 * 1000)
      throw new Error(`Invalid furnace fuel: ${fuel?.itemId ?? "<null>"}`);
    fuelItems.add(fuel.itemId);
  }
  const lootKeys = new Set<string>(), lootBlocks = new Set<number>();
  for (const table of document.lootTables) {
    if (!table.key?.includes(":") || !blockIds.has(table.blockId) || lootKeys.has(table.key) || lootBlocks.has(table.blockId) ||
        !Array.isArray(table.pools)) throw new Error(`Invalid loot table: ${table.key}`);
    for (const pool of table.pools) {
      if (!Number.isInteger(pool.rolls) || pool.rolls <= 0 || pool.rolls > 64 || !Array.isArray(pool.entries) || pool.entries.length === 0)
        throw new Error(`Invalid loot pool: ${table.key}`);
      for (const entry of pool.entries)
        if (!knownItem(entry.itemId) || !Number.isInteger(entry.minCount) || !Number.isInteger(entry.maxCount) ||
            entry.minCount <= 0 || entry.maxCount < entry.minCount || entry.maxCount > 64 ||
            typeof entry.chance !== "number" || entry.chance < 0 || entry.chance > 1) throw new Error(`Invalid loot entry: ${table.key}`);
    }
    lootKeys.add(table.key); lootBlocks.add(table.blockId);
  }
  const hashSources = (sources: Buffer[]): string => {
    const digest = createHash("sha256");
    // Git may check out JSON with CRLF on Windows and LF on Linux.
    for (const content of sources) digest.update(content.toString("utf8").replace(/\r\n/g, "\n"));
    return digest.digest("hex");
  };
  const baseHash = hashSources([source, ...lootSources, ...worldgenSources, ...furnaceSources]);
  const hash = hashSources([source, ...recipeSources, ...lootSources, ...worldgenSources, ...furnaceSources]);
  return { document, furnaceRecipes, fuels, hash, baseHash };
}

const loaded = loadContent();
export const contentDocument = loaded.document;
export const contentHash = loaded.hash;
export const baseContentHash = loaded.baseHash;
export const furnaceRecipes = loaded.furnaceRecipes;
export const furnaceRecipesByInput = new Map(furnaceRecipes.map(recipe => [recipe.inputItemId, recipe]));
export const fuelsByItem = new Map(loaded.fuels.map(fuel => [fuel.itemId, fuel]));
export const blocksById = new Map(contentDocument.blocks.map(block => [block.id, block]));
export const itemsById = new Map(contentDocument.items.map(item => [item.id, item]));
export const recipesByKey = new Map(contentDocument.recipes.map(recipe => [recipe.key, recipe]));
export const lootTablesByBlockId = new Map(contentDocument.lootTables.map(table => [table.blockId, table]));
export function isKnownItem(itemId: number): boolean { return blocksById.has(itemId) || itemsById.has(itemId); }
export function maximumStackForItem(itemId: number): number { return itemsById.get(itemId)?.maxStack ?? (blocksById.has(itemId) ? 64 : 0); }
export function isValidBlockState(block: BlockContentDefinition, state: number): boolean {
  if (!Number.isInteger(state) || state < 0) return false;
  if (block.placement === "horizontal_facing") return state < 4;
  if (block.placement === "axis") return state < 3;
  return state === 0;
}
