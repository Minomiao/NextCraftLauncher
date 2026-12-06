using System.Globalization;
using NextCraftLauncher.Core.Minecraft;

namespace NextCraftLauncher.Core.Mods;

/// <summary>
/// 判断 Mod 与所选版本是否兼容。只回答「兼容 / 不兼容」，
/// 界面不展示任何检测结果文字，只对不兼容的行做标记。
/// </summary>
public static class ModCompatibility
{
    /// <summary>
    /// <paramref name="loader"/> 是版本的实际加载器（Fabric / Quilt / Forge / NeoForge…），
    /// <paramref name="minecraftVersion"/> 是对应的原版版本号。
    /// <paramref name="connectorPresent"/> 表示当前 mods 里存在 Sinytra Connector，
    /// 此时 Fabric / Quilt Mod 可以运行在 Forge / NeoForge 上。
    /// 信息缺失、元数据缺失或范围无法解析时一律按兼容处理，避免误标红。
    /// </summary>
    public static bool IsCompatible(
        ModMetadata? mod, string? loader, string? minecraftVersion, bool connectorPresent = false)
    {
        if (mod is null || mod.Variants.Count == 0) return true;

        // 版本号可能是自定义名称（如 ALEX）而不是真正的 Minecraft 版本。
        var version = IsUsableVersion(minecraftVersion) ? minecraftVersion : null;
        var knownLoader = !string.IsNullOrWhiteSpace(loader) && IsKnownLoader(loader!);

        if (!knownLoader)
            return mod.Variants.Any(variant => RangesMatch(variant.MinecraftRanges, version));

        var accepted = mod.Variants
            .Where(variant => LoaderAccepted(variant.Loader, loader!, version, connectorPresent))
            .ToList();

        if (accepted.Count == 0) return false;

        return accepted.Any(variant => RangesMatch(variant.MinecraftRanges, version));
    }

    private static bool RangesMatch(IReadOnlyList<string> ranges, string? version)
    {
        if (ranges.Count == 0) return true;
        if (version is null) return true;

        var known = 0;
        foreach (var range in ranges)
        {
            var result = Evaluate(range, version);
            if (result is null) continue;

            known++;
            if (result.Value) return true;
        }

        // 全部范围都无法解析：无法判断，按兼容处理。
        return known == 0;
    }

    private static bool LoaderAccepted(
        ModLoaderKind kind, string loader, string? minecraftVersion, bool connectorPresent)
    {
        if (kind is ModLoaderKind.Fabric or ModLoaderKind.Quilt)
        {
            if (Is(loader, "Fabric") || Is(loader, "Quilt")) return true;

            // Sinytra Connector 让 Fabric / Quilt Mod 跑在 Forge / NeoForge 上。
            return connectorPresent && (Is(loader, "Forge") || Is(loader, "NeoForge"));
        }

        if (kind == ModLoaderKind.NeoForge)
            return Is(loader, "NeoForge");

        if (kind == ModLoaderKind.Forge)
        {
            if (Is(loader, "Forge")) return true;

            // NeoForge 1.20.1 与 Forge 1.20.1 可以互相加载。
            return Is(loader, "NeoForge") && minecraftVersion is not null &&
                   MinecraftVersionOrder.Compare(minecraftVersion, "1.20.1") <= 0;
        }

        return true;
    }

    /// <summary>是否能当成 Minecraft 版本号参与比较；自定义名称如 ALEX 返回 false。</summary>
    private static bool IsUsableVersion(string? version)
        => !string.IsNullOrWhiteSpace(version) && NumericParts(version).Length > 0;

    private static bool IsKnownLoader(string loader)
        => Is(loader, "Fabric") || Is(loader, "Quilt") || Is(loader, "Forge") || Is(loader, "NeoForge");

    private static bool Is(string value, string expected)
        => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>返回 true / false 表示能判断；null 表示这种写法无法解析。</summary>
    private static bool? Evaluate(string expression, string version)
    {
        var text = Unquote(expression).Trim();
        if (text.Length == 0) return null;
        if (text is "*" || Is(text, "x")) return true;

        // 构建占位符与无法识别的写法（例如 ${mcversion}）不能当作不兼容的依据。
        if (text.IndexOfAny(['$', '{', '}', '%']) >= 0) return null;
        if (text.Contains('|') && !text.Contains("||")) return null;

        if (text[0] is '[' or '(')
            return EvaluateMaven(text, version);

        var alternatives = text.Split("||", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (alternatives.Length > 1)
            return CombineOr(alternatives.Select(alternative => Evaluate(alternative, version)));

        return EvaluateAlternative(text, version);
    }

    private static bool? EvaluateAlternative(string text, string version)
    {
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length <= 1)
            return EvaluateToken(text, version);

        // 「>=1.20, <1.21」是条件并列；「1.20.1,1.20.2」是版本枚举。
        var conjunction = parts.Any(IsComparison);
        var results = parts.Select(part => EvaluateToken(part, version));
        return conjunction ? CombineAnd(results) : CombineOr(results);
    }

    private static bool? EvaluateToken(string token, string version)
    {
        token = token.Trim();
        if (token.Length == 0) return null;

        var pieces = token.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pieces.Length > 1)
            return CombineAnd(pieces.Select(piece => EvaluateSimple(piece, version)));

        return EvaluateSimple(token, version);
    }

    private static bool? EvaluateSimple(string token, string version)
    {
        if (token.Length == 0) return null;

        switch (token[0])
        {
            case '>':
                return token.StartsWith(">=", StringComparison.Ordinal)
                    ? MatchesGreater(token[2..], version, inclusive: true)
                    : MatchesGreater(token[1..], version, inclusive: false);

            case '<':
                return token.StartsWith("<=", StringComparison.Ordinal)
                    ? MatchesLess(token[2..], version, inclusive: true)
                    : MatchesLess(token[1..], version, inclusive: false);

            case '=':
                return MatchesExact(token[1..], version);

            case '~':
                return MatchesTilde(token[1..], version);

            case '^':
                return MatchesCaret(token[1..], version);

            default:
                return MatchesLiteral(token, version);
        }
    }

    private static bool? MatchesGreater(string operand, string version, bool inclusive)
    {
        var target = NormalizeEndpoint(operand);
        if (target.Length == 0) return null;

        var comparison = Compare(version, target);
        return inclusive ? comparison >= 0 : comparison > 0;
    }

    private static bool? MatchesLess(string operand, string version, bool inclusive)
    {
        var target = NormalizeEndpoint(operand);
        if (target.Length == 0) return null;

        var comparison = Compare(version, target);
        return inclusive ? comparison <= 0 : comparison < 0;
    }

    private static bool? MatchesExact(string pattern, string version)
    {
        pattern = NormalizeEndpoint(pattern);
        if (pattern.Length == 0) return null;
        if (pattern is "*" || Is(pattern, "x")) return true;

        if (pattern.Contains('*') || pattern.IndexOf('x') >= 0 || pattern.IndexOf('X') >= 0)
            return MatchesWildcard(pattern, version);

        if (!pattern.Any(char.IsDigit)) return null;

        return MinecraftVersionOrder.Compare(version, pattern) == 0;
    }

    private static bool? MatchesLiteral(string pattern, string version)
    {
        pattern = NormalizeEndpoint(pattern);
        if (pattern.Length == 0) return null;
        if (pattern is "*" || Is(pattern, "x")) return true;

        if (pattern.Contains('*') || pattern.IndexOf('x') >= 0 || pattern.IndexOf('X') >= 0)
            return MatchesWildcard(pattern, version);

        var parts = NumericParts(pattern);
        if (parts.Length == 0)
        {
            return pattern.Any(char.IsDigit)
                ? MinecraftVersionOrder.Compare(version, pattern) == 0
                : null;
        }

        // 只写 1.20 / 1 时按前缀处理，1.20.1 视为精确版本。
        return parts.Length < 3
            ? MatchesWildcard(pattern + ".x", version)
            : MinecraftVersionOrder.Compare(version, pattern) == 0;
    }

    private static bool? MatchesTilde(string target, string version)
    {
        target = NormalizeEndpoint(target);
        if (target.Length == 0) return null;

        var parts = NumericParts(target);
        if (parts.Length == 0) return null;
        if (Compare(version, target) < 0) return false;

        var upper = parts.Length >= 2 ? $"{parts[0]}.{parts[1] + 1}" : $"{parts[0] + 1}";
        return Compare(version, upper) < 0;
    }

    private static bool? MatchesCaret(string target, string version)
    {
        target = NormalizeEndpoint(target);
        if (target.Length == 0) return null;

        var parts = NumericParts(target);
        if (parts.Length == 0) return null;
        if (Compare(version, target) < 0) return false;

        string upper;
        if (parts[0] > 0 || parts.Length == 1)
            upper = $"{parts[0] + 1}";
        else if (parts[1] > 0 || parts.Length < 3)
            upper = $"0.{parts[1] + 1}";
        else
            upper = $"0.0.{parts[2] + 1}";

        return Compare(version, upper) < 0;
    }

    private static bool? EvaluateMaven(string text, string version)
    {
        var results = new List<bool?>();
        var index = 0;

        while (index < text.Length)
        {
            while (index < text.Length && (char.IsWhiteSpace(text[index]) || text[index] == ',')) index++;
            if (index >= text.Length) break;

            if (text[index] is not ('[' or '(')) return null;

            var close = -1;
            for (var scan = index + 1; scan < text.Length; scan++)
            {
                if (text[scan] is ']' or ')')
                {
                    close = scan;
                    break;
                }
            }

            if (close < 0) return null;

            results.Add(EvaluateMavenSet(text[index..(close + 1)], version));
            index = close + 1;
        }

        return results.Count == 0 ? null : CombineOr(results);
    }

    private static bool? EvaluateMavenSet(string set, string version)
    {
        var lowerInclusive = set[0] == '[';
        var upperInclusive = set[^1] == ']';
        var body = set[1..^1];
        var comma = body.IndexOf(',');

        if (comma < 0)
        {
            var exact = NormalizeEndpoint(body);
            return exact.Length == 0 ? null : MinecraftVersionOrder.Compare(version, exact) == 0;
        }

        var lower = NormalizeEndpoint(body[..comma]);
        var upper = NormalizeEndpoint(body[(comma + 1)..]);

        if (lower.Length > 0)
        {
            var comparison = Compare(version, lower);
            if (comparison < 0 || (comparison == 0 && !lowerInclusive)) return false;
        }

        if (upper.Length > 0)
        {
            var comparison = Compare(version, upper);

            // 有些 Mod 把同一条版本线的下一版写成开区间上界，例如 "[1.21,1.21.1)"
            // 装在 1.21.1 上。上界与当前版本相等且两端在同一条版本线时按兼容处理。
            if (comparison > 0 || (comparison == 0 && !upperInclusive && !SameLine(lower, upper))) return false;
        }

        return true;
    }

    private static bool SameLine(string lower, string upper)
    {
        var lowerParts = NumericParts(lower);
        var upperParts = NumericParts(upper);

        return lowerParts.Length >= 2 &&
               upperParts.Length >= 2 &&
               lowerParts[0] == upperParts[0] &&
               lowerParts[1] == upperParts[1];
    }

    private static bool MatchesWildcard(string pattern, string version)
    {
        var versionParts = NumericParts(version);
        var count = 0;

        foreach (var piece in pattern.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (piece is "*" || Is(piece, "x")) break;
            if (count >= versionParts.Length) return false;
            if (!int.TryParse(piece, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return false;
            if (value != versionParts[count]) return false;

            count++;
        }

        return count > 0;
    }

    private static int[] NumericParts(string version)
    {
        var text = version.Trim();
        var cut = text.IndexOfAny(['-', '+', ' ', '_']);
        if (cut >= 0) text = text[..cut];

        var parts = new List<int>(3);
        foreach (var piece in text.Split('.'))
        {
            var end = 0;
            while (end < piece.Length && char.IsDigit(piece[end])) end++;
            if (end == 0) break;

            parts.Add(int.TryParse(piece[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                ? value
                : 0);

            if (parts.Count == 3) break;
        }

        return parts.ToArray();
    }

    private static int Compare(string version, string target)
        => MinecraftVersionOrder.Compare(version, NormalizeEndpoint(target));

    private static bool? CombineOr(IEnumerable<bool?> values)
    {
        var unknown = false;

        foreach (var value in values)
        {
            if (value is true) return true;
            if (value is null) unknown = true;
        }

        return unknown ? null : false;
    }

    private static bool? CombineAnd(IEnumerable<bool?> values)
    {
        var unknown = false;

        foreach (var value in values)
        {
            if (value is false) return false;
            if (value is null) unknown = true;
        }

        return unknown ? null : true;
    }

    private static bool IsComparison(string token)
    {
        var trimmed = token.TrimStart();
        return trimmed.Length > 0 && trimmed[0] is '<' or '>' or '=' or '~' or '^';
    }

    private static string NormalizeEndpoint(string value)
    {
        var text = Unquote(value).Trim();

        if (text.Length > 1 && (text[0] is 'v' or 'V')) text = text[1..].Trim();

        if (text.EndsWith(".x", StringComparison.OrdinalIgnoreCase) ||
            text.EndsWith(".*", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^2];
        }

        return text;
    }

    private static string Unquote(string value)
    {
        var text = value.Trim();
        return text.Length >= 2 &&
               ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\''))
            ? text[1..^1]
            : text;
    }
}
