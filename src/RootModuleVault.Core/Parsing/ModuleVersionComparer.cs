using System.Text.RegularExpressions;

namespace RootModuleVault.Core.Parsing;

/// <summary>
/// Compares Magisk/KernelSU/APatch module versions using <c>versionCode</c> first
/// (per update.json spec) and falling back to normalized numeric version segments.
/// </summary>
public static partial class ModuleVersionComparer
{
    public static int Compare(int? leftCode, string? leftVersion, int? rightCode, string? rightVersion)
    {
        if (leftCode.HasValue && rightCode.HasValue)
            return leftCode.Value.CompareTo(rightCode.Value);

        return CompareVersionStrings(leftVersion, rightVersion);
    }

    public static bool IsOutdated(int? currentCode, string? currentVersion, int? candidateCode, string? candidateVersion)
        => Compare(currentCode, currentVersion, candidateCode, candidateVersion) < 0;

    internal static int CompareVersionStrings(string? left, string? right)
    {
        var l = Normalize(left);
        var r = Normalize(right);

        if (string.Equals(l, r, StringComparison.OrdinalIgnoreCase))
            return 0;
        if (l.Length == 0)
            return r.Length == 0 ? 0 : -1;
        if (r.Length == 0)
            return 1;

        var leftNums = ExtractNumericSegments(l);
        var rightNums = ExtractNumericSegments(r);

        if (leftNums.Count > 0 && rightNums.Count > 0)
        {
            var max = Math.Max(leftNums.Count, rightNums.Count);
            for (var i = 0; i < max; i++)
            {
                var lv = i < leftNums.Count ? leftNums[i] : 0;
                var rv = i < rightNums.Count ? rightNums[i] : 0;
                var cmp = lv.CompareTo(rv);
                if (cmp != 0)
                    return cmp;
            }
        }

        return StringComparer.OrdinalIgnoreCase.Compare(l, r);
    }

    private static string Normalize(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return "";
        var trimmed = version.Trim();
        if (trimmed.Length > 1 && (trimmed[0] == 'v' || trimmed[0] == 'V') && char.IsDigit(trimmed[1]))
            trimmed = trimmed[1..];
        return trimmed;
    }

    private static List<long> ExtractNumericSegments(string value)
    {
        var match = LeadingVersionPattern().Match(value);
        if (!match.Success)
            return [];

        var segments = new List<long>();
        foreach (var part in match.Value.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (long.TryParse(part, out var num))
                segments.Add(num);
        }

        return segments;
    }

    [GeneratedRegex(@"^\d+(?:\.\d+)*")]
    private static partial Regex LeadingVersionPattern();
}
