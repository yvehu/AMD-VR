using UnityEngine;

/// <summary>How an eye's vision loss is laid out.</summary>
public enum BlindSpotPattern
{
    /// <summary>One blind spot centred on gaze (late AMD, geographic atrophy). Size = its diameter.</summary>
    Central,
    /// <summary>Several small blind spots scattered around gaze (e.g. early AMD). Size = radius of the area they fall in.</summary>
    Scattered,
    /// <summary>One larger blind spot, not necessarily centred, plus a few small ones. Size = radius of the area.</summary>
    LargeAndSmall,
}

/// <summary>
/// One blind spot within an eye's mask, in degrees, measured in that eye's view from its gaze
/// (x right, y up). The core is a circle plus 2-, 3-, 4- and 5-lobed bumps, surrounded by a
/// distortion ring and a blur that fades out.
/// </summary>
public struct AMDBlob
{
    public Vector2 offsetDeg;          // centre, relative to gaze
    public float baseRadius;           // core radius before the bumps
    public Vector4 amplitudes, phases; // the bumps
    public float ring;                 // distortion ring width outside the core
    public float edge;                 // soft edge of the core
    public float blurOuter;            // blur reach from the spot's centre
    public float warpAmp;              // distortion strength
    public float fillPad;              // how far outside the core the surround fill samples

    /// <summary>Core radius (deg) in direction th of the eye's view (0 = right, pi/2 = up), as the shader draws it.</summary>
    public float Outline(float th)
        => baseRadius * (1f + amplitudes.x * Mathf.Sin(2f * th + phases.x) + amplitudes.y * Mathf.Sin(3f * th + phases.y)
                            + amplitudes.z * Mathf.Sin(4f * th + phases.z) + amplitudes.w * Mathf.Sin(5f * th + phases.w));

    /// <summary>Largest core radius in any direction.</summary>
    public float Widest => baseRadius * (1f + amplitudes.x + amplitudes.y + amplitudes.z + amplitudes.w);

    /// <summary>Radius around the centre that this spot can change at all (core, ring, blur).</summary>
    public float Obscured => Mathf.Max(blurOuter, Widest + Mathf.Max(edge, ring));

    /// <summary>Padding outside the core that aids must clear: the wider of edge and ring, plus 1.5 deg for gaze error.</summary>
    public float Pad => Mathf.Max(edge, ring) + 1.5f;

    /// <summary>
    /// How far (deg from this eye's gaze) the padded spot reaches in a view direction (x right, y up).
    /// For "below" this is the spot's lowest point plus padding.
    /// </summary>
    public float Reach(Vector2 direction, float padding)
    {
        float best = float.MinValue;
        for (int i = 0; i < 180; i++)
        {
            float th = i * (2f * Mathf.PI / 180f);
            float along = Mathf.Cos(th) * direction.x + Mathf.Sin(th) * direction.y;
            best = Mathf.Max(best, (Outline(th) + padding) * along);
        }
        return offsetDeg.x * direction.x + offsetDeg.y * direction.y + best;
    }
}

/// <summary>
/// Builds an eye's blind spots from its settings. The same settings always give the same layout,
/// so a participant's pattern can be reproduced from the seed.
/// </summary>
internal static class AMDBlindSpots
{
    /// <summary>Most spots one eye can have (the shader's array size).</summary>
    internal const int MaxBlobs = 8;

    const float SmallMin = 1.5f, SmallMax = 3f;    // small spot core radius (deg)
    const float LargeMin = 4f, LargeMax = 6f;      // large spot core radius (deg)
    const float SmallRing = 1f, SmallEdge = .5f;   // small spots: thin ring, sharper edge
    const float Gap = .5f;                         // minimum gap between spots' rings (deg)

    /// <summary>Fills <paramref name="into"/> and returns how many spots there are.</summary>
    /// <param name="size">Central: blind-spot diameter. Scattered / LargeAndSmall: radius of the area around gaze.</param>
    internal static int Generate(BlindSpotPattern pattern, float size, int seed, float irregularity, float distortion,
        float edge, float warpWidth, float warpAmplitude, float blurOuterRadius, AMDBlob[] into)
    {
        if (size <= 0f || into == null || into.Length < MaxBlobs)
            return 0;
        var rng = new System.Random(seed);
        float warp = warpAmplitude * Mathf.Max(0f, distortion);

        if (pattern == BlindSpotPattern.Central)
        {
            // Same draws and the same look as the original single blind spot.
            var spot = new AMDBlob { baseRadius = size * .5f, ring = warpWidth, edge = edge,
                blurOuter = blurOuterRadius, warpAmp = warp, fillPad = edge + 1.5f };
            Bumps(rng, irregularity, ref spot);
            into[0] = spot;
            return 1;
        }

        // Draw the number of spots once, then try a few layouts and keep the first that fits them all
        // (or the one that fits the most). Still fully determined by the seed.
        int wanted = pattern == BlindSpotPattern.Scattered ? 5 + rng.Next(3) : 2 + rng.Next(3);
        var trial = new AMDBlob[MaxBlobs];
        int bestCount = 0;
        for (int layout = 0; layout < 20 && bestCount < wanted + (pattern == BlindSpotPattern.LargeAndSmall ? 1 : 0); layout++)
        {
            int count = Layout(rng, pattern, size, irregularity, edge, warpWidth, warp, wanted, trial);
            if (count <= bestCount) continue;
            bestCount = count;
            System.Array.Copy(trial, into, count);
        }
        return bestCount;
    }

    static int Layout(System.Random rng, BlindSpotPattern pattern, float size, float irregularity, float edge,
        float warpWidth, float warp, int wanted, AMDBlob[] into)
    {
        int count = 0;
        if (pattern == BlindSpotPattern.LargeAndSmall)
        {
            // Kept small enough to fit inside the area even with strong bumps.
            float cap = .45f * size;
            float radius = Range(rng, Mathf.Min(LargeMin, .8f * cap), Mathf.Min(LargeMax, cap));
            var large = Spot(rng, radius, irregularity, edge, Mathf.Clamp(radius / 3f, SmallRing, warpWidth), warp);
            // Not necessarily central: anywhere within the inner 40% of the area, but fully inside it.
            float maxOffset = Mathf.Min(.4f * size, size - Extent(large));
            Place(rng, ref large, Mathf.Max(0f, maxOffset));
            into[count++] = large;
        }

        for (int n = 0; n < wanted && count < MaxBlobs; n++)
        {
            const int attempts = 200;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                // If space is tight (small area), later attempts try smaller spots.
                float largest = SmallMax - (SmallMax - SmallMin) * attempt / attempts;
                var small = Spot(rng, Range(rng, SmallMin, largest), irregularity, SmallEdge, SmallRing, warp);
                float maxOffset = size - Extent(small);
                if (maxOffset < 0f) continue;
                Place(rng, ref small, maxOffset);
                if (!Overlaps(small, into, count))
                {
                    into[count++] = small;
                    break;
                }
            }
        }
        return count;
    }

    static AMDBlob Spot(System.Random rng, float baseRadius, float irregularity, float edge, float ring, float warp)
    {
        var spot = new AMDBlob { baseRadius = baseRadius, ring = ring, edge = edge, warpAmp = warp,
            fillPad = edge + Mathf.Min(1.5f, .75f * ring) };
        Bumps(rng, irregularity, ref spot);
        spot.blurOuter = spot.Widest + 2f * ring;
        return spot;
    }

    /// <summary>The irregular outline: four amplitudes, then four phases (the original draw order).</summary>
    static void Bumps(System.Random rng, float irregularity, ref AMDBlob spot)
    {
        float Amp() => (float)rng.NextDouble() * irregularity;
        float Phase() => (float)(rng.NextDouble() * 2 * Mathf.PI);
        spot.amplitudes = new Vector4(Amp(), Amp() * .7f, Amp() * .5f, Amp() * .35f);
        spot.phases = new Vector4(Phase(), Phase(), Phase(), Phase());
    }

    /// <summary>Uniformly at random inside a disc of the given radius around gaze.</summary>
    static void Place(System.Random rng, ref AMDBlob spot, float maxOffset)
    {
        float r = maxOffset * Mathf.Sqrt((float)rng.NextDouble());
        float a = (float)(rng.NextDouble() * 2 * Mathf.PI);
        spot.offsetDeg = new Vector2(r * Mathf.Cos(a), r * Mathf.Sin(a));
    }

    static float Extent(AMDBlob spot) => spot.Widest + spot.ring;

    static bool Overlaps(AMDBlob spot, AMDBlob[] placed, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vector2 d = spot.offsetDeg - placed[i].offsetDeg;
            if (d.magnitude < Extent(spot) + Extent(placed[i]) + Gap)
                return true;
        }
        return false;
    }

    static float Range(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);
}
