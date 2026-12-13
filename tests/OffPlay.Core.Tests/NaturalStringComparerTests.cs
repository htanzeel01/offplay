using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

public class NaturalStringComparerTests
{
    [Theory]
    [InlineData("Ep 2", "Ep 10", -1)]
    [InlineData("Ep 10", "Ep 2", 1)]
    [InlineData("Ep 2", "Ep 2", 0)]
    [InlineData("file2.txt", "file10.txt", -1)]
    [InlineData("a10b", "a9b", 1)]
    [InlineData("S01E2", "S01E10", -1)]
    [InlineData("ABC", "abc", 0)]
    [InlineData("007", "7", 0)]
    [InlineData("07", "10", -1)]
    public void ComparesDigitRunsNumerically(string x, string y, int expectedSign)
    {
        int result = NaturalStringComparer.Instance.Compare(x, y);
        Assert.Equal(expectedSign, Math.Sign(result));
    }

    [Fact]
    public void Null_sorts_before_anything_else()
        => Assert.True(NaturalStringComparer.Instance.Compare(null, "x") < 0);

    [Fact]
    public void Prefix_sorts_before_longer_string()
        => Assert.True(NaturalStringComparer.Instance.Compare("Ep 2", "Ep 2 extra") < 0);
}
