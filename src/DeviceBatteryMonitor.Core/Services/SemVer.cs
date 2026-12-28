using System.Globalization;
using System.Text.RegularExpressions;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Строгий парсер и компаратор SemVer 2.0 (включая pre-release теги и игнорирование +build metadata).
/// </summary>
public readonly partial struct SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    [GeneratedRegex(@"^[vV]?(?<major>0|[1-9]\d*)(?:\.(?<minor>0|[1-9]\d*))?(?:\.(?<patch>0|[1-9]\d*))?(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerRegex();

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string? Prerelease { get; }
    public bool IsPrerelease => !string.IsNullOrEmpty(Prerelease);

    public SemVer(int major, int minor, int patch, string? prerelease = null)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = string.IsNullOrWhiteSpace(prerelease) ? null : prerelease;
    }

    public static bool TryParse(string? raw, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var m = SemVerRegex().Match(raw.Trim());
        if (!m.Success)
            return false;

        if (!int.TryParse(m.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major))
            return false;
        int minor = 0;
        if (m.Groups["minor"].Success &&
            !int.TryParse(m.Groups["minor"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out minor))
            return false;
        int patch = 0;
        if (m.Groups["patch"].Success &&
            !int.TryParse(m.Groups["patch"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patch))
            return false;
        string? pre = m.Groups["pre"].Success ? m.Groups["pre"].Value : null;

        version = new SemVer(major, minor, patch, pre);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        // Стабильная версия всегда старше pre-release с теми же Major.Minor.Patch.
        if (!IsPrerelease && !other.IsPrerelease) return 0;
        if (!IsPrerelease) return 1;
        if (!other.IsPrerelease) return -1;

        var a = Prerelease!.Split('.');
        var b = other.Prerelease!.Split('.');
        int len = Math.Min(a.Length, b.Length);
        for (int i = 0; i < len; i++)
        {
            bool aNum = IsAllAsciiDigits(a[i]);
            bool bNum = IsAllAsciiDigits(b[i]);

            if (aNum && bNum)
            {
                c = CompareNumericIdentifiers(a[i], b[i]);
                if (c != 0) return c;
            }
            else if (aNum != bNum)
            {
                return aNum ? -1 : 1;
            }
            else
            {
                c = string.CompareOrdinal(a[i], b[i]);
                if (c != 0) return c;
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    private static bool IsAllAsciiDigits(string value)
    {
        if (value.Length == 0) return false;
        foreach (char ch in value)
        {
            if (!char.IsAsciiDigit(ch))
                return false;
        }
        return true;
    }

    private static int CompareNumericIdentifiers(string left, string right)
    {
        string a = left.TrimStart('0');
        string b = right.TrimStart('0');
        int lenCmp = a.Length.CompareTo(b.Length);
        return lenCmp != 0 ? lenCmp : string.CompareOrdinal(a, b);
    }

    public bool Equals(SemVer other) => CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is SemVer other && Equals(other);
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Major);
        hc.Add(Minor);
        hc.Add(Patch);
        if (IsPrerelease)
        {
            foreach (var part in Prerelease!.Split('.'))
            {
                if (IsAllAsciiDigits(part))
                {
                    hc.Add(1);
                    hc.Add(part.TrimStart('0'), StringComparer.Ordinal);
                }
                else
                {
                    hc.Add(2);
                    hc.Add(part, StringComparer.Ordinal);
                }
            }
        }
        return hc.ToHashCode();
    }
    public override string ToString() => IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";

    public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;
    public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;
}
