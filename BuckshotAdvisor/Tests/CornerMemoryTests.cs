using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The overlay's corner survives a restart (<see cref="CornerMemory"/>).</summary>
public class CornerMemoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "corner-memory-" + Guid.NewGuid().ToString("N"));
    private readonly string _saved = CornerMemory.FilePath;

    public CornerMemoryTests() => CornerMemory.FilePath = Path.Combine(_dir, "overlay-corner.txt");

    public void Dispose()
    {
        CornerMemory.FilePath = _saved;
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // No saved corner: the panel starts in the first one.
    [Fact]
    public void NothingSavedStartsInTheFirstCorner() => Assert.Equal(0, CornerMemory.Load());

    // Every corner reads back as it was saved.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EachCornerComesBack(int corner)
    {
        CornerMemory.Save(corner);
        Assert.Equal(corner, CornerMemory.Load());
    }

    // A file that doesn't hold a corner falls back to the first.
    [Theory]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("-1")]
    [InlineData("top right")]
    public void ANonsenseFileStartsInTheFirstCorner(string text)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(CornerMemory.FilePath, text);
        Assert.Equal(0, CornerMemory.Load());
    }

    // A corner number that doesn't exist isn't written.
    [Fact]
    public void ACornerOutOfRangeIsNotSaved()
    {
        CornerMemory.Save(2);
        CornerMemory.Save(7);
        Assert.Equal(2, CornerMemory.Load());
    }
}
