// A C# translation of Chromaprint's default fingerprint (https://acoustid.org/chromaprint,
// Copyright (C) Lukas Lalinsky, LGPL-2.1-or-later), carried into OffPlay (GPL-2.0) as section 3
// of the LGPL allows. See THIRD-PARTY-NOTICES.md.
namespace OffPlay.Detection;

/// <summary>
/// Chromaprint's default fingerprint (algorithm 2, which <c>fpcalc -raw</c> prints), computed in
/// managed code from mono 16-bit samples at 11025 Hz. Windows runs the real fpcalc; the phone,
/// which cannot run programs of its own, uses this. The two are compared on real audio by
/// <c>ChromaprintTests</c> (bit for bit, give or take a rounding difference at a threshold).
/// </summary>
/// <remarks>
/// The steps are chromaprint's: 4096-sample Hamming-windowed FFT frames every 1365 samples, the
/// energy of 28–3520 Hz folded into 12 pitch classes, a 5-frame smoothing filter, Euclidean
/// normalisation, and 16 Haar-like filters over a rolling integral image of the last 16 frames,
/// each quantised to 2 bits (Gray-coded) of one 32-bit value per frame.
/// </remarks>
public static class Chromaprint
{
    public const int SampleRate = 11025;

    private const int FrameSize = 4096;
    private const int Increment = FrameSize - (FrameSize - FrameSize / 3); // 1365
    private const int Bands = 12;
    private const double MinFrequency = 28;
    private const double MaxFrequency = 3520;
    private const int FilterWidth = 16; // the widest classifier filter
    private const double SilenceNorm = 0.01;

    private static readonly double[] ChromaFilter = [0.25, 0.75, 1.0, 0.75, 0.25];

    private static readonly Classifier[] Classifiers =
    [
        new(0, 4, 3, 15, 1.98215, 2.35817, 2.63523),
        new(4, 4, 6, 15, -1.03809, -0.651211, -0.282167),
        new(1, 0, 4, 16, -0.298702, 0.119262, 0.558497),
        new(3, 8, 2, 12, -0.105439, 0.0153946, 0.135898),
        new(3, 4, 4, 8, -0.142891, 0.0258736, 0.200632),
        new(4, 0, 3, 5, -0.826319, -0.590612, -0.368214),
        new(1, 2, 2, 9, -0.557409, -0.233035, 0.0534525),
        new(2, 7, 3, 4, -0.0646826, 0.00620476, 0.0784847),
        new(2, 6, 2, 16, -0.192387, -0.029699, 0.215855),
        new(2, 1, 3, 2, -0.0397818, -0.00568076, 0.0292026),
        new(5, 10, 1, 15, -0.53823, -0.369934, -0.190235),
        new(3, 6, 2, 10, -0.124877, 0.0296483, 0.139239),
        new(2, 1, 1, 14, -0.101475, 0.0225617, 0.231971),
        new(3, 5, 6, 4, -0.0799915, -0.00729616, 0.063262),
        new(1, 9, 2, 12, -0.272556, 0.019424, 0.302559),
        new(3, 4, 2, 14, -0.164292, -0.0321188, 0.0846339),
    ];

    private static readonly double[] Window = MakeWindow();
    private static readonly (int MinIndex, int MaxIndex, byte[] Notes) Pitch = MakeNotes();
    private static readonly Fft Transform = new(FrameSize);

    /// <summary>The fingerprint of the samples (mono, 11025 Hz); empty when there are too few.</summary>
    public static uint[] Compute(ReadOnlySpan<short> samples)
    {
        var chroma = new List<double[]>();
        var re = new double[FrameSize];
        var im = new double[FrameSize];

        for (int start = 0; start + FrameSize <= samples.Length; start += Increment)
        {
            for (int i = 0; i < FrameSize; i++)
            {
                re[i] = samples[start + i] * Window[i];
                im[i] = 0;
            }

            Transform.Forward(re, im);

            var features = new double[Bands];
            for (int i = Pitch.MinIndex; i < Pitch.MaxIndex; i++)
                features[Pitch.Notes[i]] += (re[i] * re[i]) + (im[i] * im[i]);

            chroma.Add(features);
        }

        // Smoothing over five frames, then each frame scaled to unit length (near-silence to zero).
        var rows = new List<double[]>();
        for (int t = ChromaFilter.Length - 1; t < chroma.Count; t++)
        {
            var result = new double[Bands];
            for (int band = 0; band < Bands; band++)
            {
                for (int j = 0; j < ChromaFilter.Length; j++)
                    result[band] += chroma[t - (ChromaFilter.Length - 1) + j][band] * ChromaFilter[j];
            }

            double squares = 0;
            for (int band = 0; band < Bands; band++)
                squares += result[band] * result[band];
            double norm = Math.Sqrt(squares);

            for (int band = 0; band < Bands; band++)
                result[band] = norm < SilenceNorm ? 0 : result[band] / norm;

            rows.Add(result);
        }

        // Integral image: every cell holds the sum of all cells above and to the left of it.
        var image = new double[rows.Count][];
        for (int r = 0; r < rows.Count; r++)
        {
            var current = new double[Bands];
            current[0] = rows[r][0];
            for (int band = 1; band < Bands; band++)
                current[band] = current[band - 1] + rows[r][band];
            if (r > 0)
            {
                for (int band = 0; band < Bands; band++)
                    current[band] += image[r - 1][band];
            }
            image[r] = current;
        }

        int count = Math.Max(0, rows.Count - FilterWidth + 1);
        var fingerprint = new uint[count];
        for (int x = 0; x < count; x++)
        {
            uint bits = 0;
            foreach (var classifier in Classifiers)
                bits = (bits << 2) | GrayCode[classifier.Classify(image, x)];
            fingerprint[x] = bits;
        }

        return fingerprint;
    }

    /// <summary>Reads 16-bit PCM from a WAV file (the first channel), however its header gives the length.</summary>
    public static short[] ReadWavSamples(string path, out int sampleRate, out int channels)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 12 || bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F')
            throw new MediaToolException("not a WAV file: " + path);

        sampleRate = 0;
        channels = 0;
        int bits = 0;
        int position = 12;
        while (position + 8 <= bytes.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(bytes, position, 4);
            int size = BitConverter.ToInt32(bytes, position + 4);
            int body = position + 8;

            if (id == "fmt " && body + 16 <= bytes.Length)
            {
                channels = BitConverter.ToInt16(bytes, body + 2);
                sampleRate = BitConverter.ToInt32(bytes, body + 4);
                bits = BitConverter.ToInt16(bytes, body + 14);
            }
            else if (id == "data")
            {
                if (bits != 16 || channels < 1)
                    throw new MediaToolException($"WAV is {bits}-bit, {channels} channel(s); 16-bit expected: {path}");

                // A writer that was stopped early leaves the size unset (0 or -1): read to the end.
                int available = bytes.Length - body;
                int length = size > 0 && size <= available ? size : available;
                int frames = length / (2 * channels);
                var samples = new short[frames];
                for (int i = 0; i < frames; i++)
                    samples[i] = BitConverter.ToInt16(bytes, body + (i * 2 * channels));
                return samples;
            }

            position = body + Math.Max(0, size) + (size & 1);
        }

        throw new MediaToolException("WAV has no data: " + path);
    }

    private static readonly uint[] GrayCode = [0, 1, 3, 2];

    private static double[] MakeWindow()
    {
        var window = new double[FrameSize];
        for (int i = 0; i < FrameSize; i++)
            window[i] = (1.0 / short.MaxValue) * (0.54 - (0.46 * Math.Cos(i * 2.0 * Math.PI / (FrameSize - 1))));
        return window;
    }

    private static (int, int, byte[]) MakeNotes()
    {
        int FrequencyToIndex(double frequency) => (int)Math.Round(FrameSize * frequency / SampleRate);

        int minIndex = Math.Max(1, FrequencyToIndex(MinFrequency));
        int maxIndex = Math.Min(FrameSize / 2, FrequencyToIndex(MaxFrequency));
        var notes = new byte[FrameSize];
        for (int i = minIndex; i < maxIndex; i++)
        {
            double frequency = (double)i * SampleRate / FrameSize;
            double octave = Math.Log(frequency / (440.0 / 16.0)) / Math.Log(2.0);
            double note = Bands * (octave - Math.Floor(octave));
            notes[i] = (byte)note;
        }

        return (minIndex, maxIndex, notes);
    }

    /// <summary>A Haar-like filter over the integral image and the thresholds that turn it into 2 bits.</summary>
    private sealed record Classifier(int Type, int Y, int Height, int Width, double T0, double T1, double T2)
    {
        public int Classify(double[][] image, int x)
        {
            double value = Apply(image, x);
            if (value < T1)
                return value < T0 ? 0 : 1;
            return value < T2 ? 2 : 3;
        }

        private double Apply(double[][] image, int x)
        {
            int y = Y, w = Width, h = Height;
            double a, b;
            switch (Type)
            {
                case 0:
                    a = Area(image, x, y, x + w, y + h);
                    b = 0;
                    break;
                case 1:
                {
                    int h2 = h / 2;
                    a = Area(image, x, y + h2, x + w, y + h);
                    b = Area(image, x, y, x + w, y + h2);
                    break;
                }
                case 2:
                {
                    int w2 = w / 2;
                    a = Area(image, x + w2, y, x + w, y + h);
                    b = Area(image, x, y, x + w2, y + h);
                    break;
                }
                case 3:
                {
                    int w2 = w / 2, h2 = h / 2;
                    a = Area(image, x, y + h2, x + w2, y + h) + Area(image, x + w2, y, x + w, y + h2);
                    b = Area(image, x, y, x + w2, y + h2) + Area(image, x + w2, y + h2, x + w, y + h);
                    break;
                }
                case 4:
                {
                    int h3 = h / 3;
                    a = Area(image, x, y + h3, x + w, y + (2 * h3));
                    b = Area(image, x, y, x + w, y + h3) + Area(image, x, y + (2 * h3), x + w, y + h);
                    break;
                }
                default:
                {
                    int w3 = w / 3;
                    a = Area(image, x + w3, y, x + (2 * w3), y + h);
                    b = Area(image, x, y, x + w3, y + h) + Area(image, x + (2 * w3), y, x + w, y + h);
                    break;
                }
            }

            return Math.Log(1.0 + a) - Math.Log(1.0 + b);
        }

        /// <summary>The sum of rows [r1, r2) and bands [c1, c2).</summary>
        private static double Area(double[][] image, int r1, int c1, int r2, int c2)
        {
            if (r1 == r2 || c1 == c2)
                return 0;

            double[] row2 = image[r2 - 1];
            if (r1 == 0)
                return c1 == 0 ? row2[c2 - 1] : row2[c2 - 1] - row2[c1 - 1];

            double[] row1 = image[r1 - 1];
            return c1 == 0
                ? row2[c2 - 1] - row1[c2 - 1]
                : row2[c2 - 1] - row1[c2 - 1] - row2[c1 - 1] + row1[c1 - 1];
        }
    }

    /// <summary>An in-place radix-2 complex FFT of one fixed size.</summary>
    private sealed class Fft
    {
        private readonly int _size;
        private readonly int[] _reverse;
        private readonly double[] _cos;
        private readonly double[] _sin;

        public Fft(int size)
        {
            _size = size;
            int bits = (int)Math.Log2(size);
            _reverse = new int[size];
            for (int i = 0; i < size; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++)
                    r |= ((i >> b) & 1) << (bits - 1 - b);
                _reverse[i] = r;
            }

            _cos = new double[size / 2];
            _sin = new double[size / 2];
            for (int k = 0; k < size / 2; k++)
            {
                _cos[k] = Math.Cos(2 * Math.PI * k / size);
                _sin[k] = -Math.Sin(2 * Math.PI * k / size);
            }
        }

        public void Forward(double[] re, double[] im)
        {
            for (int i = 0; i < _size; i++)
            {
                int j = _reverse[i];
                if (j > i)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }

            for (int length = 2; length <= _size; length <<= 1)
            {
                int half = length >> 1;
                int step = _size / length;
                for (int start = 0; start < _size; start += length)
                {
                    for (int k = 0; k < half; k++)
                    {
                        double wr = _cos[k * step], wi = _sin[k * step];
                        int a = start + k, b = a + half;
                        double tr = (re[b] * wr) - (im[b] * wi);
                        double ti = (re[b] * wi) + (im[b] * wr);
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
                }
            }
        }
    }
}
