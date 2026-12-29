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
    TextureMesh buffer;
    double detail = 1;
    public override int PixelWidth => (int)Math.Ceiling(W * detail);
    public override int PixelHeight => (int)Math.Ceiling(H * detail);
    public override void SetDetail(double ratio)
    {
        // Keep window size independent of raster size. A few resolution steps
        // avoid reallocating the mesh buffer at every notch of the wheel.
        double next = ratio <= 1 ? 1 : ratio <= 1.5 ? 1.5 : 2;
        if (next == detail) return;
        detail = next;
        buffer = new(PixelWidth, PixelHeight);
    }
    double scale, x, y;
    string framedClip = "";
    readonly Dictionary<string, Rect> frames = [];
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
        foreach (dynamic clip in data.Animations)
        {
            string name = clip.Name; clips[name] = clip; Animations[name] = Math.Max(.01, (double)clip.Duration);
        }
        if (clips.Count == 0) throw new InvalidDataException("No clips");
        var initial = Measure(DefaultClip);
        double ratio = 480 / Math.Max(initial.Width, initial.Height);
        W = 24 + (int)Math.Ceiling(initial.Width * ratio);
        H = 24 + (int)Math.Ceiling(initial.Height * ratio);
        buffer = new(W, H);
        Details = "Local Spine " + data.Version;
    }

    // Exported setup bounds can be in a different coordinate space than the
    // actual animation. Fit a fixed viewport to the poses, never to each frame.
    Rect Measure(string name)
    {
        if (frames.TryGetValue(name, out var cached)) return cached;
        var bounds = Rect.Empty;
        float[] scratch = [];
        skeleton.SetToSetupPose();
        for (int i = 0; i < 16; i++)
        {
            clips[name].Apply(skeleton, -1f, (float)(Animations[name] * i / 16), true, null, 1f, blend, direction);
            skeleton.UpdateWorldTransform();
            float l, b, w, h;
            skeleton.GetBounds(out l, out b, out w, out h, ref scratch);
            if (w > 0 && h > 0 && float.IsFinite(l + b + w + h)) bounds.Union(new Rect(l, b, w, h));
        }
        if (bounds.IsEmpty) throw new InvalidDataException("No visible animation bounds.");
        return frames[name] = bounds;
    }
    static byte Shade(float n) => (byte)Math.Clamp((int)(n * 255), 0, 255);
    static readonly int[] Quad = { 0, 1, 2, 2, 3, 0 };
    float[] vertices = new float[8];
    public override void Paint(string clip, double time)
    {
        if (framedClip != clip)
        {
            var bounds = Measure(clip);
            scale = Math.Min((W - 24) / bounds.Width, (H - 24) / bounds.Height);
            x = W * .5 - (bounds.X + bounds.Width * .5) * scale;
            y = H * .5 + (bounds.Y + bounds.Height * .5) * scale;
            skeleton.SetToSetupPose();
            framedClip = clip;
        }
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
            Point World(int i) => new((x + vertices[i * 2] * scale) * detail, (y - vertices[2 * i + 1] * scale) * detail);
            Point UV(int i) => new(uv[2 * i] * tex.Width, uv[i * 2 + 1] * tex.Height);
            for (int j = 0; j < indices.Length; j += 3)
            {
                int a = indices[j], b = indices[j + 1], c = indices[j + 2];
                buffer.Triangle(tex, World(a), World(b), World(c), UV(a), UV(b), UV(c), tint);
            }
        }
    }
}
