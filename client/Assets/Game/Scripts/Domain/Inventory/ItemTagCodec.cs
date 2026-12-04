using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public static class ItemTagCodec
{
    public const int MaximumEncodedBytes = 64 * 1024;

    public static byte[] Encode(ItemComponents components)
    {
        if (components == null || components.Values.Count == 0) return Array.Empty<byte>();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        WriteTag(writer, ItemTagValue.Compound(components.Values));
        if (stream.Length > MaximumEncodedBytes) throw new InvalidDataException("Item components are too large");
        return stream.ToArray();
    }

    public static ItemComponents Decode(byte[] data, int offset, int length)
    {
        if (length == 0) return null;
        if (data == null || offset < 0 || length < 0 || length > MaximumEncodedBytes || offset + length > data.Length)
            throw new InvalidDataException("Invalid item component range");
        using var stream = new MemoryStream(data, offset, length, false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        ItemTagValue root = ReadTag(reader, 0, new Budget());
        if (root.Type != ItemTagType.Compound || stream.Position != stream.Length)
            throw new InvalidDataException("Invalid item component root");
        return new ItemComponents { Values = root.CompoundValue };
    }

    private sealed class Budget { public int Nodes; public int StringBytes; }

    private static void WriteTag(BinaryWriter writer, ItemTagValue tag)
    {
        if (tag == null) throw new InvalidDataException("Null item tag");
        writer.Write((byte)tag.Type);
        switch (tag.Type)
        {
            case ItemTagType.Byte: writer.Write(tag.ByteValue); break;
            case ItemTagType.Int: writer.Write(tag.IntValue); break;
            case ItemTagType.Long: writer.Write(tag.LongValue); break;
            case ItemTagType.Float: writer.Write(tag.FloatValue); break;
            case ItemTagType.Double: writer.Write(tag.DoubleValue); break;
            case ItemTagType.String: WriteString(writer, tag.StringValue); break;
            case ItemTagType.ByteArray:
                writer.Write((uint)(tag.ByteArrayValue?.Length ?? 0));
                if (tag.ByteArrayValue != null) writer.Write(tag.ByteArrayValue);
                break;
            case ItemTagType.IntArray:
                writer.Write((uint)(tag.IntArrayValue?.Length ?? 0));
                if (tag.IntArrayValue != null) foreach (int value in tag.IntArrayValue) writer.Write(value);
                break;
            case ItemTagType.List:
                writer.Write((byte)tag.ByteValue);
                writer.Write((uint)(tag.ListValue?.Count ?? 0));
                if (tag.ListValue != null) foreach (ItemTagValue child in tag.ListValue) WriteTag(writer, child);
                break;
            case ItemTagType.Compound:
                var keys = tag.CompoundValue == null
                    ? new List<string>()
                    : new List<string>(tag.CompoundValue.Keys);
                keys.Sort(StringComparer.Ordinal);
                if (keys.Count > ushort.MaxValue) throw new InvalidDataException("Too many compound entries");
                writer.Write((ushort)keys.Count);
                foreach (string key in keys) { WriteString(writer, key); WriteTag(writer, tag.CompoundValue[key]); }
                break;
            default: throw new InvalidDataException("Unknown item tag type");
        }
    }

    private static ItemTagValue ReadTag(BinaryReader reader, int depth, Budget budget)
    {
        if (depth > 16 || ++budget.Nodes > 512) throw new InvalidDataException("Item tag is too complex");
        ItemTagType type = (ItemTagType)reader.ReadByte();
        var tag = new ItemTagValue { Type = type };
        switch (type)
        {
            case ItemTagType.Byte: tag.ByteValue = reader.ReadSByte(); break;
            case ItemTagType.Int: tag.IntValue = reader.ReadInt32(); break;
            case ItemTagType.Long: tag.LongValue = reader.ReadInt64(); break;
            case ItemTagType.Float: tag.FloatValue = reader.ReadSingle(); break;
            case ItemTagType.Double: tag.DoubleValue = reader.ReadDouble(); break;
            case ItemTagType.String: tag.StringValue = ReadString(reader, budget); break;
            case ItemTagType.ByteArray:
                int byteCount = CheckedCount(reader.ReadUInt32(), 4096);
                tag.ByteArrayValue = reader.ReadBytes(byteCount);
                if (tag.ByteArrayValue.Length != byteCount) throw new EndOfStreamException();
                break;
            case ItemTagType.IntArray:
                tag.IntArrayValue = new int[CheckedCount(reader.ReadUInt32(), 4096)];
                for (int i = 0; i < tag.IntArrayValue.Length; i++) tag.IntArrayValue[i] = reader.ReadInt32();
                break;
            case ItemTagType.List:
                tag.ByteValue = (sbyte)reader.ReadByte();
                int listCount = CheckedCount(reader.ReadUInt32(), 4096);
                tag.ListValue = new List<ItemTagValue>(listCount);
                for (int i = 0; i < listCount; i++)
                {
                    ItemTagValue child = ReadTag(reader, depth + 1, budget);
                    if ((byte)child.Type != (byte)tag.ByteValue) throw new InvalidDataException("List element type mismatch");
                    tag.ListValue.Add(child);
                }
                break;
            case ItemTagType.Compound:
                int count = reader.ReadUInt16();
                tag.CompoundValue = new Dictionary<string, ItemTagValue>(count);
                for (int i = 0; i < count; i++)
                {
                    string key = ReadString(reader, budget);
                    if (tag.CompoundValue.ContainsKey(key)) throw new InvalidDataException("Duplicate compound key");
                    tag.CompoundValue.Add(key, ReadTag(reader, depth + 1, budget));
                }
                break;
            default: throw new InvalidDataException($"Unknown item tag type: {(byte)type}");
        }
        return tag;
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        if (bytes.Length > ushort.MaxValue) throw new InvalidDataException("Item tag string is too long");
        writer.Write((ushort)bytes.Length); writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader, Budget budget)
    {
        int length = reader.ReadUInt16();
        budget.StringBytes += length;
        if (budget.StringBytes > 8192) throw new InvalidDataException("Item tag strings are too large");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }

    private static int CheckedCount(uint value, int maximum)
    {
        if (value > maximum) throw new InvalidDataException("Item tag array is too large");
        return (int)value;
    }
}
