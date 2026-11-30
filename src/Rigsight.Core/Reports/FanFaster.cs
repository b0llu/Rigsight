namespace Rigsight.Core.Reports;

/// <summary>A stretch of temperatures at which a fan turned faster than its usual curve (°C), its speed there and its usual.</summary>
public sealed record FasterStretch(double From, double To, double Rpm, double Usual);

/// <summary>
/// Faster than usual at the same heat (1.24, the user check R10): where a fan's speed under steady heavy load sat clearly
/// over its usual curve, which is made of the same kind of minutes. An observation, never a warning: faster fans don't
/// need a look by themselves (slower ones are the insights').
/// </summary>
public static class FanFaster
{
    /// <summary>A degree counts with this many minutes, and the stretch with this many in all and this many degrees.</summary>
    public const int BinMinutes = 3, Minutes = 15, Degrees = 3;

    /// <summary>Over its usual by this share, and at least so many rpm.</summary>
    public const double Share = 0.06;
    public const int Rpm = 80;

    /// <param name="minutes">The period's minutes under steady heavy load: the temperature of the chip it follows, and its speed.</param>
    /// <param name="usual">Its usual curve (temperature, rpm), by temperature. No point further than its ends is judged.</param>
    public static FasterStretch? Find(IEnumerable<(double Temp, double Rpm)> minutes, IReadOnlyList<(double Temp, double Rpm)> usual)
    {
        if (usual.Count < 2) return null;
        var bins = minutes.Where(m => m.Rpm >= FanList.MinSpinRpm).GroupBy(m => (int)Math.Floor(m.Temp))
            .Select(g => (T: g.Key, N: g.Count(), Rpm: g.Average(x => x.Rpm))).Where(b => b.N >= BinMinutes)
            .Select(b => (b.T, b.N, b.Rpm, Usual: At(usual, b.T + 0.5))).OrderBy(b => b.T).ToList();
        FasterStretch? best = null;
        int most = 0;
        for (int i = 0; i < bins.Count;)
        {
            bool Fast(int k) => bins[k].Usual is double u && bins[k].Rpm - u >= Math.Max(Rpm, u * Share);
            if (!Fast(i)) { i++; continue; }
            int j = i + 1;
            while (j < bins.Count && bins[j].T - bins[j - 1].T <= 2 && Fast(j)) j++;
            var run = bins[i..j];
            int n = run.Sum(b => b.N);
            if (run.Count >= Degrees && n >= Minutes && n > most)
            {
                most = n;
                best = new FasterStretch(run[0].T, run[^1].T + 1, run.Sum(b => b.Rpm * b.N) / n, run.Sum(b => b.Usual!.Value * b.N) / n);
            }
            i = j;
        }
        return best;
    }

    /// <summary>The usual speed at a temperature, between the curve's points; null past its ends.</summary>
    public static double? At(IReadOnlyList<(double Temp, double Rpm)> usual, double temp)
    {
        for (int i = 1; i < usual.Count; i++)
            if (temp >= usual[i - 1].Temp && temp <= usual[i].Temp)
                return usual[i].Temp == usual[i - 1].Temp ? usual[i].Rpm
                    : usual[i - 1].Rpm + (usual[i].Rpm - usual[i - 1].Rpm) * (temp - usual[i - 1].Temp) / (usual[i].Temp - usual[i - 1].Temp);
        return null;
    }
}
