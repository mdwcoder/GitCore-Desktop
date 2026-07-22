using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Parses a unified diff into line-numbered rows without depending on localized Git output.</summary>
public static class UnifiedDiffParser
{
    /// <summary>Parses at most <paramref name="maximumLines"/> rows and marks the result when additional data exists.</summary>
    public static DiffContent Parse(string path, string document, bool processTruncated, int maximumLines = 30_000)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumLines);
        var lines = new List<DiffLine>(Math.Min(maximumLines, 2048));
        var oldLine = 0;
        var newLine = 0;
        var inHunk = false;
        var binary = false;
        var truncated = processTruncated;
        using var reader = new StringReader(document);
        while (reader.ReadLine() is { } line)
        {
            if (lines.Count >= maximumLines) { truncated = true; break; }
            if (line.StartsWith("Binary files ", StringComparison.Ordinal) || line.StartsWith("GIT binary patch", StringComparison.Ordinal)) binary = true;
            if (line.StartsWith("@@ -", StringComparison.Ordinal) && TryParseHunk(line, out oldLine, out newLine))
            {
                inHunk = true;
                lines.Add(new DiffLine(null, null, line, DiffLineKind.Header));
                continue;
            }

            if (!inHunk || line.StartsWith("diff --git ", StringComparison.Ordinal) || line.StartsWith("index ", StringComparison.Ordinal) || line.StartsWith("--- ", StringComparison.Ordinal) || line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                lines.Add(new DiffLine(null, null, line, DiffLineKind.Header));
                continue;
            }

            if (line.StartsWith('+') && !line.StartsWith("+++", StringComparison.Ordinal))
            {
                lines.Add(new DiffLine(null, newLine++, line[1..], DiffLineKind.Added));
            }
            else if (line.StartsWith('-') && !line.StartsWith("---", StringComparison.Ordinal))
            {
                lines.Add(new DiffLine(oldLine++, null, line[1..], DiffLineKind.Deleted));
            }
            else if (line.StartsWith(' '))
            {
                lines.Add(new DiffLine(oldLine++, newLine++, line[1..], DiffLineKind.Context));
            }
            else
            {
                lines.Add(new DiffLine(null, null, line, DiffLineKind.Header));
            }
        }

        return new DiffContent(path, binary, truncated, lines);
    }

    private static bool TryParseHunk(string line, out int oldLine, out int newLine)
    {
        oldLine = 0;
        newLine = 0;
        if (!line.StartsWith("@@ -", StringComparison.Ordinal)) return false;
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 4 || !fields[1].StartsWith('-') || !fields[2].StartsWith('+')) return false;
        var oldRange = fields[1][1..].Split(',', 2)[0];
        var newRange = fields[2][1..].Split(',', 2)[0];
        return int.TryParse(oldRange, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out oldLine) &&
            int.TryParse(newRange, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out newLine);
    }
}
