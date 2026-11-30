using System.Text.Json;
using DesktopCat;
using Xunit;

namespace DesktopCat.Tests;

public sealed class LibraryCatalogTests
{
    [Fact]
    public void EmbeddedLibraryItems_HaveValidBitmapsAndValidSidecarJson()
    {
        var items = LibraryCatalog.Items;
        Assert.NotEmpty(items);

        foreach (var item in items)
        {
            var bitmap = LibraryCatalog.LoadBitmap(item);
            Assert.NotNull(bitmap);
            Assert.True(bitmap!.PixelWidth > 0 && bitmap.PixelHeight > 0);

            if (item.SidecarResource is not null)
            {
                using var stream = typeof(LibraryCatalog).Assembly.GetManifestResourceStream(item.SidecarResource);
                Assert.NotNull(stream);
                using var document = JsonDocument.Parse(stream!);
                Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
            }
        }
    }
}
