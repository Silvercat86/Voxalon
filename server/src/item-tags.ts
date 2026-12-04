export type ItemTag =
  | { type: "byte"; value: number }
  | { type: "int"; value: number }
  | { type: "long"; value: string }
  | { type: "float"; value: number }
  | { type: "double"; value: number }
  | { type: "string"; value: string }
  | { type: "byte_array"; value: string }
  | { type: "int_array"; value: number[] }
  | { type: "list"; elementType: ItemTag["type"]; value: ItemTag[] }
  | CompoundTag;

export interface CompoundTag {
  type: "compound";
  value: Record<string, ItemTag>;
}

export interface TagLimits {
  maximumDepth: number;
  maximumNodes: number;
  maximumStringBytes: number;
  maximumArrayLength: number;
}

export const DEFAULT_TAG_LIMITS: TagLimits = {
  maximumDepth: 16,
  maximumNodes: 512,
  maximumStringBytes: 8192,
  maximumArrayLength: 4096,
};

const componentKeyPattern = /^[a-z0-9_.-]+:[a-z0-9_./-]+$/;

export function validateItemComponents(value: unknown, limits = DEFAULT_TAG_LIMITS): CompoundTag | undefined {
  if (value === undefined) return undefined;
  const budget = { nodes: 0, stringBytes: 0 };
  const root = validateTag(value, 0, budget, limits);
  if (root.type !== "compound") throw new Error("Item components must be a compound tag");
  for (const key of Object.keys(root.value)) {
    if (!componentKeyPattern.test(key)) throw new Error(`Item component key must be namespaced: ${key}`);
  }
  return root;
}

export function cloneItemComponents(value?: CompoundTag): CompoundTag | undefined {
  return value === undefined ? undefined : validateItemComponents(JSON.parse(JSON.stringify(value)));
}

export function hasEnchantmentGlint(components?: CompoundTag): boolean {
  const hasEntries = (tag: ItemTag | undefined): boolean => {
    if (tag?.type === "list") return tag.value.length > 0;
    if (tag?.type !== "compound") return false;
    if (tag.value.levels !== undefined) return hasEntries(tag.value.levels);
    return Object.keys(tag.value).some(key => key !== "show_in_tooltip");
  };
  return hasEntries(components?.value["game:enchantments"]) ||
    hasEntries(components?.value["minecraft:enchantments"]);
}

export function itemComponentsEqual(left?: CompoundTag, right?: CompoundTag): boolean {
  if (left === undefined || right === undefined) return left === right;
  return canonicalTag(left) === canonicalTag(right);
}

export function canonicalTag(tag: ItemTag): string {
  switch (tag.type) {
    case "compound": {
      const entries = Object.keys(tag.value).sort().map(key => `${JSON.stringify(key)}:${canonicalTag(tag.value[key])}`);
      return `c{${entries.join(",")}}`;
    }
    case "list": return `l:${tag.elementType}[${tag.value.map(canonicalTag).join(",")}]`;
    case "int_array": return `ia[${tag.value.join(",")}]`;
    default: return `${tag.type}:${JSON.stringify(tag.value)}`;
  }
}

function validateTag(value: unknown, depth: number, budget: { nodes: number; stringBytes: number }, limits: TagLimits): ItemTag {
  if (depth > limits.maximumDepth || ++budget.nodes > limits.maximumNodes || typeof value !== "object" || value === null)
    throw new Error("Invalid or oversized item tag");
  const tag = value as Record<string, unknown>;
  const type = tag.type;
  switch (type) {
    case "byte": return { type, value: integer(tag.value, -128, 127) };
    case "int": return { type, value: integer(tag.value, -2147483648, 2147483647) };
    case "long": {
      if (typeof tag.value !== "string" || !/^-?\d+$/.test(tag.value)) throw new Error("Invalid long tag");
      BigInt(tag.value); return { type, value: tag.value };
    }
    case "float":
    case "double": return { type, value: finite(tag.value) };
    case "string": return { type, value: checkedString(tag.value, budget, limits) };
    case "byte_array": {
      const encoded = checkedString(tag.value, budget, limits);
      const bytes = Buffer.from(encoded, "base64");
      if (bytes.length > limits.maximumArrayLength || bytes.toString("base64") !== encoded) throw new Error("Invalid byte array tag");
      return { type, value: encoded };
    }
    case "int_array": {
      if (!Array.isArray(tag.value) || tag.value.length > limits.maximumArrayLength) throw new Error("Invalid int array tag");
      return { type, value: tag.value.map(value => integer(value, -2147483648, 2147483647)) };
    }
    case "list": {
      if (!Array.isArray(tag.value) || tag.value.length > limits.maximumArrayLength || typeof tag.elementType !== "string")
        throw new Error("Invalid list tag");
      const children = tag.value.map(child => validateTag(child, depth + 1, budget, limits));
      if (children.some(child => child.type !== tag.elementType)) throw new Error("NBT lists must contain one tag type");
      return { type, elementType: tag.elementType as ItemTag["type"], value: children };
    }
    case "compound": {
      if (typeof tag.value !== "object" || tag.value === null || Array.isArray(tag.value)) throw new Error("Invalid compound tag");
      const result: Record<string, ItemTag> = {};
      for (const [key, child] of Object.entries(tag.value)) {
        checkedString(key, budget, limits);
        result[key] = validateTag(child, depth + 1, budget, limits);
      }
      return { type, value: result };
    }
    default: throw new Error(`Unknown item tag type: ${String(type)}`);
  }
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isInteger(value) || (value as number) < minimum || (value as number) > maximum) throw new Error("Invalid integer tag");
  return value as number;
}

function finite(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) throw new Error("Invalid numeric tag");
  return value;
}

function checkedString(value: unknown, budget: { stringBytes: number }, limits: TagLimits): string {
  if (typeof value !== "string") throw new Error("Invalid string tag");
  budget.stringBytes += Buffer.byteLength(value, "utf8");
  if (budget.stringBytes > limits.maximumStringBytes) throw new Error("Item tag strings are too large");
  return value;
}
