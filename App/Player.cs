using System.Windows.Media.Imaging;
namespace ScreenFamiliars;

abstract class Player
{
    public abstract int W { get; }
    public abstract int H { get; }
    public virtual int PixelWidth => W;
    public virtual int PixelHeight => H;
    // Round up to avoid stretching the frame between zoom steps. At most
    // 4032 pixels along the long edge, even at extreme display scaling.
    internal static double DetailFor(double ratio) => Math.Clamp(Math.Ceiling(ratio * 4) / 4, 1, 8);
    public virtual void SetDetail(double ratio) { }
    public abstract byte[] Frame { get; }
    public abstract Dictionary<string, double> Animations { get; }
    public abstract string Details { get; }
    public abstract void Paint(string clip, double time);
    public bool HasInk() { for (int i = 3; i < Frame.Length; i += 4) if (Frame[i] > 4) return true; return false; }
    public string DefaultClip => Animations.Keys.FirstOrDefault(k => k.Contains("idle", StringComparison.OrdinalIgnoreCase)) ?? Animations.Keys.First();
    public BitmapSource Snapshot()
    {
        var source = BitmapSource.Create(PixelWidth, PixelHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, Frame, 4 * PixelWidth);
        source.Freeze(); return source;
    }
}
sealed class JsonPlayer(SpineScene scene) : Player
{
    public override int W => scene.Width;
    public override int H => scene.Height;
    public override int PixelWidth => scene.PixelWidth;
    public override int PixelHeight => scene.PixelHeight;
    public override void SetDetail(double ratio) => scene.SetDetail(DetailFor(ratio));
    public override byte[] Frame => scene.Pixels;
    public override Dictionary<string, double> Animations { get; } = scene.Clips.ToDictionary(x => x.Key, x => x.Value.Duration);
    public override string Details => scene.Info;
    public override void Paint(string clip, double time) => scene.Draw(clip, time);
}
