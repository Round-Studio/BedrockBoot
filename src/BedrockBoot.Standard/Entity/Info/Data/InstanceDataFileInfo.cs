using System.Text.Json.Serialization;

namespace BedrockBoot.Standard.Entity.Info.Data;

public class InstanceDataFileInfo
{
    [JsonPropertyName("fileName")] public string? FileName { get; set; }
    [JsonPropertyName("hash")] public string? Hash { get; set; }
}