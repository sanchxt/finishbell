using System.Globalization;
using System.Text.RegularExpressions;

namespace Finishbell.Services;

/// <summary>Calculates what is typed into the search: 12*(3+4), 18% of 2400, 5 miles in km. Nothing leaves the PC, so there are no currencies.</summary>
static partial class Sums
{
    // Each unit as how much it is of the first one in its group.
    static readonly (string Kind, double Size, string Name, string[] Words)[] Units =
    [
        ("length", 1, "m", ["m", "meter", "meters", "metre", "metres"]), ("length", 1000, "km", ["km", "kilometer", "kilometers", "kilometre", "kilometres"]), ("length", .01, "cm", ["cm", "centimeter", "centimeters", "centimetre", "centimetres"]), ("length", .001, "mm", ["mm", "millimeter", "millimeters", "millimetre", "millimetres"]),
        ("length", 1609.344, "miles", ["mi", "mile", "miles"]), ("length", .9144, "yards", ["yd", "yard", "yards"]), ("length", .3048, "feet", ["ft", "foot", "feet"]), ("length", .0254, "inches", ["inch", "inches", "\""]), ("length", 1852, "nautical miles", ["nmi"]),
        ("weight", 1, "kg", ["kg", "kilo", "kilos", "kilogram", "kilograms"]), ("weight", .001, "g", ["g", "gram", "grams"]), ("weight", 1e-6, "mg", ["mg"]), ("weight", 1000, "t", ["t", "tonne", "tonnes"]), ("weight", .45359237, "lb", ["lb", "lbs", "pound", "pounds"]), ("weight", .028349523125, "oz", ["oz", "ounce", "ounces"]), ("weight", 6.35029318, "stone", ["st", "stone"]),
        ("volume", 1, "l", ["l", "liter", "liters", "litre", "litres"]), ("volume", .001, "ml", ["ml"]), ("volume", .01, "cl", ["cl"]), ("volume", 3.785411784, "US gallons", ["gal", "gallon", "gallons"]), ("volume", .2365882365, "US cups", ["cup", "cups"]), ("volume", .473176473, "US pints", ["pint", "pints"]), ("volume", .01478676478125, "tablespoons", ["tbsp"]), ("volume", .00492892159375, "teaspoons", ["tsp"]), ("volume", .0295735295625, "US fl oz", ["floz"]),
        ("time", 1, "s", ["s", "sec", "secs", "second", "seconds"]), ("time", .001, "ms", ["ms"]), ("time", 60, "min", ["min", "mins", "minute", "minutes"]), ("time", 3600, "h", ["h", "hr", "hrs", "hour", "hours"]), ("time", 86400, "days", ["d", "day", "days"]), ("time", 604800, "weeks", ["week", "weeks"]), ("time", 31557600, "years", ["year", "years"]),
        ("data", 1, "bytes", ["b", "byte", "bytes"]), ("data", 1e3, "KB", ["kb"]), ("data", 1e6, "MB", ["mb"]), ("data", 1e9, "GB", ["gb"]), ("data", 1e12, "TB", ["tb"]), ("data", 1024, "KiB", ["kib"]), ("data", 1048576, "MiB", ["mib"]), ("data", 1073741824, "GiB", ["gib"]), ("data", 1099511627776, "TiB", ["tib"]), ("data", 125000, "Mbit", ["mbit"]), ("data", 125e6, "Gbit", ["gbit"]),
        ("speed", 1, "m/s", ["m/s", "mps"]), ("speed", 1 / 3.6, "km/h", ["km/h", "kmh", "kph"]), ("speed", .44704, "mph", ["mph"]), ("speed", 1852 / 3600.0, "knots", ["kn", "knot", "knots"]),
        ("area", 1, "m²", ["m2", "m²", "sqm"]), ("area", 1e6, "km²", ["km2", "km²"]), ("area", 1e4, "hectares", ["ha", "hectare", "hectares"]), ("area", 4046.8564224, "acres", ["acre", "acres"]), ("area", .09290304, "sq ft", ["sqft", "ft2"]),
        ("heat", 0, "°C", ["c", "°c", "celsius"]), ("heat", 1, "°F", ["f", "°f", "fahrenheit"]), ("heat", 2, "K", ["k", "kelvin"]),
    ];
    static (string Kind, double Size, string Name)? Unit(string s) { foreach (var u in Units) if (u.Words.Contains(s)) return (u.Kind, u.Size, u.Name); return null; }

    /// <summary>The question and its answer, or null when this is not something to calculate.</summary>
    public static (string Ask, string Answer)? Solve(string text, CultureInfo? c = null)
    {
        c ??= CultureInfo.CurrentCulture; text = text.Trim().TrimEnd('=').Trim(); if (text.Length is < 3 or > 200) return null; string t = text.ToLowerInvariant();
        if (Change().Match(t) is { Success: true } m && Unit(m.Groups[2].Value) is { } from && Unit(m.Groups[3].Value) is { } to && from.Kind == to.Kind && Value(m.Groups[1].Value, c) is { } n)
        {
            double r = from.Kind != "heat" ? n * from.Size / to.Size : (from.Size switch { 1 => (n - 32) / 1.8, 2 => n - 273.15, _ => n }) is var deg && to.Size == 1 ? deg * 1.8 + 32 : to.Size == 2 ? deg + 273.15 : deg;
            return ($"{Show(n, c)} {from.Name}", $"{Show(r, c)} {to.Name}");
        }
        // A date or a phone number looks like a sum too, so it takes more than numbers and dashes.
        if (!t.Any(char.IsAsciiDigit) && !t.Contains("pi") || !t.AsSpan(1).ContainsAny("+*/^%×÷(") && !Words().IsMatch(t) && !Minus().IsMatch(t) || Date().IsMatch(t)) return null;
        return Value(t, c) is { } v ? (text, Show(v, c)) : null;
    }
    [GeneratedRegex(@"^(.+?)\s*([a-z°²""/0-9]*[a-z°²""][²2]?)\s+(?:in|to|as|into|=)\s+([a-z°²""/]+[²2]?)$")] private static partial Regex Change();
    [GeneratedRegex(@"\d\s*%|\bof\b|\bsqrt\b|\bsin\b|\bcos\b|\btan\b|\blog\b|\bln\b|\babs\b|\bround\b|\d\s*x\s*\d")] private static partial Regex Words();
    [GeneratedRegex(@"^\s*-?[\d.,]+(\s+-\s+|-)[\d.,]+\s*$")] private static partial Regex Minus();
    [GeneratedRegex(@"^\d{1,4}([-/.])\d{1,2}\1\d{1,4}$")] private static partial Regex Date();

    static double? Value(string s, CultureInfo c) { try { var p = new Reader(s.Replace('×', '*').Replace('÷', '/').Replace('−', '-'), c); double v = p.Sum(); return p.Done && double.IsFinite(v) ? v : null; } catch (FormatException) { return null; } }
    static string Show(double v, CultureInfo c)
    {
        if (v != 0 && (Math.Abs(v) >= 1e15 || Math.Abs(v) < 1e-6)) return v.ToString("0.######e+0", c); double r = Math.Abs(v) < 1e9 ? (double)Math.Round((decimal)v, 10) : v; // 0.1+0.2 is 0.3
        int whole = (int)Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, Math.Abs(r)))) + 1); return r.ToString("#,0." + new string('#', Math.Clamp(10 - whole, 0, 8)), c);
    }

    ref struct Reader(string s, CultureInfo c)
    {
        int _i, _deep; readonly char _point = c.NumberFormat.NumberDecimalSeparator is [var p] ? p : '.'; void Skip() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; } public bool Done { get { Skip(); return _i == s.Length; } }
        bool Eat(char x) { Skip(); if (_i < s.Length && s[_i] == x) { _i++; return true; } return false; }
        bool Word(string w) { Skip(); if (string.CompareOrdinal(s, _i, w, 0, w.Length) != 0 || _i + w.Length < s.Length && char.IsLetter(s[_i + w.Length])) return false; _i += w.Length; return true; }
        /// <summary>2400 + 18% adds 18% of 2400, the way people say it.</summary>
        public double Sum()
        {
            if (++_deep > 60) throw new FormatException(); double a = Times(out _); while (true) { int sign = Eat('+') ? 1 : Eat('-') ? -1 : 0; if (sign == 0) { _deep--; return a; } double b = Times(out bool part); a += sign * (part ? a * b : b); }
        }
        double Times(out bool part)
        {
            double a = Sign(out part);
            while (true) { if (Eat('*') || Word("x")) a *= Sign(out _); else if (Eat('/')) a /= Sign(out _); else if (Word("of")) a *= Sign(out _); else if (Word("mod")) a %= Sign(out _); else return a; part = false; }
        }
        double Sign(out bool part) { part = false; if (++_deep > 60) throw new FormatException(); double v = Eat('-') ? -Sign(out part) : Eat('+') ? Sign(out part) : Power(out part); _deep--; return v; }
        double Power(out bool part) { double a = One(); part = false; if (Eat('%')) { part = true; a /= 100; } if (Eat('^')) { a = Math.Pow(a, Sign(out _)); part = false; } return a; }
        double One()
        {
            if (Eat('(')) { double v = Sum(); if (!Eat(')')) { if (!Done) throw new FormatException(); } return v; }
            foreach (var f in (string[])["sqrt", "sin", "cos", "tan", "log", "ln", "abs", "round"]) if (Word(f)) { double v = One(); return f switch { "sqrt" => Math.Sqrt(v), "sin" => Math.Sin(v), "cos" => Math.Cos(v), "tan" => Math.Tan(v), "log" => Math.Log10(v), "ln" => Math.Log(v), "abs" => Math.Abs(v), _ => Math.Round(v) }; }
            if (Word("pi")) return Math.PI; if (Word("e")) return Math.E; Skip(); int from = _i; while (_i < s.Length && (char.IsAsciiDigit(s[_i]) || s[_i] is '.' or ',')) _i++; return Number(s[from.._i]);
        }
        /// <summary>1.5 and 1,5 both mean one and a half, unless it can only be thousands.</summary>
        readonly double Number(string n)
        {
            if (n.Length == 0) throw new FormatException(); int dots = n.Count(x => x == '.'), commas = n.Count(x => x == ','); char point = dots > 0 && commas > 0 ? n.LastIndexOf('.') > n.LastIndexOf(',') ? '.' : ',' : dots + commas > 1 ? ' ' : commas == 1 && _point == '.' && n.Length - n.IndexOf(',') == 4 || dots == 1 && _point == ',' && n.Length - n.IndexOf('.') == 4 ? ' ' : dots > 0 ? '.' : ',';
            return double.Parse(string.Concat(n.Where(x => char.IsAsciiDigit(x) || x == point).Select(x => x == point ? '.' : x)), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }
    }
}
