using System.Buffers.Binary;
using System.Text;

namespace Tealauncher.Core;

public abstract class NbtTag
{
    public abstract byte TypeId { get; }
}

public sealed class NbtValue(byte typeId, object value) : NbtTag
{
    public override byte TypeId { get; } = typeId;
    public object Value { get; set; } = value;
}

public sealed class NbtList(byte elementType) : NbtTag
{
    public override byte TypeId => 9;
    public byte ElementType { get; set; } = elementType;
    public List<NbtTag> Items { get; } = [];
}

public sealed class NbtCompound : NbtTag
{
    public override byte TypeId => 10;
    public List<KeyValuePair<string, NbtTag>> Entries { get; } = [];

    public NbtTag? this[string key]
    {
        get => Entries.FirstOrDefault(e => e.Key == key).Value;
        set
        {
            var i = Entries.FindIndex(e => e.Key == key);
            if (value == null)
            {
                if (i >= 0) Entries.RemoveAt(i);
            }
            else if (i >= 0) Entries[i] = new(key, value);
            else Entries.Add(new(key, value));
        }
    }

    public string? GetString(string key) => this[key] is NbtValue { TypeId: 8, Value: string s } ? s : null;
    public void SetString(string key, string value) => this[key] = new NbtValue(8, value);
    public void SetByte(string key, byte value) => this[key] = new NbtValue(1, value);
}

public static class Nbt
{
    public static NbtCompound ReadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static NbtCompound Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        var type = reader.ReadByte();
        if (type != 10) throw new InvalidDataException("NBT root is not a compound");
        ReadString(reader);
        return (NbtCompound)ReadPayload(reader, 10);
    }

    public static void WriteFile(string path, NbtCompound root)
    {
        var tmp = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(tmp)))
        {
            writer.Write((byte)10);
            WriteString(writer, "");
            WritePayload(writer, root);
        }
        File.Move(tmp, path, true);
    }

    static NbtTag ReadPayload(BinaryReader r, byte type)
    {
        switch (type)
        {
            case 1: return new NbtValue(1, r.ReadByte());
            case 2: return new NbtValue(2, BinaryPrimitives.ReadInt16BigEndian(r.ReadBytes(2)));
            case 3: return new NbtValue(3, BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4)));
            case 4: return new NbtValue(4, BinaryPrimitives.ReadInt64BigEndian(r.ReadBytes(8)));
            case 5: return new NbtValue(5, BinaryPrimitives.ReadSingleBigEndian(r.ReadBytes(4)));
            case 6: return new NbtValue(6, BinaryPrimitives.ReadDoubleBigEndian(r.ReadBytes(8)));
            case 7:
            {
                var len = BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));
                return new NbtValue(7, r.ReadBytes(len));
            }
            case 8: return new NbtValue(8, ReadString(r));
            case 9:
            {
                var elementType = r.ReadByte();
                var len = BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));
                var list = new NbtList(elementType);
                for (var i = 0; i < len; i++) list.Items.Add(ReadPayload(r, elementType));
                return list;
            }
            case 10:
            {
                var compound = new NbtCompound();
                while (true)
                {
                    var t = r.ReadByte();
                    if (t == 0) break;
                    var name = ReadString(r);
                    compound.Entries.Add(new(name, ReadPayload(r, t)));
                }
                return compound;
            }
            case 11:
            {
                var len = BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));
                var arr = new int[len];
                for (var i = 0; i < len; i++) arr[i] = BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));
                return new NbtValue(11, arr);
            }
            case 12:
            {
                var len = BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));
                var arr = new long[len];
                for (var i = 0; i < len; i++) arr[i] = BinaryPrimitives.ReadInt64BigEndian(r.ReadBytes(8));
                return new NbtValue(12, arr);
            }
            default: throw new InvalidDataException("Unknown NBT tag " + type);
        }
    }

    static void WritePayload(BinaryWriter w, NbtTag tag)
    {
        Span<byte> buf = stackalloc byte[8];
        switch (tag)
        {
            case NbtCompound c:
                foreach (var (name, child) in c.Entries)
                {
                    w.Write(child.TypeId);
                    WriteString(w, name);
                    WritePayload(w, child);
                }
                w.Write((byte)0);
                break;
            case NbtList l:
                w.Write(l.Items.Count == 0 ? l.ElementType : l.Items[0].TypeId);
                BinaryPrimitives.WriteInt32BigEndian(buf, l.Items.Count);
                w.Write(buf[..4]);
                foreach (var item in l.Items) WritePayload(w, item);
                break;
            case NbtValue v:
                switch (v.TypeId)
                {
                    case 1: w.Write(Convert.ToByte(v.Value)); break;
                    case 2: BinaryPrimitives.WriteInt16BigEndian(buf, (short)v.Value); w.Write(buf[..2]); break;
                    case 3: BinaryPrimitives.WriteInt32BigEndian(buf, (int)v.Value); w.Write(buf[..4]); break;
                    case 4: BinaryPrimitives.WriteInt64BigEndian(buf, (long)v.Value); w.Write(buf[..8]); break;
                    case 5: BinaryPrimitives.WriteSingleBigEndian(buf, (float)v.Value); w.Write(buf[..4]); break;
                    case 6: BinaryPrimitives.WriteDoubleBigEndian(buf, (double)v.Value); w.Write(buf[..8]); break;
                    case 7:
                        var bytes = (byte[])v.Value;
                        BinaryPrimitives.WriteInt32BigEndian(buf, bytes.Length);
                        w.Write(buf[..4]);
                        w.Write(bytes);
                        break;
                    case 8: WriteString(w, (string)v.Value); break;
                    case 11:
                        var ints = (int[])v.Value;
                        BinaryPrimitives.WriteInt32BigEndian(buf, ints.Length);
                        w.Write(buf[..4]);
                        foreach (var i in ints) { BinaryPrimitives.WriteInt32BigEndian(buf, i); w.Write(buf[..4]); }
                        break;
                    case 12:
                        var longs = (long[])v.Value;
                        BinaryPrimitives.WriteInt32BigEndian(buf, longs.Length);
                        w.Write(buf[..4]);
                        foreach (var l in longs) { BinaryPrimitives.WriteInt64BigEndian(buf, l); w.Write(buf[..8]); }
                        break;
                }
                break;
        }
    }

    static string ReadString(BinaryReader r)
    {
        var len = BinaryPrimitives.ReadUInt16BigEndian(r.ReadBytes(2));
        return Encoding.UTF8.GetString(r.ReadBytes(len));
    }

    static void WriteString(BinaryWriter w, string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        Span<byte> len = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)bytes.Length);
        w.Write(len);
        w.Write(bytes);
    }
}
