using System.Text.Json.Serialization;

namespace BedrockBoot.Standard.Entity.Game.Config;

public class GameFolderConfig
{
    [JsonPropertyName("isEnableShareData")]
    public bool IsEnableShareData { get; set; } = false;
}