using Xunit;

namespace DesktopCat.Tests;

public sealed class FenceReconcileTests
{
    [Fact]
    public void NewIcons_GoToDefaultFence_CaseInsensitive()
    {
        var defaultFence = new FenceModel { Id = "default", Name = "Kocia kuweta", IsDefault = true };
        var work = new FenceModel { Id = "work", Name = "Praca", Items = { @"C:\Desktop\Doc.pdf" } };
        var layout = new FenceLayout { Fences = { defaultFence, work } };
        var scan = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"c:\desktop\doc.pdf",
            @"C:\Desktop\Gra.lnk"
        };

        FenceManager.ReconcileLayout(layout, scan, Array.Empty<(string, string)>(), DateTime.UtcNow, out var added);

        Assert.Equal(1, added);
        Assert.Single(work.Items);
        Assert.Equal(new[] { @"C:\Desktop\Gra.lnk" }, defaultFence.Items);
    }

    [Fact]
    public void ChainedRename_PreservesCustomFenceAssignment()
    {
        var defaultFence = new FenceModel { Id = "default", Name = "Kocia kuweta", IsDefault = true };
        var work = new FenceModel { Id = "work", Name = "Praca", Items = { @"C:\Desktop\A.txt" } };
        var layout = new FenceLayout { Fences = { defaultFence, work } };
        var scan = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Desktop\C.txt" };
        var renames = new[]
        {
            (@"C:\Desktop\A.txt", @"C:\Desktop\B.txt"),
            (@"C:\Desktop\B.txt", @"C:\Desktop\C.txt")
        };

        FenceManager.ReconcileLayout(layout, scan, renames, DateTime.UtcNow, out var added);

        Assert.Equal(0, added);
        Assert.Equal(new[] { @"C:\Desktop\C.txt" }, work.Items);
        Assert.Empty(defaultFence.Items);
    }

    [Fact]
    public void MissingItem_IsKeptFor14Days_AndRemovedAfter()
    {
        var defaultFence = new FenceModel { Id = "default", Name = "Kocia kuweta", IsDefault = true };
        var work = new FenceModel { Id = "work", Name = "Praca", Items = { @"C:\Desktop\App.lnk" } };
        var layout = new FenceLayout { Fences = { defaultFence, work } };
        var emptyDesktop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var day0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        FenceManager.ReconcileLayout(layout, emptyDesktop, Array.Empty<(string, string)>(), day0, out _);
        Assert.Single(work.Items);
        Assert.True(layout.Missing.ContainsKey(@"C:\Desktop\App.lnk"));

        FenceManager.ReconcileLayout(layout, emptyDesktop, Array.Empty<(string, string)>(), day0.AddDays(13), out _);
        Assert.Single(work.Items);

        FenceManager.ReconcileLayout(layout, emptyDesktop, Array.Empty<(string, string)>(), day0.AddDays(15), out _);
        Assert.Empty(work.Items);
        Assert.Empty(layout.Missing);
    }

    [Fact]
    public void RenameKeepsFenceAssignment_AndNewItemsGoToDefault()
    {
        const string oldPath = @"C:\Desktop\Old.lnk";
        const string newPath = @"C:\Desktop\New.lnk";
        const string newItem = @"C:\Desktop\New folder";
        var defaultFence = new FenceModel { Id = "default", IsDefault = true };
        var work = new FenceModel { Id = "work", Items = { oldPath } };
        var layout = new FenceLayout { Fences = { defaultFence, work } };
        var scan = new HashSet<string>(new[] { newPath, newItem }, StringComparer.OrdinalIgnoreCase);

        var changed = FenceManager.ReconcileLayout(
            layout, scan, new[] { (oldPath, newPath) }, DateTime.UtcNow, out var addedCount);

        Assert.True(changed);
        Assert.Equal(1, addedCount);
        Assert.Equal(newPath, Assert.Single(work.Items));
        Assert.Equal(newItem, Assert.Single(defaultFence.Items));
    }

    [Fact]
    public void DuplicateItemsAcrossFences_AreRemoved()
    {
        var defaultFence = new FenceModel { Id = "default", IsDefault = true };
        var f1 = new FenceModel { Id = "1", Name = "F1", Items = { @"C:\Desktop\A.txt" } };
        var f2 = new FenceModel { Id = "2", Name = "F2", Items = { @"c:\desktop\a.txt" } };
        var layout = new FenceLayout { Fences = { defaultFence, f1, f2 } };
        var scan = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Desktop\A.txt" };

        FenceManager.ReconcileLayout(layout, scan, Array.Empty<(string, string)>(), DateTime.UtcNow, out _);

        Assert.Single(f1.Items);
        Assert.Empty(f2.Items);
    }
}
