namespace ScreenFamiliars;

// Raw LZMA1 blocks with Unity's usual lc=3, lp=0, pb=2. Use the bounded
// destination as the history window, never allocate from the dictionary field.
ref struct Lzma
{
    uint range, code;
    ReadOnlySpan<byte> input;
    static ushort[] Table(int n) { var p = new ushort[n]; Array.Fill(p, (ushort)1024); return p; }
    byte Next() { var b = input[0]; input = input[1..]; return b; }
    int Bit(ushort[] p, int i)
    {
        int prob = p[i]; uint bound = (range >> 11) * (uint)prob;
        bool one = code >= bound;
        if (one) { range -= bound; code -= bound; prob -= prob >> 5; }
        else { range = bound; prob += (2048 - prob) >> 5; }
        p[i] = (ushort)prob;
        if (range < 1 << 24) { range <<= 8; code = code << 8 | Next(); }
        return one ? 1 : 0;
    }
    int Tree(ushort[] p, int at, int n, bool reverse = false)
    {
        int node = 1, bits = 0;
        for (int i = 0; i < n; i++) { int v = Bit(p, at + node); node = node * 2 + v; bits |= v << i; }
        return reverse ? bits : node - (1 << n);
    }
    int Length(ushort[] p, int pos) => Bit(p, 0) == 0 ? 2 + Tree(p, 2 + pos * 8, 3) :
        Bit(p, 1) == 0 ? 10 + Tree(p, 34 + pos * 8, 3) : 18 + Tree(p, 66, 8);
    int Literal(ushort[] p, int prev, int match)
    {
        int node = 1, at = (prev >> 5) * 768;
        while (node < 256)
        {
            int bit = match < 0 ? -1 : (match >> 7) & 1;
            int v = Bit(p, at + node + ((bit + 1) << 8));
            if (bit != v) match = -1; else match = (match << 1) & 255;
            node = 2 * node + v;
        }
        return node - 256;
    }
    static InvalidDataException Invalid() => new("Invalid or unsupported LZMA block");
    public static void Decode(ReadOnlySpan<byte> input, Span<byte> dest)
    {
        if (input.Length < 10 || input[0] != 0x5d || input[5] != 0) throw Invalid();
        var r = new Lzma { range = uint.MaxValue, input = input[6..] };
        for (int j = 0; j < 4; j++) r.code = r.code << 8 | r.Next();
        var lit = Table(6144); var match = Table(48); var rep = Table(48); var small = Table(48);
        var length = Table(322); var repeat = Table(322); var slots = Table(256); var extra = Table(128); var align = Table(16);
        int a = 1, b = 1, c = 1, d = 1, state = 0, i = 0;
        while (i < dest.Length)
        {
            int pos = i & 3, m = state * 4 + pos;
            if (r.Bit(match, m) == 0)
            {
                dest[i] = (byte)r.Literal(lit, i == 0 ? 0 : dest[i - 1], state < 7 ? -1 : dest[i - a]); i++;
                state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                continue;
            }
            int n;
            if (r.Bit(rep, state) == 0)
            {
                n = r.Length(length, pos); state = state < 7 ? 7 : 10;
                int slot = r.Tree(slots, 64 * Math.Min(3, n - 2), 6), distance = slot;
                if (slot >= 4)
                {
                    int bits = (slot >> 1) - 1;
                    distance = (2 + (slot & 1)) << bits;
                    if (slot < 14) distance += r.Tree(extra, distance - slot - 1, bits, true);
                    else
                    {
                        for (int j = bits - 1; j >= 4; j--)
                        {
                            r.range >>= 1;
                            if (r.code >= r.range) { r.code -= r.range; distance |= 1 << j; }
                            if (r.range < 1 << 24) { r.range <<= 8; r.code = r.code << 8 | r.Next(); }
                        }
                        distance |= r.Tree(align, 0, 4, true);
                    }
                }
                d = c; c = b; b = a; a = distance + 1;
            }
            else
            {
                bool single = false;
                if (r.Bit(rep, 12 + state) == 0) single = r.Bit(small, m) == 0;
                else
                {
                    int old;
                    if (r.Bit(rep, 24 + state) == 0) old = b;
                    else
                    {
                        if (r.Bit(rep, 36 + state) == 0) old = c;
                        else { old = d; d = c; }
                        c = b;
                    }
                    b = a; a = old;
                }
                n = single ? 1 : r.Length(repeat, pos);
                state = state >= 7 ? 11 : single ? 9 : 8;
            }
            if (a <= 0 || a > i || n > dest.Length - i) throw Invalid();
            while (n-- > 0) { dest[i] = dest[i - a]; i++; }
        }
    }
}
