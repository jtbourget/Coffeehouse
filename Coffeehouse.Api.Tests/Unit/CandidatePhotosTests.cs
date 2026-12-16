using System.Text.Json;
using Coffeehouse.Api.Services;

namespace Coffeehouse.Api.Tests.Unit;

public class CandidatePhotosTests
{
    [Fact]
    public void EveryCheckedPhoto_HasACreditASourceAndAFile()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Coffeehouse.Api", "wwwroot"))) root = root.Parent;
        Assert.NotNull(root);

        using var stream = typeof(CandidatePhotos).Assembly.GetManifestResourceStream("CandidatePhotos.json")!;
        using var document = JsonDocument.Parse(stream);
        var photos = document.RootElement.GetProperty("checked").EnumerateArray().ToList();

        Assert.NotEmpty(photos);
        Assert.All(photos, entry =>
        {
            var photo = CandidatePhotos.Find(entry.GetProperty("fecIds")[0].GetString());
            Assert.NotNull(photo);
            Assert.InRange(photo.Credit.Length, 1, 300);
            Assert.InRange(photo.SourceUrl.Length, 1, 500);
            Assert.StartsWith("https://", photo.SourceUrl);
            if (photo.Url.StartsWith('/'))
            {
                Assert.True(File.Exists(Path.Combine(root.FullName, "Coffeehouse.Api", "wwwroot", photo.Url.TrimStart('/'))), photo.Url);
            }
            else
            {
                Assert.StartsWith("https://", photo.Url);
            }
        });
    }
}
