using System.Formats.Nrbf;
using System.Text;
namespace ScreenFamiliars;

sealed record Ownership(HashSet<int> Characters, HashSet<int> Skins)
{
    public static Ownership Read(string id, string path)
    {
        // Take a bounded snapshot. Never deserialize game classes or invoke save callbacks.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length is < 16 or > 16777216) throw new InvalidDataException("Unexpected save size.");
        byte[] data = new byte[file.Length]; file.ReadExactly(data);
        if (id == "HornyVilla") return new MpSave(data).Read();
        using var memory = new MemoryStream(data, false);
        if (id == "SlutSquad")
        {
            if (!data.AsSpan().StartsWith("2SV1"u8)) throw new InvalidDataException("Unsupported save header.");
            memory.Position = 12;
        }
        NrbfDecoder.Decode(memory, out var records);
        var record = records.Values.OfType<ClassRecord>().Single(x =>
            x.TypeName.FullName == "GreenT.HornyScapes.Characters.CharacterManagerState+Memento");
        var ids = (SZArrayRecord<int>?)record.GetArrayRecord("unlockedCharacterIDs");
        if (ids == null || ids.Lengths[0] > 100000) throw new InvalidDataException("Unexpected character list.");
        return new(ids.GetArray().ToHashSet(), []);
    }

    // Traverse MessagePack by its wire types, retaining only the two ownership records.
    sealed class MpSave(byte[] bytes)
    {
        int pos;
        HashSet<int>? characters, skins;
        ReadOnlySpan<byte> Take(int length)
        {
            if (length < 0 || length > bytes.Length - pos) throw new InvalidDataException("Truncated save.");
            var slice = bytes.AsSpan(pos, length); pos += length; return slice;
        }
        int Number(int size)
        {
            int n = 0; foreach (var b in Take(size)) n = checked(n * 256 + b); return n;
        }
        string? Visit(int depth, HashSet<int>? values = null)
        {
            if (depth > 64) throw new InvalidDataException("Too many nested objects.");
            int tag = Number(1);
            if (values != null)
            {
                int n = tag switch { < 128 => tag, 204 => Number(1), 205 => Number(2), 206 => Number(4), _ => throw new InvalidDataException("Invalid ID") };
                values.Add(n); return null;
            }
            bool map = tag is >= 128 and <= 143 or 222 or 223;
            if (map || tag is >= 144 and <= 159 or 220 or 221)
            {
                int count = tag < 160 ? tag & 15 : Number((tag & 1) == 0 ? 2 : 4);
                if (count > 1000000) throw new InvalidDataException("Invalid object count");
                if (map)
                {
                    string? key = null; HashSet<int>? ids = null; string? field = null;
                    for (int i = 0; i < count; i++)
                    {
                        var label = Visit(depth + 1);
                        if (label == "UniqueKey") key = Visit(depth + 1);
                        else if (label is "OwnedIds" or "unlockedCharacterIDs")
                        {
                            field = label; ids = []; ReadList(depth + 1, ids);
                        }
                        else Visit(depth + 1);
                    }
                    if (key == "InfoBase" && field == "unlockedCharacterIDs") characters = ids;
                    if (key == "skins.aggregated" && field == "OwnedIds") skins = ids;
                }
                else for (int i = 0; i < count; i++) Visit(depth + 1);
                return null;
            }
            if (tag is >= 160 and < 192 or 217 or 218 or 219)
            {
                int n = tag < 192 ? tag & 31 : Number(1 << (tag - 217)); var raw = Take(n);
                return n <= 48 ? Encoding.UTF8.GetString(raw) : null;
            }
            int len = tag switch
            {
                < 128 or >= 224 or 192 or 194 or 195 => 0,
                >= 196 and <= 198 => Number(1 << (tag - 196)),
                >= 199 and <= 201 => checked(1 + Number(1 << (tag - 199))),
                >= 212 and <= 216 => 1 + (1 << (tag - 212)),
                202 or 206 or 210 => 4,
                203 or 207 or 211 => 8,
                204 or 208 => 1,
                205 or 209 => 2,
                _ => throw new InvalidDataException("Unknown save encoding.")
            };
            Take(len); return null;
        }
        void ReadList(int depth, HashSet<int> values)
        {
            int tag = Number(1);
            int n = tag switch { >= 144 and <= 159 => tag & 15, 220 => Number(2), 221 => Number(4), _ => throw new InvalidDataException("Invalid ownership list.") };
            if (n > 100000) throw new InvalidDataException("Ownership list too long.");
            for (int j = 0; j < n; j++) Visit(depth + 1, values: values);
        }
        internal Ownership Read()
        {
            if (!Take(3).SequenceEqual("MP2"u8)) throw new InvalidDataException("Unsupported save version.");
            if (bytes.AsSpan(pos).StartsWith("MP2"u8)) pos += 3;
            Visit(0);
            if (pos != bytes.Length || characters == null) throw new InvalidDataException("Could not confirm unlocks.");
            return new(characters, skins ?? []);
        }
    }
}
