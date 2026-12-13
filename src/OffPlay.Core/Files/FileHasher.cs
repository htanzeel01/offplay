using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace OffPlay.Core.Files;

/// <summary>
/// Stable content identity for a media file:
/// <c>"v2-" + SHA-256( file length ‖ first 4 MiB ‖ 32 samples of 64 KiB spread through the middle ‖ last 4 MiB )</c>
/// as lowercase hex.
///
/// Reading about 10 MiB keeps multi-gigabyte videos quick to index (including over
/// SMB) while remaining a pure function of content — the store keys resume
/// positions, watched state and markers by this hash so everything survives
/// renaming or moving files (plan: architecture, Local data store).
/// Files up to 10 MiB are hashed whole.
///
/// The samples are what version 1 lacked (QA defect D-30): it read only the two ends, so a
/// download with its space reserved and its first and last pieces fetched hashed exactly like
/// the finished file, and whatever was analysed from the unfinished one stuck to it. A file
/// that is nearly complete can still collide; one that is mostly missing no longer does.
/// </summary>
public static class FileHasher
{
    /// <summary>The prefix of every hash this version produces.</summary>
    public const string CurrentPrefix = "v2-";

    private const long EdgeSize = 4 * 1024 * 1024;
    private const int SampleCount = 32;
    private const long SampleSize = 64 * 1024;

    private const long LegacySegmentSize = 8 * 1024 * 1024;

    public static string ComputeHash(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return ComputeHash(stream);
    }

    public static string ComputeHash(Stream stream)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendLength(stream, hash);

        long middle = stream.Length - 2 * EdgeSize;
        if (middle <= SampleCount * SampleSize)
        {
            stream.Seek(0, SeekOrigin.Begin);
            AppendUpTo(stream, hash, stream.Length);
        }
        else
        {
            stream.Seek(0, SeekOrigin.Begin);
            AppendUpTo(stream, hash, EdgeSize);

            for (int i = 0; i < SampleCount; i++)
            {
                // Evenly spaced, the first right after the head and the last right before the tail.
                long offset = EdgeSize + (middle - SampleSize) * i / (SampleCount - 1);
                stream.Seek(offset, SeekOrigin.Begin);
                AppendUpTo(stream, hash, SampleSize);
            }

            stream.Seek(-EdgeSize, SeekOrigin.End);
            AppendUpTo(stream, hash, EdgeSize);
        }

        return CurrentPrefix + Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// The version 1 hash (<c>"v1-"</c>: length, first 8 MiB, last 8 MiB). Kept so a store written
    /// by an earlier build can be matched to its files and moved to the current hash.
    /// </summary>
    public static string ComputeLegacyHash(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendLength(stream, hash);

        if (stream.Length <= LegacySegmentSize)
        {
            AppendUpTo(stream, hash, stream.Length);
        }
        else
        {
            AppendUpTo(stream, hash, LegacySegmentSize);
            stream.Seek(-LegacySegmentSize, SeekOrigin.End);
            AppendUpTo(stream, hash, LegacySegmentSize);
        }

        return "v1-" + Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void AppendLength(Stream stream, IncrementalHash hash)
    {
        Span<byte> lengthBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(lengthBytes, stream.Length);
        hash.AppendData(lengthBytes);
    }

    private static void AppendUpTo(Stream stream, IncrementalHash hash, long maxBytes)
    {
        var buffer = new byte[80 * 1024];
        long total = 0;

        while (total < maxBytes)
        {
            int toRead = (int)Math.Min(buffer.Length, maxBytes - total);
            int read = stream.Read(buffer, 0, toRead);
            if (read <= 0)
                break;

            hash.AppendData(buffer, 0, read);
            total += read;
        }
    }
}
