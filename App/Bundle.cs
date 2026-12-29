using System.Buffers.Binary;
using System.Text;
namespace ScreenFamiliars;

// Narrow read-only UnityFS reader for local Unity 6 bundles. Never follow archive paths.
sealed class Bundle
{
    sealed class Reader(byte[] source, int at = 0)
    {
        public int Pos = at;
        public ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || n > source.Length - Pos) throw new InvalidDataException("Truncated bundle");
            var bytes = source.AsSpan(Pos, n); Pos += n; return bytes;
        }
        public int BE() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
        public int Short() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        public int Long() => checked((int)BinaryPrimitives.ReadInt64BigEndian(Take(8)));
        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public int Offset() => checked((int)BinaryPrimitives.ReadInt64LittleEndian(Take(8)));
        public void Align(int n) => Take((n - Pos % n) % n);
        public string Z()
        {
            int len = source.AsSpan(Pos, Math.Min(4096, source.Length - Pos)).IndexOf((byte)0);
            if (len < 0) throw new InvalidDataException("Bad bundle name");
            string value = Encoding.UTF8.GetString(Take(len)); Take(1); return value;
        }
        public string Text(int max = 4096)
        {
            int n = Int(); if (n > max) throw new InvalidDataException("Oversized field");
            string value = Encoding.UTF8.GetString(Take(n)); Align(4); return value.TrimStart('\uFEFF');
        }
    }

    static int Length(ReadOnlySpan<byte> from, ref int i, int n)
    {
        if (n == 15) { int b; do { b = from[i++]; n = checked(n + b); } while (b == 255); }
        return n;
    }
    static void Unpack(int method, ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (method == 0 && input.Length == output.Length) { input.CopyTo(output); return; }
        if (method == 1) { Lzma.Decode(input, output); return; }
        if (method != 2 && method != 3) throw new InvalidDataException("Unsupported bundle compression");
        int i = 0, o = 0;
        while (i < input.Length)
        {
            byte token = input[i++];
            int n = Length(input, ref i, token >> 4);
            input.Slice(i, n).CopyTo(output[o..]); i += n; o += n;
            if (i == input.Length) break;
            int back = BinaryPrimitives.ReadUInt16LittleEndian(input[i..]); i += 2;
            n = checked(4 + Length(input, ref i, token & 15));
            if (back == 0 || back > o || n > output.Length - o) throw new InvalidDataException("Bad LZ4 reference");
            while (n > 0) { int chunk = Math.Min(n, back); output.Slice(o - back, chunk).CopyTo(output[o..]); o += chunk; n -= chunk; }
        }
        if (o != output.Length) throw new InvalidDataException("Short block");
    }
    readonly string file;
    readonly Dictionary<string, byte[]> text = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Func<bool, Texture>> pages = new(StringComparer.OrdinalIgnoreCase);
    public Bundle(string path)
    {
        file = path;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > 134217728) throw new InvalidDataException("Bundle size outside limits");
        byte[] source = new byte[stream.Length]; stream.ReadExactly(source);
        Reader r = new(source);
        if (r.Z() != "UnityFS" || r.BE() != 8) throw new InvalidDataException("Expected UnityFS 8");
        r.Z(); r.Z(); r.Long();
        int packed = r.BE(), raw = r.BE(), flags = r.BE(); r.Align(16);
        if (raw is < 16 or > 4194304) throw new InvalidDataException("Bad index size");
        byte[] index = new byte[raw];
        Unpack(flags & 63, (flags & 128) != 0 ? source.AsSpan(source.Length - packed) : r.Take(packed), index);
        if ((flags & 512) != 0) r.Align(16);
        var info = new Reader(index, 16);
        int count = info.BE(), total = 0;
        if (count is < 1 or > 32768) throw new InvalidDataException("Bad block count");
        var blocks = new (int Size, int Packed, int Kind)[count];
        for (int i = 0; i < count; i++)
        {
            blocks[i] = (info.BE(), info.BE(), info.Short() & 63);
            total = checked(total + blocks[i].Size);
            if (total > 192 << 20 || blocks[i].Size < 0) throw new InvalidDataException("Bundle too large");
        }
        var data = new byte[total]; int at = 0;
        foreach (var b in blocks) { Unpack(b.Kind, r.Take(b.Packed), data.AsSpan(at, b.Size)); at += b.Size; }
        var resources = new Dictionary<string, (int Start, int Size)>();
        var metadata = new List<int>();
        int nodes = info.BE();
        if (nodes is < 1 or > 512) throw new InvalidDataException("Bad file count");
        for (int i = 0; i < nodes; i++)
        {
            int start = info.Long(), size = info.Long(), type = info.BE(); string name = info.Z();
            if (start < 0 || size < 0 || size > data.Length - start) throw new InvalidDataException("Bad file extent");
            if ((type & 4) != 0) metadata.Add(start); else resources[name] = (start, size);
        }
        foreach (int start in metadata) ReadFile(data, start, resources);
    }

    void ReadFile(byte[] data, int start, Dictionary<string, (int Start, int Size)> resources)
    {
        Reader r = new(data, start + 8);
        if (r.BE() != 22) throw new InvalidDataException("Unsupported serialized file");
        r.Take(20); int first = checked(start + r.Long()); r.Take(8);
        r.Z(); r.Int(); bool tree = r.Take(1)[0] != 0;
        int count = r.Int(); if (count is < 1 or > 8192) throw new InvalidDataException("Bad type count");
        int[] ids = new int[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = r.Int(); r.Take(3); r.Take(ids[i] == 114 ? 32 : 16);
            if (tree)
            {
                int nodes = r.Int(), chars = r.Int();
                r.Take(checked(nodes * 32 + chars)); r.Take(checked(r.Int() * 4));
            }
        }
        count = r.Int(); if (count is < 0 or > 100000) throw new InvalidDataException("Too many objects");
        for (int i = 0; i < count; i++)
        {
            r.Align(4); r.Take(8); int pos = checked(first + r.Offset()); int size = r.Int(), kind = ids[r.Int()];
            if (kind != 49 && kind != 28) continue;
            if (pos < 0 || size < 0 || size > data.Length - pos) throw new InvalidDataException("Bad object extent");
            Reader obj = new(data, pos); string name = obj.Text();
            if (kind == 49) { int n = obj.Int(); if (n < 0 || n > 16 << 20) throw new InvalidDataException("Bad text asset"); text[name] = obj.Take(n).ToArray(); continue; }
            obj.Take(4); int w = obj.Int(), h = obj.Int(); obj.Take(8); int format = obj.Int();
            obj.Take(64); int bytes = obj.Int(); int offset = obj.Pos;
            if (bytes == 0)
            {
                int within = obj.Offset(); bytes = obj.Int(); string entry = obj.Text().Split('/').Last();
                if (!resources.TryGetValue(entry, out var resource) || within < 0 || bytes < 0 || bytes > resource.Size - within) continue;
                offset = checked(resource.Start + within);
            }
            pages[name] = pma => Pixels.Decode(w, h, format, data.AsSpan(offset, bytes), pma);
        }
    }

    public string[] Models => text.Where(p => p.Key.EndsWith(".skel", StringComparison.OrdinalIgnoreCase) || p.Value.AsSpan().IndexOf("\"bones\""u8) >= 0)
        .Select(p => p.Key).Where(n => !n.Contains("vfx", StringComparison.OrdinalIgnoreCase) && !n.Contains("BasicAttack", StringComparison.OrdinalIgnoreCase)).Order().ToArray();
    public static bool RequiresNative(string name) => name.EndsWith(".skel", StringComparison.OrdinalIgnoreCase);

    public Player Load(string name, bool? native = null)
    {
        var atlases = text.Keys.Where(k => k.EndsWith(".atlas", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (!text.TryGetValue(name.Replace(".skel", "", StringComparison.OrdinalIgnoreCase) + ".atlas", out var atlas))
        {
            var choices = atlases.Where(k => !Models.Any(m => string.Equals(m + ".atlas", k, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (atlases.Length != 1 && choices.Length != 1) throw new InvalidDataException("No matching atlas");
            atlas = text[atlases.Length == 1 ? atlases[0] : choices[0]];
        }
        string atlasText = Encoding.UTF8.GetString(atlas).TrimStart('\uFEFF');
        Texture Get(string file, bool pma, int remaining)
        {
            if (!pages.TryGetValue(Path.GetFileNameWithoutExtension(file), out var load)) throw new InvalidDataException("Missing texture page");
            var page = load(pma);
            if (page.Width * page.Height > remaining) throw new InvalidDataException("Oversized atlas");
            return page;
        }
        bool binary = RequiresNative(name);
        Player Local() => new JsonPlayer(new SpineScene(Encoding.UTF8.GetString(text[name]).TrimStart('\uFEFF'), new SpineAtlas(atlasText, Get)));
        if (native == false)
        {
            if (binary) throw new InvalidDataException("Binary animations require native render.");
            return Local();
        }
        // JSON exports also use weighted deform, path and transform constraints.
        // Evaluate them with the same verified runtime as the binary exports.
        try { return new InstalledPlayer(file, text[name], atlasText, Get, binary); }
        catch (InvalidDataException) when (!binary && native == null) { return Local(); }
    }
}
