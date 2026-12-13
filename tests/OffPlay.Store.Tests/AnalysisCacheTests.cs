using OffPlay.Core.Markers;
using OffPlay.Store;

namespace OffPlay.Store.Tests;

public class AnalysisCacheTests
{
    private static (MediaDatabase Db, string Path) CreateDatabase()
    {
        string path = Path.Combine(Path.GetTempPath(), "offplay-cachetest-" + Guid.NewGuid().ToString("N") + ".db");
        return (new MediaDatabase(path), path);
    }

    [Fact]
    public void Unanalyzed_then_marked_then_analyzed_round_trip()
    {
        var (db, path) = CreateDatabase();
        try
        {
            var cache = new AnalysisCacheRepository(db);
            const string hash = "abc";

            Assert.False(cache.IsAnalyzed(hash, MarkerSource.BlackFrameSilence));

            cache.MarkAnalyzed(hash, MarkerSource.BlackFrameSilence);
            cache.MarkAnalyzed(hash, MarkerSource.BlackFrameSilence); // idempotent

            Assert.True(cache.IsAnalyzed(hash, MarkerSource.BlackFrameSilence));
            Assert.False(cache.IsAnalyzed(hash, MarkerSource.AudioFingerprint)); // stamps are per tier

            cache.MarkAnalyzed(hash, MarkerSource.AudioFingerprint);
            Assert.True(cache.IsAnalyzed(hash, MarkerSource.AudioFingerprint));
        }
        finally
        {
            db.Dispose();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public void Clear_drops_both_tier_stamps_for_reanalysis()
    {
        var (db, path) = CreateDatabase();
        try
        {
            var cache = new AnalysisCacheRepository(db);
            const string hash = "abc";
            const string otherHash = "xyz";

            cache.MarkAnalyzed(hash, MarkerSource.AudioFingerprint);
            cache.MarkAnalyzed(hash, MarkerSource.BlackFrameSilence);
            cache.MarkAnalyzed(otherHash, MarkerSource.BlackFrameSilence);

            cache.Clear(hash);

            Assert.False(cache.IsAnalyzed(hash, MarkerSource.AudioFingerprint));
            Assert.False(cache.IsAnalyzed(hash, MarkerSource.BlackFrameSilence));
            Assert.True(cache.IsAnalyzed(otherHash, MarkerSource.BlackFrameSilence)); // other files untouched
        }
        finally
        {
            db.Dispose();
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}