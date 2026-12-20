using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Standard.Helper;

public class IsolationCoreHelper
{
    public static Func<VersionConfig,string> GetRealFolderFunc { get; set; }
}