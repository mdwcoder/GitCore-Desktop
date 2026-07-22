using System.Text.Json.Serialization;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Storage;

/// <summary>Compile-time JSON metadata for regenerable SQLite payloads.</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(DiffLine[]))]
[JsonSerializable(typeof(BranchComparison))]
internal sealed partial class StorageJsonContext : JsonSerializerContext;
