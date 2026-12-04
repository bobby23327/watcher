using Godot;
using System;
using System.IO;

public partial class BakeRunoffMaps : ResourceBake
{
    private const int Side = 512;
    private const uint Seed = 97421;
    private const string StreamsOutput = "res://world/weather/rain_surfaces/art/runoff_streams.png";
    private const string VeilOutput = "res://world/weather/rain_surfaces/art/runoff_veil.png";
    private const float SlopeGainU = 3.60f;
    private const float SlopeGainV = 2.60f;

    private readonly record struct CordSpec(
        float BaseU, float StartV, float LengthV, float HalfWidth, float Intensity,
        float DriftU, float SwayAmp, float SwayFreq, float SwayPhase, uint NoiseSeed);

    protected override void Bake()
    {
        EnsureOutputDirectory();
        var rng = new RandomNumberGenerator { Seed = Seed };
        var streams = new float[Side * Side];
        var beads = new float[Side * Side];
        var breakupNoise = BuildPeriodicFbmField(12, 8, 3, Seed + 71);
        var anchors = BuildCordAnchors(rng, 3);

        // Sparse, high-contrast pouring gouts + flying splash filaments with genuine dark air gaps between bursts.
        var heavyCords = CreateCords(rng, anchors, count: 14, minLen: 0.20f, maxLen: 0.44f,
            minWidth: 0.015f, maxWidth: 0.032f, minGain: 0.72f, maxGain: 1.00f, clusterChance: 0.90f);
        var midStreaks = CreateCords(rng, anchors, count: 32, minLen: 0.10f, maxLen: 0.28f,
            minWidth: 0.006f, maxWidth: 0.015f, minGain: 0.48f, maxGain: 0.90f, clusterChance: 0.74f);
        var fineFilaments = CreateCords(rng, anchors, count: 64, minLen: 0.05f, maxLen: 0.16f,
            minWidth: 0.0025f, maxWidth: 0.0068f, minGain: 0.34f, maxGain: 0.82f, clusterChance: 0.58f);

        PaintCords(streams, heavyCords, breakupNoise, erosion: 0.62f);
        PaintCords(streams, midStreaks, breakupNoise, erosion: 0.46f);
        PaintCords(streams, fineFilaments, breakupNoise, erosion: 0.28f);
        PaintCordBeads(beads, rng, heavyCords);
        PaintCordBeads(beads, rng, midStreaks, minCount: 2, maxCount: 4);
        PaintScatterBeads(beads, rng, 150);

        ShapeContrast(streams, 1.24f);
        NormalizeRange(streams, 0.0f, 0.99f);
        NormalizeRange(beads, 0.0f, 0.99f);

        var relief = BuildRelief(streams, beads);
        var blurredCore = BuildBlurredHalo(streams, beads);
        var softSpray = BuildSoftSpray(streams);
        var surgeWaves = BuildSurgeWaves();
        var gustCurl = BlurPeriodic(BuildPeriodicFbmField(4, 3, 3, Seed + 227), 6.0f, 6.0f);
        NormalizeRange(gustCurl, 0.05f, 0.95f);

        SaveStreams(streams, beads, relief);
        SaveVeil(softSpray, blurredCore, surgeWaves, gustCurl);
        GD.Print($"Baked sparse discrete-stream runoff textures ({Side}x{Side}) to {StreamsOutput} and {VeilOutput}.");
        Quit();
    }

    private static void EnsureOutputDirectory()
    {
        string directory = Path.GetDirectoryName(ProjectSettings.GlobalizePath(StreamsOutput))!;
        Directory.CreateDirectory(directory);
    }

    private static float[] BuildCordAnchors(RandomNumberGenerator rng, int count)
    {
        var anchors = new float[count];
        for (int i = 0; i < count; i++)
            anchors[i] = Wrap01((i + rng.RandfRange(0.14f, 0.86f)) / count);
        return anchors;
    }

    private static CordSpec[] CreateCords(RandomNumberGenerator rng, float[] anchors, int count,
        float minLen, float maxLen, float minWidth, float maxWidth, float minGain, float maxGain, float clusterChance)
    {
        var specs = new CordSpec[count];
        for (int i = 0; i < count; i++)
        {
            float baseU = rng.Randf() < clusterChance
                ? Wrap01(anchors[rng.RandiRange(0, anchors.Length - 1)] + rng.RandfRange(-0.075f, 0.075f))
                : rng.Randf();
            float length = rng.RandfRange(minLen, maxLen);
            specs[i] = new CordSpec(
                baseU,
                StartV: rng.Randf(),
                LengthV: length,
                HalfWidth: rng.RandfRange(minWidth, maxWidth),
                Intensity: rng.RandfRange(minGain, maxGain),
                DriftU: rng.RandfRange(-0.024f, 0.024f) * length,
                SwayAmp: rng.RandfRange(0.0025f, 0.010f) * Mathf.Sqrt(length),
                SwayFreq: rng.RandfRange(0.35f, 0.85f),
                SwayPhase: rng.RandfRange(0f, Mathf.Tau),
                NoiseSeed: (uint)rng.Randi());
        }
        return specs;
    }

    private static void PaintCords(float[] target, CordSpec[] specs, float[] breakupNoise, float erosion)
    {
        foreach (var c in specs) PaintSingleCord(target, c, breakupNoise, erosion);
    }

    private static void PaintSingleCord(float[] target, in CordSpec c, float[] breakupNoise, float erosion)
    {
        int rows = Mathf.Clamp(Mathf.CeilToInt(c.LengthV * Side), 4, Side);
        int startRow = Mathf.FloorToInt(c.StartV * Side);
        for (int step = 0; step < rows; step++)
        {
            int y = Mathf.PosMod(startRow + step, Side);
            float along = (step + 0.5f) / rows;
            float envelope = CordEnvelope(along);
            float widthScale = Mathf.Lerp(0.42f, 1.18f, Mathf.SmoothStep(0.0f, 0.75f, along))
                * (1f - 0.52f * Mathf.SmoothStep(0.84f, 1.0f, along));
            float centerU = CordCenterU(c, along);
            StampCordSlice(target, breakupNoise, y, centerU, c.HalfWidth * widthScale, c.Intensity * envelope, erosion, c.NoiseSeed);
        }
    }

    private static float CordCenterU(in CordSpec c, float along) =>
        Wrap01(c.BaseU + c.DriftU * along + c.SwayAmp * Mathf.Sin(along * Mathf.Tau * c.SwayFreq + c.SwayPhase));

    private static float CordEnvelope(float along) =>
        Mathf.SmoothStep(0.0f, 0.48f, along) * (1f - Mathf.SmoothStep(0.82f, 1.0f, along));

    private static void StampCordSlice(float[] target, float[] breakupNoise, int y, float centerU,
        float halfWidthU, float peak, float erosion, uint noiseSeed)
    {
        int centerPx = Mathf.FloorToInt(centerU * Side);
        int radiusPx = Mathf.Max(2, Mathf.CeilToInt(halfWidthU * Side * 2.4f));
        float invHalfWidth = 1f / Mathf.Max(halfWidthU, 0.0005f);
        int shiftX = (int)(noiseSeed & 511u);
        int shiftY = (int)((noiseSeed >> 9) & 511u);
        for (int dx = -radiusPx; dx <= radiusPx; dx++)
        {
            int x = Mathf.PosMod(centerPx + dx, Side);
            float du = PeriodicDelta((x + 0.5f) / Side - centerU) * invHalfWidth;
            float core = Mathf.Exp(-du * du * 1.55f);
            float n = breakupNoise[Index(x + shiftX, y + shiftY)];
            float torn = Mathf.Clamp((core - erosion * (1f - n) * 0.58f) / Mathf.Max(1f - erosion * 0.42f, 0.24f), 0f, 1f);
            float value = peak * torn;
            int idx = y * Side + x;
            target[idx] = 1f - (1f - target[idx]) * (1f - value * 0.88f);
        }
    }

    private static void PaintCordBeads(float[] beads, RandomNumberGenerator rng, CordSpec[] cords, int minCount = 5, int maxCount = 9)
    {
        foreach (var c in cords)
        {
            int count = rng.RandiRange(minCount, maxCount);
            for (int i = 0; i < count; i++)
            {
                // Concentrate detached droplets near the shattering lower tail of each falling gout.
                float along = rng.RandfRange(0.24f, 1.18f);
                float v = Wrap01(c.StartV + along * c.LengthV);
                float spread = Mathf.Lerp(0.014f, 0.042f, Mathf.Clamp(along, 0f, 1f));
                float u = Wrap01(CordCenterU(c, Mathf.Clamp(along, 0f, 1f)) + rng.RandfRange(-spread, spread));
                float rx = rng.RandfRange(0.0055f, 0.014f);
                float headRy = rx * rng.RandfRange(1.5f, 2.3f);
                float tailRy = headRy * rng.RandfRange(2.8f, 5.2f);
                StampTeardrop(beads, u, v, rx, headRy, tailRy, rng.RandfRange(0.68f, 1.0f));
            }
        }
    }

    private static void PaintScatterBeads(float[] beads, RandomNumberGenerator rng, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float u = rng.Randf();
            float v = rng.Randf();
            float rx = rng.RandfRange(0.003f, 0.009f);
            float headRy = rx * rng.RandfRange(1.6f, 2.5f);
            float tailRy = headRy * rng.RandfRange(2.4f, 5.0f);
            StampTeardrop(beads, u, v, rx, headRy, tailRy, rng.RandfRange(0.42f, 0.94f));
        }
    }

    private static void StampTeardrop(float[] target, float cu, float cv, float rx, float headRy, float tailRy, float peak)
    {
        int cx = Mathf.FloorToInt(cu * Side), cy = Mathf.FloorToInt(cv * Side);
        int radX = Mathf.Max(2, Mathf.CeilToInt(rx * Side * 2.2f));
        int radUp = Mathf.Max(3, Mathf.CeilToInt(tailRy * Side * 2.0f));
        int radDown = Mathf.Max(2, Mathf.CeilToInt(headRy * Side * 2.2f));
        for (int dy = -radUp; dy <= radDown; dy++)
        {
            int y = Mathf.PosMod(cy + dy, Side);
            float ov = PeriodicDelta((y + 0.5f) / Side - cv);
            float ry = ov >= 0f ? headRy : tailRy;
            float taper = ov < 0f ? Mathf.Lerp(1f, 0.28f, Mathf.Clamp(-ov / tailRy, 0f, 1f)) : 1f;
            float localRx = rx * taper;
            for (int dx = -radX; dx <= radX; dx++)
            {
                int x = Mathf.PosMod(cx + dx, Side);
                float ou = PeriodicDelta((x + 0.5f) / Side - cu);
                float r2 = (ou * ou) / (localRx * localRx) + (ov * ov) / (ry * ry);
                float val = peak * Mathf.Exp(-2.15f * r2);
                int idx = y * Side + x;
                target[idx] = Mathf.Max(target[idx], val);
            }
        }
    }

    private static float[] BuildRelief(float[] streams, float[] beads)
    {
        var combined = new float[Side * Side];
        for (int i = 0; i < combined.Length; i++)
            combined[i] = Mathf.Clamp(0.70f * streams[i] + 0.56f * beads[i], 0f, 1.24f);
        return BlurPeriodic(combined, 0.80f, 1.05f);
    }

    private static float[] BuildBlurredHalo(float[] streams, float[] beads)
    {
        var source = new float[Side * Side];
        for (int i = 0; i < source.Length; i++)
            source[i] = Mathf.Clamp(0.82f * streams[i] + 0.40f * beads[i], 0f, 1f);
        var blurred = BlurPeriodic(source, 8.5f, 20.0f);
        ShapeContrast(blurred, 1.35f);
        NormalizeRange(blurred, 0.0f, 0.98f);
        return blurred;
    }

    private static float[] BuildSoftSpray(float[] streams)
    {
        var softStreams = BlurPeriodic(streams, 5.0f, 13.5f);
        var wisps = BuildPeriodicFbmField(5, 4, 3, Seed + 353);
        var shred = BuildPeriodicFbmField(11, 7, 2, Seed + 409);
        var spray = new float[Side * Side];
        for (int i = 0; i < spray.Length; i++)
        {
            float billow = Mathf.Pow(Mathf.Clamp(0.55f * wisps[i] + 0.45f * shred[i], 0f, 1f), 1.45f);
            // Anchor wispy spray tightly around actual pouring gouts so gaps stay genuinely clear air.
            spray[i] = Mathf.Clamp(softStreams[i] * (0.35f + 1.35f * billow) + billow * 0.14f, 0f, 1f);
        }
        var blurred = BlurPeriodic(spray, 3.2f, 8.5f);
        ShapeContrast(blurred, 1.28f);
        NormalizeRange(blurred, 0.0f, 0.98f);
        return blurred;
    }

    private static float[] BuildSurgeWaves()
    {
        var primary = BuildPeriodicFbmField(2, 4, 3, Seed + 281);
        var secondary = BuildPeriodicFbmField(4, 9, 2, Seed + 521);
        var waves = new float[Side * Side];
        for (int i = 0; i < waves.Length; i++)
            waves[i] = Mathf.Clamp(0.62f * primary[i] + 0.38f * secondary[i], 0f, 1f);
        var blurred = BlurPeriodic(waves, 6.5f, 10.5f);
        ShapeContrast(blurred, 1.42f);
        NormalizeRange(blurred, 0.0f, 0.99f);
        return blurred;
    }

    private static void ShapeContrast(float[] data, float gamma)
    {
        for (int i = 0; i < data.Length; i++)
            data[i] = Mathf.Pow(Mathf.Clamp(data[i], 0f, 1f), gamma);
    }

    private static float[] BuildPeriodicFbmField(int fx, int fy, int octaves, uint seed)
    {
        var field = new float[Side * Side];
        for (int y = 0; y < Side; y++)
        {
            float v = (y + 0.5f) / Side;
            for (int x = 0; x < Side; x++)
                field[y * Side + x] = PeriodicFbm((x + 0.5f) / Side, v, fx, fy, octaves, seed);
        }
        return field;
    }

    private static void SaveStreams(float[] streams, float[] beads, float[] relief)
    {
        var bytes = new byte[Side * Side * 4];
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            int idx = y * Side + x;
            float dx = relief[Index(x + 1, y)] - relief[Index(x - 1, y)];
            float dy = relief[Index(x, y + 1)] - relief[Index(x, y - 1)];
            int p = idx * 4;
            bytes[p] = Quantize(streams[idx]);
            bytes[p + 1] = Quantize(beads[idx]);
            bytes[p + 2] = Quantize(0.5f + SlopeGainU * dx);
            bytes[p + 3] = Quantize(0.5f + SlopeGainV * dy);
        }
        WritePng(bytes, StreamsOutput);
    }

    private static void SaveVeil(float[] softSpray, float[] blurredCore, float[] surgeWaves, float[] gustCurl)
    {
        var bytes = new byte[Side * Side * 4];
        for (int i = 0; i < Side * Side; i++)
        {
            int p = i * 4;
            bytes[p] = Quantize(softSpray[i]);
            bytes[p + 1] = Quantize(blurredCore[i]);
            bytes[p + 2] = Quantize(surgeWaves[i]);
            bytes[p + 3] = Quantize(gustCurl[i]);
        }
        WritePng(bytes, VeilOutput);
    }

    private static void WritePng(byte[] bytes, string path)
    {
        using var image = Image.CreateFromData(Side, Side, false, Image.Format.Rgba8, bytes);
        var error = image.SavePng(path);
        if (error != Error.Ok) throw new IOException($"Cannot save {path}: {error}.");
    }

    private static float PeriodicFbm(float u, float v, int freqX, int freqY, int octaves, uint seed)
    {
        float sum = 0f, norm = 0f, amp = 1f;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * PeriodicValueNoise(u, v, freqX << o, freqY << o, seed + (uint)(o * 7919));
            norm += amp;
            amp *= 0.5f;
        }
        return sum / norm;
    }

    private static float PeriodicValueNoise(float u, float v, int freqX, int freqY, uint seed)
    {
        float x = u * freqX, y = v * freqY;
        int x0 = Mathf.PosMod(Mathf.FloorToInt(x), freqX);
        int y0 = Mathf.PosMod(Mathf.FloorToInt(y), freqY);
        int x1 = (x0 + 1) % freqX;
        int y1 = (y0 + 1) % freqY;
        float tx = Quintic(x - Mathf.Floor(x));
        float ty = Quintic(y - Mathf.Floor(y));
        float n00 = ToUnit(Hash(x0, y0, seed));
        float n10 = ToUnit(Hash(x1, y0, seed));
        float n01 = ToUnit(Hash(x0, y1, seed));
        float n11 = ToUnit(Hash(x1, y1, seed));
        return Mathf.Lerp(Mathf.Lerp(n00, n10, tx), Mathf.Lerp(n01, n11, tx), ty);
    }

    private static float[] BlurPeriodic(float[] source, float sigmaX, float sigmaY) =>
        BlurAxis(BlurAxis(source, sigmaX, horizontal: true), sigmaY, horizontal: false);

    private static float[] BlurAxis(float[] source, float sigma, bool horizontal)
    {
        int radius = Mathf.Max(1, Mathf.CeilToInt(sigma * 2.5f));
        var kernel = BuildGaussianKernel(radius, sigma);
        var destination = new float[Side * Side];
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            float total = 0f;
            for (int k = -radius; k <= radius; k++)
            {
                int sx = horizontal ? Mathf.PosMod(x + k, Side) : x;
                int sy = horizontal ? y : Mathf.PosMod(y + k, Side);
                total += source[sy * Side + sx] * kernel[k + radius];
            }
            destination[y * Side + x] = total;
        }
        return destination;
    }

    private static float[] BuildGaussianKernel(int radius, float sigma)
    {
        var kernel = new float[radius * 2 + 1];
        float invTwoSigmaSq = 1f / (2f * sigma * sigma);
        float sum = 0f;
        for (int k = -radius; k <= radius; k++)
        {
            float weight = Mathf.Exp(-k * k * invTwoSigmaSq);
            kernel[k + radius] = weight;
            sum += weight;
        }
        for (int i = 0; i < kernel.Length; i++) kernel[i] /= sum;
        return kernel;
    }

    private static void NormalizeRange(float[] data, float targetMin, float targetMax)
    {
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] < min) min = data[i];
            if (data[i] > max) max = data[i];
        }
        float invSpan = max > min + 1e-6f ? (targetMax - targetMin) / (max - min) : 0f;
        for (int i = 0; i < data.Length; i++)
            data[i] = targetMin + (data[i] - min) * invSpan;
    }

    private static float PeriodicDelta(float delta) => delta - Mathf.Round(delta);
    private static float Quintic(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);
    private static float Wrap01(float value) => value - Mathf.Floor(value);
    private static int Index(int x, int y) => Mathf.PosMod(y, Side) * Side + Mathf.PosMod(x, Side);
    private static byte Quantize(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp(value, 0f, 1f) * 255f);
    private static float ToUnit(uint hash) => (hash & 0x00FFFFFFu) / 16777215f;

    private static uint Hash(int x, int y, uint seed)
    {
        uint h = seed ^ (uint)(x * 374761393) ^ (uint)(y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }
}
