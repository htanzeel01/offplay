using System.IO;
using OffPlay.Core.Files;

namespace OffPlay.Core.Tests;

public class FileHasherTests
{
    private readonly string _root = Directory.CreateTempSubdirectory("offplay-hash-").FullName;

    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    [Fact]
    public void Same_content_produces_same_hash()
    {
        var a = Write("a.mkv", [1, 2, 3, 4, 5]);
        var b = Write("b.mkv", [1, 2, 3, 4, 5]);

        Assert.Equal(FileHasher.ComputeHash(a), FileHasher.ComputeHash(b));
    }

    [Fact]
    public void Different_content_produces_different_hash()
    {
        var a = Write("a.mkv", [1, 2, 3, 4, 5]);
        var b = Write("b.mkv", [1, 2, 3, 4, 6]);

        Assert.NotEqual(FileHasher.ComputeHash(a), FileHasher.ComputeHash(b));
    }

    [Fact]
    public void Different_sizes_of_same_prefix_produce_different_hash()
    {
        var a = Write("a.mkv", [1, 2, 3, 4, 5]);
        var b = Write("b.mkv", [1, 2, 3, 4, 5, 6]);

        Assert.NotEqual(FileHasher.ComputeHash(a), FileHasher.ComputeHash(b));
    }

    [Fact]
    public void Large_files_hash_stably_and_use_both_segments()
    {
        // >16 MiB so both the first and last segment matter.
        var big = Write("big.mkv", []);
        using (var fs = new FileStream(big, FileMode.Open))
        {
            fs.SetLength(17 * 1024 * 1024);
            fs.Seek(17 * 1024 * 1024 - 3, SeekOrigin.Begin);
            fs.WriteByte(9);
            fs.WriteByte(8);
            fs.WriteByte(7);
        }

        var hash1 = FileHasher.ComputeHash(big);

        // Deterministic:
        Assert.Equal(hash1, FileHasher.ComputeHash(big));

        // Tail bytes participate:
        using (var fs = new FileStream(big, FileMode.Open))
        {
            fs.Seek(17 * 1024 * 1024 - 1, SeekOrigin.Begin);
            fs.WriteByte(99);
        }
        Assert.NotEqual(hash1, FileHasher.ComputeHash(big));
    }

    [Fact]
    public void Bytes_in_the_middle_of_a_large_file_take_part()
    {
        // A download with its space reserved and only its two ends fetched (QA defect D-30).
        const int size = 40 * 1024 * 1024;
        var content = new byte[size];
        new Random(7).NextBytes(content);
        var finished = Write("finished.mkv", content);

        Array.Clear(content, 8 * 1024 * 1024, size - 16 * 1024 * 1024);
        var unfinished = Write("unfinished.mkv", content);

        Assert.NotEqual(FileHasher.ComputeHash(finished), FileHasher.ComputeHash(unfinished));
        Assert.Equal(FileHasher.ComputeLegacyHash(finished), FileHasher.ComputeLegacyHash(unfinished)); // what version 1 saw
    }

    [Fact]
    public void Hash_format_is_versioned_lowercase_hex()
    {
        var a = Write("a.mkv", [1, 2, 3]);
        var hash = FileHasher.ComputeHash(a);

        Assert.StartsWith(FileHasher.CurrentPrefix, hash);
        Assert.Equal(64, hash[FileHasher.CurrentPrefix.Length..].Length);
        Assert.Equal(hash, hash.ToLowerInvariant());
    }

    [Fact]
    public void Empty_file_is_stable()
    {
        var a = Write("empty.mkv", []);

        Assert.StartsWith(FileHasher.CurrentPrefix, FileHasher.ComputeHash(a));
        Assert.Equal(FileHasher.ComputeHash(a), FileHasher.ComputeHash(a));
    }
}
