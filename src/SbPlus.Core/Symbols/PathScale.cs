using System.Globalization;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols;

/// <summary>Scales and moves the path data of a symbol.</summary>
internal static class PathScale
{
    public static string Apply(string data, double sx, double sy, double dx = 0, double dy = 0)
    {
        var words = data.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(words.Length);
        for (var i = 0; i < words.Length;)
        {
            var command = words[i++];
            result.Add(command);
            if (command == "Z") continue;
            if (command == "A")
            {
                // An arc that only moves keeps its radii to the last digit, on which its centre can depend.
                var (rx, ry, angle) = Ellipse(Number(i), Number(i + 1), Number(i + 2), sx, sy);
                result.AddRange(sx == 1 && sy == 1 ? words.Skip(i).Take(5) : [Text(rx), Text(ry), Text(angle), words[i + 3], words[i + 4]]);
                i += 5;
            }

            result.Add(Text(Number(i) * sx + dx));
            result.Add(Text(Number(i + 1) * sy + dy));
            i += 2;
        }

        return string.Join(" ", result);

        double Number(int at) => double.Parse(words[at], CultureInfo.InvariantCulture);
    }

    /// <summary>Where the lines and arcs of a path start and end.</summary>
    public static IEnumerable<(double X, double Y)> Ends(string data)
    {
        var words = data.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i] == "Z") continue;
            if (words[i] == "A") i += 5;
            yield return (double.Parse(words[i + 1], CultureInfo.InvariantCulture), double.Parse(words[i + 2], CultureInfo.InvariantCulture));
            i += 2;
        }
    }

    /// <summary>A coordinate as short text; adding zero turns -0 into 0.</summary>
    public static string Text(double value) => NumberText.Invariant($"{Math.Round(value, 4) + 0.0}");

    /// <summary>An ellipse stays one when it is stretched, but a slanted one gets another slant.</summary>
    internal static (double Rx, double Ry, double Degrees) Ellipse(double rx, double ry, double degrees, double sx, double sy)
    {
        if (sx == sy) return (rx * sx, ry * sx, degrees);

        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        double ux = rx * cos * sx, uy = rx * sin * sy, vx = -ry * sin * sx, vy = ry * cos * sy;
        double a = ux * ux + vx * vx, b = ux * uy + vx * vy, c = uy * uy + vy * vy;
        if (Math.Abs(b) < 1e-9 * (a + c)) return (Math.Sqrt(a), Math.Sqrt(c), 0);

        double middle = (a + c) / 2, spread = Math.Sqrt((a - c) * (a - c) / 4 + b * b);
        return (Math.Sqrt(middle + spread), Math.Sqrt(Math.Max(0, middle - spread)), Math.Atan2(2 * b, a - c) * 90 / Math.PI);
    }
}
