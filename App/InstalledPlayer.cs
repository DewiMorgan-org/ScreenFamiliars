using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;

namespace ScreenFamiliars;

// Only run an exact known local game dependency, from the bytes we validated.
// Nothing from the game is linked into the distributed executable.
sealed class InstalledPlayer : Player
{
    static readonly Dictionary<string, Assembly> runtimes = [];
    // Each game uses a distinct runtime identity. Build a no-op texture callback
    // in that same load context. The actual texture bytes stay in our renderer.
    static readonly Dictionary<Type, object> loaders = [];
    static object Loader(Type contract)
    {
        lock (loaders)
        {
            if (loaders.TryGetValue(contract, out var cached)) return cached;
            var a = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("LocalAtlasBridge"), AssemblyBuilderAccess.Run);
            var t = a.DefineDynamicModule("Atlas").DefineType("Textures", TypeAttributes.Public);
            t.AddInterfaceImplementation(contract);
            foreach (var method in contract.GetMethods())
            {
                if (method.ReturnType != typeof(void)) throw new InvalidDataException("Unexpected texture interface.");
                var m = t.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), method.GetParameters().Select(p => p.ParameterType).ToArray());
                m.GetILGenerator().Emit(OpCodes.Ret);
            }
            return loaders[contract] = Activator.CreateInstance(t.CreateType()!)!;
        }
    }
    static Assembly Runtime(string bundle)
    {
        var dir = new FileInfo(bundle).Directory;
        while (dir != null && dir.Name != "StreamingAssets") dir = dir.Parent;
        if (dir?.Parent == null) throw new InvalidDataException("Missing game path");
        var path = Path.Combine(dir.Parent.FullName, "Managed", "spine-csharp.dll");
        lock (runtimes)
        {
            if (runtimes.TryGetValue(path, out var current)) return current;
            if (!File.Exists(path) || new FileInfo(path).Length > 4194304) throw new InvalidDataException("Missing local Spine runtime.");
            byte[] bytes = File.ReadAllBytes(path);
            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            if (digest is not ("EB8A659D67F3B08920627D37525749D3438029FCE997B1DAA0F6B19195B5D521" or
                "5D988F3EC30B09FF055D1686198D79984B1D49061A400660A569D4E7860215ED" or
                "E8DD050BD1C33CE38BA9C207D98B2DAF54B08694B33282923B978ADFBF7A1BC3"))
                throw new InvalidDataException("Unrecognized Spine runtime. Check for a ScreenFamiliars update.");
            return runtimes[path] = new AssemblyLoadContext(digest).LoadFromStream(new MemoryStream(bytes));
        }
    }
    readonly dynamic skeleton, blend, direction;
    readonly Dictionary<string, dynamic> clips = [];
    readonly Dictionary<string, Texture> pages = new(StringComparer.OrdinalIgnoreCase);
    readonly TextureMesh buffer;
    readonly double scale, x, y;
    public override int W { get; }
    public override int H { get; }
    public override byte[] Frame => buffer.Pixels;
    public override Dictionary<string, double> Animations { get; } = [];
    public override string Details { get; }
    public InstalledPlayer(string path, byte[] raw, string atlas, Func<string, bool, int, Texture> texture, bool binary)
    {
        var asm = Runtime(path);
        Type T(string type) => asm.GetType("Spine." + type, true)!;
        object Make(string type, params object[] args) => Activator.CreateInstance(T(type), args)!;
        using var scope = AssemblyLoadContext.EnterContextualReflection(asm);
        var proxy = Loader(T("TextureLoader"));
        dynamic book = Make("Atlas", new StringReader(atlas), "", proxy);
        int budget = 24 << 20;
        foreach (dynamic page in book.Pages)
        {
            string file = page.name;
            var img = texture(file, page.pma, budget);
            pages.Add(file, img); budget -= img.Width * img.Height;
        }
        Array books = Array.CreateInstance(T("Atlas"), 1); books.SetValue(book, 0);
        dynamic loader = Make(binary ? "SkeletonBinary" : "SkeletonJson", books);
        dynamic data = binary ? loader.ReadSkeletonData(new MemoryStream(raw)) : loader.ReadSkeletonData(new StringReader(System.Text.Encoding.UTF8.GetString(raw).TrimStart('\uFEFF')));
        skeleton = Make("Skeleton", (object)data);
        if (data.Skins.Count > 0) skeleton.SetSkin(data.Skins.Items[0]);
        skeleton.SetToSetupPose();
        blend = Enum.Parse(T("MixBlend"), "Setup");
        direction = Enum.Parse(T("MixDirection"), "In");
        double w = data.Width, h = data.Height, left = data.X, bottom = data.Y;
        if (w <= 0 || h <= 0)
        {
            skeleton.UpdateWorldTransform();
            float[] scratch = Array.Empty<float>(); float l, b, width, height;
            skeleton.GetBounds(out l, out b, out width, out height, ref scratch);
            w = width; h = height; left = l; bottom = b;
        }
        if (!(w > 0 && h > 0 && double.IsFinite(w + h))) throw new InvalidDataException("Missing setup dimensions.");
        scale = 480 / Math.Max(w, h);
        W = 24 + (int)Math.Ceiling(w * scale); H = 24 + (int)Math.Ceiling(h * scale);
        x = 12 - left * scale; y = 12 + (bottom + h) * scale;
        buffer = new(W, H);
        foreach (dynamic clip in data.Animations)
        {
            string name = clip.Name; clips[name] = clip; Animations[name] = Math.Max(.01, (double)clip.Duration);
        }
        if (clips.Count == 0) throw new InvalidDataException("No clips");
        Details = "Local Spine " + data.Version;
    }
    static byte Shade(float n) => (byte)Math.Clamp((int)(n * 255), 0, 255);
    static readonly int[] Quad = { 0, 1, 2, 2, 3, 0 };
    float[] vertices = new float[8];
    public override void Paint(string clip, double time)
    {
        clips[clip].Apply(skeleton, -1f, (float)time, true, null, 1f, blend, direction);
        skeleton.UpdateWorldTransform(); buffer.Begin();
        foreach (dynamic slot in skeleton.DrawOrder)
        {
            dynamic? art = slot.Attachment;
            if (art == null) continue;
            string type = art.GetType().Name;
            if (type != "MeshAttachment" && type != "RegionAttachment") continue;
            dynamic page = art.Region.page;
            var tex = pages[(string)page.name];
            float[] uv = art.UVs;
            if (vertices.Length < uv.Length) vertices = new float[uv.Length];
            int[] indices = Quad;
            if (type == "MeshAttachment") { art.ComputeWorldVertices(slot, vertices); indices = art.Triangles; }
            else art.ComputeWorldVertices(slot, vertices, 0, 2);
            var tint = Color.FromArgb(Shade(slot.A * art.A), Shade(slot.R * art.R), Shade(slot.G * art.G), Shade(slot.B * art.B));
            Point World(int i) => new(x + vertices[i * 2] * scale, y - vertices[2 * i + 1] * scale);
            Point UV(int i) => new(uv[2 * i] * tex.Width, uv[i * 2 + 1] * tex.Height);
            for (int j = 0; j < indices.Length; j += 3)
            {
                int a = indices[j], b = indices[j + 1], c = indices[j + 2];
                buffer.Triangle(tex, World(a), World(b), World(c), UV(a), UV(b), UV(c), tint);
            }
        }
    }
}
