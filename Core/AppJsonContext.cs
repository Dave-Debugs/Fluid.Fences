using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopFences.Core.Theming;

namespace DesktopFences.Core
{
    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip)]
    [JsonSerializable(typeof(GlobalConfig))]
    [JsonSerializable(typeof(FenceData))]
    [JsonSerializable(typeof(List<SnapshotData>))]
    [JsonSerializable(typeof(ThemeDefinition))]
    [JsonSerializable(typeof(Updater.GitHubRelease))]
    internal sealed partial class AppJsonReadContext : JsonSerializerContext
    {
    }

    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(GlobalConfig))]
    [JsonSerializable(typeof(FenceData))]
    [JsonSerializable(typeof(List<SnapshotData>))]
    internal sealed partial class AppJsonWriteContext : JsonSerializerContext
    {
    }

    [JsonSourceGenerationOptions(
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(ThemeDefinition))]
    internal sealed partial class ThemeJsonWriteContext : JsonSerializerContext
    {
    }
}
