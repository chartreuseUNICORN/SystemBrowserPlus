namespace SbPlus.Core.Inspection;

/// <summary>
/// A connector on a pipe or duct. <paramref name="T"/> is its place along the axis, from 0 to 1.
/// <paramref name="Into"/> is true when it feeds the pipe, false when it draws from it, and null when
/// the model does not say.
/// </summary>
public sealed record FlowPort(double T, double Flow, bool? Into);

/// <summary>
/// The flow in one stretch of a tapped pipe or duct. Revit reports a single figure for the whole
/// element, but every tap changes what is left in it.
/// </summary>
public static class TappedFlow
{
    /// <summary>
    /// Flow at <paramref name="t"/>, counted from the end that carries the most: the inlet of a
    /// supply main, the outlet of a return main.
    /// </summary>
    public static double At(FlowPort endA, FlowPort endB, IReadOnlyList<FlowPort> taps, double t)
    {
        var net = taps.Sum(tap => tap.Into switch { true => tap.Flow, false => -tap.Flow, null => 0 });
        var main = Main(endA, endB, tapsFeed: net > 0);
        var mainFeeds = main.Into ?? net <= 0;

        var signed = mainFeeds ? main.Flow : -main.Flow;
        foreach (var tap in taps)
        {
            var isBefore = main.T <= t ? tap.T < t : tap.T > t;
            if (!isBefore) continue;

            // A tap of unknown direction is taken to do the opposite of the main end.
            signed += tap.Into ?? !mainFeeds ? tap.Flow : -tap.Flow;
        }

        return Math.Abs(signed);
    }

    private static FlowPort Main(FlowPort a, FlowPort b, bool tapsFeed)
    {
        if (Math.Abs(a.Flow - b.Flow) > 1e-6 * Math.Max(a.Flow, b.Flow))
            return a.Flow > b.Flow ? a : b;

        // Both ends report the same figure. What the taps draw came in, and what they feed goes out.
        return b.Into == !tapsFeed && a.Into != !tapsFeed ? b : a;
    }
}
