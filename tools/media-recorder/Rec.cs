using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace MediaRecorder;

/// <summary>Drives the window like a person would and keeps every frame with where the cursor was.</summary>
internal sealed class Rec
{
    private readonly Window _w;
    private string _dir = "";
    private int _i;
    private List<string> _manifest = new();
    public Point Cur;

    /// <summary>Runs before every frame: what the window's own code would have kept in step.</summary>
    public Action? BeforeSnap;

    public Rec(Window w) => _w = w;

    public void Begin(string dir, Point start)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        _dir = dir; _i = 0; _manifest = new(); Cur = start;
        _w.MouseMove(Cur);
        Settle(300);
    }

    public void End()
    {
        File.WriteAllLines(Path.Combine(_dir, "manifest.tsv"), _manifest);
        Console.WriteLine($"{Path.GetFileName(_dir)}: {_i} frames, {_manifest.Sum(l => int.Parse(l.Split('\t')[3])) / 1000.0:0.0}s");
    }

    public void Pump() { for (var i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); _w.UpdateLayout(); } }

    public void Settle(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        do { Thread.Sleep(5); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Pump(); } while (sw.ElapsedMilliseconds < ms);
    }

    public void Snap(int ms, int click = 0)
    {
        Pump();
        BeforeSnap?.Invoke();
        Pump();
        using var picture = Picture();
        Keep(picture, ms, click);
    }

    private RenderTargetBitmap Picture()
    {
        var rtb = new RenderTargetBitmap(new PixelSize((int)_w.Width, (int)_w.Height), new Vector(96, 96));
        rtb.Render(_w);
        return rtb;
    }

    private void Keep(RenderTargetBitmap picture, int ms, int click)
    {
        var file = $"f{_i:0000}.png";
        picture.Save(Path.Combine(_dir, file), new PngBitmapEncoderOptions());
        _manifest.Add($"{file}\t{Cur.X:0}\t{Cur.Y:0}\t{ms}\t{click}");
        _i++;
    }

    /// <summary>
    /// Follows something short that has just begun to move. The frames are written afterwards: writing one takes
    /// longer than the whole movement.
    /// </summary>
    public void Follow(int ms = 220)
    {
        var frames = new List<(RenderTargetBitmap Picture, long At)>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Pump();
            frames.Add((Picture(), sw.ElapsedMilliseconds));
            while (sw.ElapsedMilliseconds < frames[^1].At + 28) Thread.Sleep(1);
        } while (sw.ElapsedMilliseconds < ms);
        for (var k = 0; k < frames.Count; k++)
        {
            Keep(frames[k].Picture, (int)((k + 1 < frames.Count ? frames[k + 1].At : sw.ElapsedMilliseconds) - frames[k].At), 0);
            frames[k].Picture.Dispose();
        }
    }

    /// <summary>Lets time pass on screen: animations run, a frame every ~100 ms.</summary>
    public void Hold(int ms)
    {
        var n = Math.Max(1, ms / 100);
        for (var k = 0; k < n; k++) { Settle(60); Snap(ms / n); }
    }

    public IEnumerable<T> All<T>(Func<T, bool> pick) where T : Visual =>
        _w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible && pick(c));

    public T Find<T>(Func<T, bool> pick) where T : Visual =>
        _w.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && pick(c));

    public Point Center(Visual c) =>
        c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), _w) ?? Cur;

    public void MoveTo(Point to, int ms = 550)
    {
        var from = Cur;
        var n = Math.Max(4, ms / 55);
        for (var k = 1; k <= n; k++)
        {
            var t = (double)k / n;
            var e = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            Cur = new Point(from.X + (to.X - from.X) * e, from.Y + (to.Y - from.Y) * e);
            _w.MouseMove(Cur);
            Settle(15);
            Snap(ms / n);
        }
    }

    public void Press()
    {
        _w.MouseDown(Cur, MouseButton.Left);
        Settle(30);
        Snap(160, 1);
    }

    public void Click()
    {
        _w.MouseDown(Cur, MouseButton.Left);
        Settle(30);
        Snap(110, 1);
        _w.MouseUp(Cur, MouseButton.Left);
        Settle(40);
        Snap(110, 2);
    }

    public void ClickOn(Visual c, int moveMs = 550) { MoveTo(Center(c), moveMs); Click(); }

    public void Type(string text)
    {
        for (var k = 0; k < text.Length; k++)
        {
            _w.KeyTextInput(text[k].ToString());
            Settle(10);
            if (k % 2 == 1 || k == text.Length - 1) Snap(130);
        }
    }
}
