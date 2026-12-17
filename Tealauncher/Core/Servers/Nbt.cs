using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Tealauncher.Core.Servers;

public static class Nbt
{
    public static string? LastError { get; private set; }

    public static Dictionary<string, object?>? ReadFile(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var gz = new GZipStream(file, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            var r = new BinaryReader(new MemoryStream(ms.ToArray()));
            if (r.ReadByte() != 10) return null;
            ReadString(r);
            return ReadPayload(r, 10, 0) as Dictionary<string, object?>;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static short I16(BinaryReader r)
    {
        var b = r.ReadBytes(2);
        return (short)(b[0] << 8 | b[1]);
    }

    static int I32(BinaryReader r)
    {
        var b = r.ReadBytes(4);
        return b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3];
    }

    static long I64(BinaryReader r) => (long)(uint)I32(r) << 32 | (uint)I32(r);

    static string ReadString(BinaryReader r)
    {
        var len = (ushort)I16(r);
        return Encoding.UTF8.GetString(r.ReadBytes(len));
    }

    static object? ReadPayload(BinaryReader r, byte type, int depth)
    {
        if (depth > 64) throw new InvalidDataException("nbt depth");
        switch (type)
        {
            case 1: return (double)(sbyte)r.ReadByte();
            case 2: return (double)I16(r);
            case 3: return (double)I32(r);
            case 4: return (double)I64(r);
            case 5: return (double)BitConverter.Int32BitsToSingle(I32(r));
            case 6: return BitConverter.Int64BitsToDouble(I64(r));
            case 7:
            {
                var n = I32(r);
                return r.ReadBytes(n).Select(b => (object?)(double)(sbyte)b).ToList();
            }
            case 8: return ReadString(r);
            case 9:
            {
                var inner = r.ReadByte();
                var n = I32(r);
                var list = new List<object?>(Math.Max(0, Math.Min(n, 4096)));
                for (var i = 0; i < n; i++) list.Add(ReadPayload(r, inner, depth + 1));
                return list;
            }
            case 10:
            {
                var map = new Dictionary<string, object?>();
                while (true)
                {
                    var t = r.ReadByte();
                    if (t == 0) return map;
                    var name = ReadString(r);
                    map[name] = ReadPayload(r, t, depth + 1);
                }
            }
            case 11:
            {
                var n = I32(r);
                var list = new List<object?>();
                for (var i = 0; i < n; i++) list.Add((double)I32(r));
                return list;
            }
            case 12:
            {
                var n = I32(r);
                var list = new List<object?>();
                for (var i = 0; i < n; i++) list.Add((double)I64(r));
                return list;
            }
            default: throw new InvalidDataException("nbt type " + type);
        }
    }

    public static Dictionary<string, object?>? ParseSnbt(string text)
    {
        try
        {
            var p = new SnbtParser(text);
            return p.Value(0) as Dictionary<string, object?>;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            return null;
        }
    }

    sealed class SnbtParser(string s)
    {
        int _i;

        void Ws()
        {
            while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++;
        }

        char Peek()
        {
            Ws();
            return _i < s.Length ? s[_i] : '\0';
        }

        void Expect(char c)
        {
            if (Peek() != c) throw new FormatException($"expected {c} at {_i}");
            _i++;
        }

        public object? Value(int depth)
        {
            if (depth > 64) throw new FormatException("depth");
            var c = Peek();
            if (c == '{') return Compound(depth);
            if (c == '[') return List(depth);
            if (c is '"' or '\'') return Quoted();
            return Scalar(Bare());
        }

        Dictionary<string, object?> Compound(int depth)
        {
            Expect('{');
            var map = new Dictionary<string, object?>();
            if (Peek() == '}')
            {
                _i++;
                return map;
            }
            while (true)
            {
                var key = Peek() is '"' or '\'' ? Quoted() : Bare();
                Expect(':');
                map[key] = Value(depth + 1);
                var n = Peek();
                _i++;
                if (n == '}') return map;
                if (n != ',') throw new FormatException("compound at " + _i);
            }
        }

        List<object?> List(int depth)
        {
            Expect('[');
            var list = new List<object?>();
            Ws();
            if (_i + 1 < s.Length && s[_i + 1] == ';' && s[_i] is 'B' or 'I' or 'L') _i += 2;
            if (Peek() == ']')
            {
                _i++;
                return list;
            }
            while (true)
            {
                list.Add(Value(depth + 1));
                var n = Peek();
                _i++;
                if (n == ']') return list;
                if (n != ',') throw new FormatException("list at " + _i);
            }
        }

        string Quoted()
        {
            var q = s[_i++];
            var sb = new StringBuilder();
            while (_i < s.Length && s[_i] != q)
            {
                if (s[_i] == '\\' && _i + 1 < s.Length) _i++;
                sb.Append(s[_i++]);
            }
            _i++;
            return sb.ToString();
        }

        string Bare()
        {
            Ws();
            var start = _i;
            while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] is '_' or '-' or '.' or '+')) _i++;
            if (_i == start) throw new FormatException("token at " + _i);
            return s[start.._i];
        }

        static object? Scalar(string token)
        {
            if (token is "true") return 1d;
            if (token is "false") return 0d;
            var t = token;
            if (t.Length > 1 && "bBsSlLfFdD".Contains(t[^1])) t = t[..^1];
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : token;
        }
    }

    public static double Num(this Dictionary<string, object?>? map, string key, double fallback = 0) =>
        map != null && map.TryGetValue(key, out var v) && v is double d ? d : fallback;

    public static string? Text(this Dictionary<string, object?>? map, string key) =>
        map != null && map.TryGetValue(key, out var v) ? v as string : null;

    public static Dictionary<string, object?>? Map(this Dictionary<string, object?>? map, string key) =>
        map != null && map.TryGetValue(key, out var v) ? v as Dictionary<string, object?> : null;

    public static List<object?>? Items(this Dictionary<string, object?>? map, string key) =>
        map != null && map.TryGetValue(key, out var v) ? v as List<object?> : null;
}
