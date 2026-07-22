using System.Text;
using CoreUtils.GitCore.Application;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Creates lowercase Git-safe branch names without invoking Git.</summary>
public sealed class BranchNameFormatter : IBranchNameFormatter
{
    /// <inheritdoc />
    public string? Format(string prefix, string? ticket, string description, string separator = "/")
    {
        if (string.IsNullOrWhiteSpace(prefix) || string.IsNullOrWhiteSpace(description) || separator.Length != 1 || separator[0] is not '/' and not '-') return null;
        var normalizedPrefix = Slug(prefix.TrimEnd('/', '-'));
        var descriptionSlug = Slug(description);
        var ticketSlug = string.IsNullOrWhiteSpace(ticket) ? string.Empty : Slug(ticket);
        if (string.IsNullOrEmpty(normalizedPrefix) || string.IsNullOrEmpty(descriptionSlug) || (!string.IsNullOrWhiteSpace(ticket) && string.IsNullOrEmpty(ticketSlug))) return null;
        var segments = string.IsNullOrEmpty(ticketSlug) ? new[] { normalizedPrefix, descriptionSlug } : new[] { normalizedPrefix, ticketSlug, descriptionSlug };
        var value = string.Join(separator.ToString(), segments);
        return value.Length <= 240 && !value.Contains("..", StringComparison.Ordinal) && !value.EndsWith('.') ? value : null;
    }

    private static string Slug(string value)
    {
        var result = new StringBuilder(value.Length);
        var previousDash = false;
        foreach (var character in value.Normalize(NormalizationForm.FormKD))
        {
            if (char.IsLetterOrDigit(character) && character <= 0x7f)
            {
                result.Append(char.ToLowerInvariant(character));
                previousDash = false;
            }
            else if (!previousDash && result.Length > 0)
            {
                result.Append('-');
                previousDash = true;
            }
        }
        return result.ToString().Trim('-');
    }
}
