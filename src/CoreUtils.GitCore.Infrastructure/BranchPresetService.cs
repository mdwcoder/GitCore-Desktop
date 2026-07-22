using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Merges stable built-in branch presets with locally persisted activation and custom entries.</summary>
public sealed class BranchPresetService : IBranchPresetService
{
    private static readonly BranchPreset[] Builtins =
    [
        new(new Guid("10000000-0000-0000-0000-000000000001"), "feature", "feature/", true, true), new(new Guid("10000000-0000-0000-0000-000000000002"), "fix", "fix/", true, true),
        new(new Guid("10000000-0000-0000-0000-000000000003"), "bugfix", "bugfix/", true, true), new(new Guid("10000000-0000-0000-0000-000000000004"), "hotfix", "hotfix/", true, true),
        new(new Guid("10000000-0000-0000-0000-000000000005"), "refactor", "refactor/", true, true), new(new Guid("10000000-0000-0000-0000-000000000006"), "chore", "chore/", true, true),
        new(new Guid("10000000-0000-0000-0000-000000000007"), "docs", "docs/", true, true), new(new Guid("10000000-0000-0000-0000-000000000008"), "test", "test/", true, true),
        new(new Guid("10000000-0000-0000-0000-000000000009"), "script", "script/", true, true), new(new Guid("10000000-0000-0000-0000-000000000010"), "release", "release/", true, true),
    ];
    private readonly IRepositoryStore _store;

    /// <summary>Creates the preset service over local application storage.</summary>
    public BranchPresetService(IRepositoryStore store) => _store = store;

    /// <inheritdoc />
    public async Task<IReadOnlyList<BranchPreset>> GetAllAsync(CancellationToken cancellationToken)
    {
        var stored = await _store.GetBranchPresetsAsync(cancellationToken).ConfigureAwait(false);
        var byId = stored.ToDictionary(static item => item.Id);
        var merged = Builtins.Select(item => byId.TryGetValue(item.Id, out var setting) ? setting with { IsBuiltin = true } : item).ToList();
        merged.AddRange(stored.Where(item => !Builtins.Any(builtin => builtin.Id == item.Id)).Select(static item => item with { IsBuiltin = false }));
        return merged.OrderBy(static item => item.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <inheritdoc />
    public async Task<OperationResult<BranchPreset>> AddCustomAsync(string prefix, CancellationToken cancellationToken)
    {
        var normalized = prefix.Trim().TrimEnd('/', '-');
        if (string.IsNullOrWhiteSpace(normalized) || !normalized.All(static character => char.IsLetterOrDigit(character) || character is '-' or '_')) return OperationResult<BranchPreset>.Fail(new GitFailure(GitFailureCategory.Validation, "A custom branch prefix may contain only letters, numbers, hyphens and underscores."));
        var existing = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        if (existing.Any(item => string.Equals(item.Prefix, normalized, StringComparison.OrdinalIgnoreCase))) return OperationResult<BranchPreset>.Fail(new GitFailure(GitFailureCategory.Validation, "That branch preset already exists."));
        var preset = new BranchPreset(Guid.NewGuid(), normalized, normalized + "/", true, false);
        await _store.SaveBranchPresetAsync(preset, cancellationToken).ConfigureAwait(false);
        return OperationResult<BranchPreset>.Success(preset);
    }

    /// <inheritdoc />
    public Task SetEnabledAsync(BranchPreset preset, bool enabled, CancellationToken cancellationToken) => _store.SaveBranchPresetAsync(preset with { IsEnabled = enabled }, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult<string>> DeleteCustomAsync(BranchPreset preset, CancellationToken cancellationToken)
    {
        if (preset.IsBuiltin) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Built-in presets can be disabled but not deleted."));
        await _store.DeleteBranchPresetAsync(preset.Id, cancellationToken).ConfigureAwait(false);
        return OperationResult<string>.Success($"Deleted branch preset {preset.DisplayName}.");
    }
}
