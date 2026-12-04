import { CompoundTag, ItemTag, validateItemComponents } from "./item-tags";

const TYPES: Record<ItemTag["type"], number> = {
  byte: 1, int: 3, long: 4, float: 5, double: 6, byte_array: 7,
  string: 8, list: 9, compound: 10, int_array: 11,
};
const NAMES = new Map(Object.entries(TYPES).map(([name, id]) => [id, name as ItemTag["type"]]));
const MAX_COMPONENT_BYTES = 64 * 1024;

export function encodeItemComponents(components?: CompoundTag): Buffer {
  if (components === undefined) return Buffer.alloc(0);
  const validated = validateItemComponents(components)!;
  const encoded = encodeTag(validated);
  if (encoded.length > MAX_COMPONENT_BYTES) throw new Error("Encoded item components are too large");
  return encoded;
}

export function decodeItemComponents(data: Buffer): CompoundTag | undefined {
  if (data.length === 0) return undefined;
  if (data.length > MAX_COMPONENT_BYTES) throw new Error("Encoded item components are too large");
  const cursor = { offset: 0 };
  const tag = decodeTag(data, cursor);
  if (cursor.offset !== data.length) throw new Error("Trailing item component bytes");
  return validateItemComponents(tag);
}

function encodeTag(tag: ItemTag): Buffer {
  const type = Buffer.from([TYPES[tag.type]]);
  switch (tag.type) {
    case "byte": { const value = Buffer.allocUnsafe(1); value.writeInt8(tag.value); return Buffer.concat([type, value]); }
    case "int": { const value = Buffer.allocUnsafe(4); value.writeInt32LE(tag.value); return Buffer.concat([type, value]); }
    case "long": { const value = Buffer.allocUnsafe(8); value.writeBigInt64LE(BigInt(tag.value)); return Buffer.concat([type, value]); }
    case "float": { const value = Buffer.allocUnsafe(4); value.writeFloatLE(tag.value); return Buffer.concat([type, value]); }
    case "double": { const value = Buffer.allocUnsafe(8); value.writeDoubleLE(tag.value); return Buffer.concat([type, value]); }
    case "string": return Buffer.concat([type, encodeString(tag.value)]);
    case "byte_array": { const bytes = Buffer.from(tag.value, "base64"); return Buffer.concat([type, length32(bytes.length), bytes]); }
    case "int_array": {
      const values = Buffer.allocUnsafe(tag.value.length * 4);
      tag.value.forEach((value, index) => values.writeInt32LE(value, index * 4));
      return Buffer.concat([type, length32(tag.value.length), values]);
    }
    case "list": return Buffer.concat([type, Buffer.from([TYPES[tag.elementType]]), length32(tag.value.length), ...tag.value.map(encodeTag)]);
    case "compound": {
      const entries = Object.keys(tag.value).sort().map(key => Buffer.concat([encodeString(key), encodeTag(tag.value[key])]));
      return Buffer.concat([type, length16(entries.length), ...entries]);
    }
  }
}

function decodeTag(data: Buffer, cursor: { offset: number }): ItemTag {
  const typeId = readUInt8(data, cursor);
  const type = NAMES.get(typeId);
  if (type === undefined) throw new Error(`Unknown item tag type: ${typeId}`);
  switch (type) {
    case "byte": return { type, value: readInt8(data, cursor) };
    case "int": return { type, value: readInt32(data, cursor) };
    case "long": return { type, value: readInt64(data, cursor).toString() };
    case "float": return { type, value: readFloat(data, cursor) };
    case "double": return { type, value: readDouble(data, cursor) };
    case "string": return { type, value: readString(data, cursor) };
    case "byte_array": return { type, value: readBytes(data, cursor, readUInt32(data, cursor)).toString("base64") };
    case "int_array": {
      const count = readUInt32(data, cursor); const value: number[] = [];
      for (let index = 0; index < count; index++) value.push(readInt32(data, cursor));
      return { type, value };
    }
    case "list": {
      const elementTypeId = readUInt8(data, cursor), elementType = NAMES.get(elementTypeId);
      if (elementType === undefined) throw new Error("Unknown list element type");
      const count = readUInt32(data, cursor), value: ItemTag[] = [];
      for (let index = 0; index < count; index++) value.push(decodeTag(data, cursor));
      if (value.some(child => child.type !== elementType)) throw new Error("List element type mismatch");
      return { type, elementType, value };
    }
    case "compound": {
      const count = readUInt16(data, cursor), value: Record<string, ItemTag> = {};
      for (let index = 0; index < count; index++) {
        const key = readString(data, cursor);
        if (Object.prototype.hasOwnProperty.call(value, key)) throw new Error("Duplicate compound key");
        value[key] = decodeTag(data, cursor);
      }
      return { type, value };
    }
  }
}

function encodeString(value: string): Buffer { const bytes = Buffer.from(value, "utf8"); return Buffer.concat([length16(bytes.length), bytes]); }
function length16(value: number): Buffer { if (value > 0xffff) throw new Error("Length overflow"); const b = Buffer.allocUnsafe(2); b.writeUInt16LE(value); return b; }
function length32(value: number): Buffer { const b = Buffer.allocUnsafe(4); b.writeUInt32LE(value); return b; }
function need(data: Buffer, cursor: { offset: number }, count: number): void { if (count < 0 || cursor.offset + count > data.length) throw new Error("Truncated item components"); }
function readBytes(data: Buffer, cursor: { offset: number }, count: number): Buffer { need(data, cursor, count); const value = data.subarray(cursor.offset, cursor.offset + count); cursor.offset += count; return value; }
function readUInt8(data: Buffer, c: { offset: number }): number { need(data, c, 1); return data.readUInt8(c.offset++); }
function readInt8(data: Buffer, c: { offset: number }): number { need(data, c, 1); return data.readInt8(c.offset++); }
function readUInt16(data: Buffer, c: { offset: number }): number { need(data, c, 2); const v=data.readUInt16LE(c.offset); c.offset+=2; return v; }
function readUInt32(data: Buffer, c: { offset: number }): number { need(data, c, 4); const v=data.readUInt32LE(c.offset); c.offset+=4; return v; }
function readInt32(data: Buffer, c: { offset: number }): number { need(data, c, 4); const v=data.readInt32LE(c.offset); c.offset+=4; return v; }
function readInt64(data: Buffer, c: { offset: number }): bigint { need(data, c, 8); const v=data.readBigInt64LE(c.offset); c.offset+=8; return v; }
function readFloat(data: Buffer, c: { offset: number }): number { need(data, c, 4); const v=data.readFloatLE(c.offset); c.offset+=4; return v; }
function readDouble(data: Buffer, c: { offset: number }): number { need(data, c, 8); const v=data.readDoubleLE(c.offset); c.offset+=8; return v; }
function readString(data: Buffer, c: { offset: number }): string { return readBytes(data, c, readUInt16(data,c)).toString("utf8"); }
