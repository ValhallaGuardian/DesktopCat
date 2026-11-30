using System.Drawing;
using System.Drawing.Imaging;
using DesktopCat;
using Xunit;

namespace DesktopCat.Tests;

public sealed class FenceStoreAndAnimationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "DesktopCatTests_" + Guid.NewGuid().ToString("N"));

    public FenceStoreAndAnimationTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void FenceStore_SaveAndLoad_PreservesData_AndBacksUpCorruptedJson()
    {
        var path = Path.Combine(_tempDir, "fences.json");
        var layout = new FenceLayout();
        layout.Fences.Add(new FenceModel { Name = "Test", IsDefault = true, Items = { @"C:\Desktop\A.lnk" } });

        FenceStore.Save(layout, path);
        var loaded = FenceStore.Load(path);

        Assert.Single(loaded.Fences);
        Assert.Equal("Test", loaded.Fences[0].Name);
        Assert.False(File.Exists(path + ".tmp"));

        File.WriteAllText(path, "{ invalid json");
        var recovered = FenceStore.Load(path);

        Assert.Empty(recovered.Fences);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void AnimationLibrary_DetectsHorizontalSheet_TrimsBlankTrailingFrame_AndReadsConfig()
    {
        var animDir = Path.Combine(_tempDir, "walk");
        Directory.CreateDirectory(animDir);

        using (var bmp = new Bitmap(192, 64, PixelFormat.Format32bppArgb))
        {
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.Transparent);
            g.FillRectangle(Brushes.Orange, 10, 20, 20, 20);
            g.FillRectangle(Brushes.Orange, 74, 20, 20, 20);
            bmp.Save(Path.Combine(animDir, "Walk.png"), ImageFormat.Png);
        }

        File.WriteAllText(Path.Combine(animDir, "animation.json"),
            """{ "fps": 99, "loops": 3, "facing": "left" }""");

        var clip = AnimationLibrary.LoadDirectory(animDir, "walk", cache: false);

        Assert.NotNull(clip);
        Assert.Equal(2, clip!.Frames.Length);
        Assert.Equal(60, clip.Fps);
        Assert.Equal(3, clip.Loops);
        Assert.True(clip.FacesLeft);
        Assert.True(clip.Pixelated);
    }
}
