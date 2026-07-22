using System.Text.Json.Serialization;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Compile-time JSON metadata for checksum-validated external manifests.</summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(GitIgnoreTemplateManifest))]
[JsonSerializable(typeof(GitInstallationManifest))]
internal sealed partial class InfrastructureJsonContext : JsonSerializerContext;
