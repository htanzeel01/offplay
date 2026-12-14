using System.Runtime.InteropServices;
using Android.Media;
using Android.Runtime;
using OffPlay.Detection;

namespace OffPlay.Droid;

/// <summary>
/// The pictures the recap search compares (see <see cref="RecapFinder"/>), read with the phone's
/// own video decoders: what ffmpeg gives on Windows, a 9×8 grey picture two times a second.
/// MediaExtractor reads the file, MediaCodec decodes (on a phone its video chip), and from each
/// picture taken only the brightness plane is used, averaged down to 9×8 boxes. Both episodes of
/// a pair are read this way, so the answer does not depend on matching ffmpeg's scaling exactly.
///
/// As ffmpeg is told to on Windows ("-skip_frame noref"), pictures nothing else is decoded from
/// are not decoded at all: at two pictures a second there is no need for them, and leaving them
/// out saves about a third of the work on a film-style H.264 or HEVC encode.
/// </summary>
internal static class RecapFrames
{
    private const long WaitUs = 10_000;

    /// <summary>The first bytes of a picture, for <see cref="IsNonReference"/> (one reader at a time per thread).</summary>
    [ThreadStatic]
    private static byte[]? _head;

    private static byte[] Head => _head ??= new byte[256];

    /// <summary>A decoder that gives nothing back for this long is taken as stuck.</summary>
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The frames of <paramref name="path"/> from <paramref name="startSeconds"/> on, for
    /// <paramref name="lengthSeconds"/> (null: to the end): frame n is the picture shown at
    /// <paramref name="startSeconds"/> + n ÷ 2. Runs on the calling thread, for minutes on a whole episode.
    /// </summary>
    public static IReadOnlyList<FrameSignature> Read(string path, double startSeconds, double? lengthSeconds, CancellationToken token)
    {
        using var extractor = new MediaExtractor();
        extractor.SetDataSource(path);

        int track = -1;
        MediaFormat? format = null;
        string mime = "";
        for (int i = 0; i < extractor.TrackCount; i++)
        {
            var candidate = extractor.GetTrackFormat(i);
            string? kind = candidate.GetString(MediaFormat.KeyMime);
            if (kind is not null && kind.StartsWith("video/", StringComparison.Ordinal))
            {
                track = i;
                format = candidate;
                mime = kind;
                break;
            }
            candidate.Dispose();
        }

        if (format is null)
            throw new MediaToolException("no video in " + Path.GetFileName(path));

        extractor.SelectTrack(track);
        extractor.SeekTo((long)(startSeconds * 1_000_000), MediaExtractorSeekTo.PreviousSync);

        // Flexible YUV: whatever the chip's own layout, the brightness plane can be read the same way.
        format.SetInteger(MediaFormat.KeyColorFormat, (int)MediaCodecCapabilities.Formatyuv420flexible);
        using var codec = MediaCodec.CreateDecoderByType(mime);
        codec.Configure(format, null, null, MediaCodecConfigFlags.None);
        codec.Start();
        format.Dispose();
        string decoder = codec.Name;

        var sampler = new Sampler(startSeconds, lengthSeconds is { } length ? startSeconds + length : double.MaxValue);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int decoded = 0, skipped = 0;
        try
        {
            using var info = new MediaCodec.BufferInfo();
            bool inputDone = false;
            DateTime lastOutput = DateTime.UtcNow;
            MediaFormat? outputFormat = null;

            while (!sampler.Done)
            {
                token.ThrowIfCancellationRequested();

                if (!inputDone)
                    inputDone = Feed(extractor, codec, mime, ref skipped);

                int index = codec.DequeueOutputBuffer(info, WaitUs);
                if (index == (int)MediaCodecInfoState.OutputFormatChanged)
                {
                    outputFormat?.Dispose();
                    outputFormat = codec.OutputFormat;
                    continue;
                }

                if (index < 0)
                {
                    if (DateTime.UtcNow - lastOutput > StuckAfter)
                        throw new MediaToolException($"the video decoder stopped giving pictures ({decoder})");
                    continue;
                }

                lastOutput = DateTime.UtcNow;
                bool end = (info.Flags & MediaCodecBufferFlags.EndOfStream) != 0;
                try
                {
                    if (info.Size > 0)
                    {
                        decoded++;
                        double seconds = info.PresentationTimeUs / 1_000_000.0;
                        if (sampler.Wants(seconds))
                            sampler.Take(seconds, Shrink(codec, index, info, outputFormat));
                    }
                }
                finally
                {
                    codec.ReleaseOutputBuffer(index, false);
                }

                if (end)
                    break;
            }

            outputFormat?.Dispose();
        }
        finally
        {
            try
            {
                codec.Stop();
            }
            catch (Java.Lang.IllegalStateException)
            {
            }
            codec.Release();
            extractor.Release();
        }

        IReadOnlyList<FrameSignature> frames = RecapFinder.Read(sampler.Raw, startSeconds);
        AppLog.Info(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Recap pictures: {frames.Count} from {Path.GetFileName(path)} at {startSeconds:0.0} s in {watch.Elapsed.TotalSeconds:0.0} s " +
            $"({decoded} decoded, {skipped} left out, {decoder})."));
        return frames;
    }

    /// <summary>Gives the decoder the next picture it needs, if it has room; true once the file is at its end.</summary>
    private static bool Feed(MediaExtractor extractor, MediaCodec codec, string mime, ref int skipped)
    {
        int index = codec.DequeueInputBuffer(WaitUs);
        if (index < 0)
            return false;

        using var buffer = codec.GetInputBuffer(index)!;
        while (true)
        {
            int size = extractor.ReadSampleData(buffer, 0);
            if (size < 0)
            {
                codec.QueueInputBuffer(index, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                return true;
            }

            long time = extractor.SampleTime;
            if (IsNonReference(buffer, size, mime))
            {
                skipped++;
                extractor.Advance();
                buffer.Clear();
                continue;
            }

            codec.QueueInputBuffer(index, 0, size, time, MediaCodecBufferFlags.None);
            extractor.Advance();
            return false;
        }
    }

    /// <summary>
    /// True for an H.264 or HEVC picture that no other picture is decoded from (nal_ref_idc 0,
    /// or an HEVC "_N" picture type): leaving it out changes nothing for the rest.
    /// </summary>
    private static bool IsNonReference(Java.Nio.ByteBuffer buffer, int size, string mime)
    {
        bool avc = mime == MediaFormat.MimetypeVideoAvc, hevc = mime == MediaFormat.MimetypeVideoHevc;
        if (!avc && !hevc)
            return false;

        // The picture's first bytes (its delimiter and timing notes come before the first slice).
        IntPtr address = JNIEnv.GetDirectBufferAddress(buffer.Handle);
        if (address == IntPtr.Zero)
            return false;
        int limit = Math.Min(size, Head.Length);
        Marshal.Copy(address, Head, 0, limit);

        int zeros = 0;
        for (int i = 0; i < limit - 1; i++)
        {
            byte b = Head[i];
            if (b == 0)
            {
                zeros++;
                continue;
            }

            if (b == 1 && zeros >= 2)
            {
                byte header = Head[i + 1];
                if (avc)
                {
                    int type = header & 0x1F;
                    if (type is 1 or 5)               // the first slice of the picture
                        return type == 1 && (header & 0x60) == 0;
                }
                else
                {
                    int type = (header >> 1) & 0x3F;
                    if (type <= 31)                    // the first slice of the picture
                        return type <= 14 && type % 2 == 0;
                }
            }

            zeros = 0;
        }

        return false; // no start codes (length-prefixed): decode it
    }

    /// <summary>The picture in output buffer <paramref name="index"/>, as 9×8 averages of its brightness.</summary>
    private static byte[] Shrink(MediaCodec codec, int index, MediaCodec.BufferInfo info, MediaFormat? outputFormat)
    {
        using var image = codec.GetOutputImage(index);
        if (image is not null)
        {
            var planes = image.GetPlanes()!;
            try
            {
                var luma = planes[0];
                var crop = image.CropRect;
                int left = crop?.Left ?? 0, top = crop?.Top ?? 0;
                int width = crop?.Width() ?? image.Width, height = crop?.Height() ?? image.Height;
                using var data = luma.Buffer!;
                IntPtr start = JNIEnv.GetDirectBufferAddress(data.Handle);
                if (start != IntPtr.Zero)
                    return Average(start, data.Capacity(), luma.RowStride, luma.PixelStride, left, top, width, height);
            }
            finally
            {
                foreach (var plane in planes)
                    plane.Dispose();
            }
        }

        // No image view of this buffer: planar YUV with the brightness first, as the format says.
        var format = outputFormat ?? codec.OutputFormat;
        int w = format.GetInteger(MediaFormat.KeyWidth), h = format.GetInteger(MediaFormat.KeyHeight);
        int stride = format.ContainsKey(MediaFormat.KeyStride) ? format.GetInteger(MediaFormat.KeyStride) : w;
        int cropLeft = format.ContainsKey("crop-left") ? format.GetInteger("crop-left") : 0;
        int cropTop = format.ContainsKey("crop-top") ? format.GetInteger("crop-top") : 0;
        if (format.ContainsKey("crop-right") && format.ContainsKey("crop-bottom"))
        {
            w = format.GetInteger("crop-right") - cropLeft + 1;
            h = format.GetInteger("crop-bottom") - cropTop + 1;
        }

        using var buffer = codec.GetOutputBuffer(index)!;
        IntPtr address = JNIEnv.GetDirectBufferAddress(buffer.Handle);
        if (address == IntPtr.Zero)
            throw new MediaToolException("the decoder's pictures cannot be read");
        return Average(address + info.Offset, info.Size, Math.Max(stride, w), 1, cropLeft, cropTop, w, h);
    }

    /// <summary>
    /// Averages a brightness plane down to 9×8 boxes, as ffmpeg's area scaling does; every other
    /// row and column is enough for an average.
    /// </summary>
    private static byte[] Average(IntPtr plane, int capacity, int rowStride, int pixelStride, int left, int top, int width, int height)
    {
        const int W = RecapFinder.FrameWidth, H = RecapFinder.FrameHeight;
        var result = new byte[W * H];
        if (width <= 0 || height <= 0)
            return result;

        long[] sums = new long[W * H];
        int[] counts = new int[W * H];
        int rowBytes = ((width - 1) * pixelStride) + 1;
        byte[] row = new byte[rowBytes];

        for (int y = 0; y < height; y += 2)
        {
            long offset = ((long)(top + y) * rowStride) + ((long)left * pixelStride);
            if (offset + rowBytes > capacity)
                break;
            Marshal.Copy(plane + (nint)offset, row, 0, rowBytes);

            int boxY = y * H / height;
            for (int x = 0; x < width; x += 2)
            {
                int box = (boxY * W) + (x * W / width);
                sums[box] += row[x * pixelStride];
                counts[box]++;
            }
        }

        for (int i = 0; i < result.Length; i++)
            result[i] = counts[i] == 0 ? (byte)0 : (byte)((sums[i] + (counts[i] / 2)) / counts[i]);
        return result;
    }

    /// <summary>Picks a picture for every half second from <c>start</c>, the one shown then, as ffmpeg's fps filter does.</summary>
    private sealed class Sampler(double start, double end)
    {
        private readonly MemoryStream _raw = new();
        private double _next = start;
        private byte[]? _last;

        public bool Done => _next >= end;

        public byte[] Raw => _raw.ToArray();

        /// <summary>True when the picture shown at <paramref name="seconds"/> is (part of) the next one wanted.</summary>
        public bool Wants(double seconds) => seconds >= _next - (0.5 / RecapFinder.SamplesPerSecond) && !Done;

        public void Take(double seconds, byte[] picture)
        {
            // A gap (pictures left out, a jump in the file): the last picture stands for the half seconds before this one.
            while (_last is not null && seconds - _next >= 0.5 / RecapFinder.SamplesPerSecond && !Done)
                Emit(_last);

            if (!Done)
                Emit(picture);
            _last = picture;
        }

        private void Emit(byte[] picture)
        {
            _raw.Write(picture);
            _next += 1 / RecapFinder.SamplesPerSecond;
        }
    }
}
