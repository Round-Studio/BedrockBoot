using System.IO;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Models.Pack.DllMods.PreLoadNet;

public class RenderBackend
{
    public const string VKD3D_URL = "https://github.com/HansKristian-Work/vkd3d-proton";
    public const string Owner = "HansKristian-Work";
    public const string Repo = "vkd3d-proton";

    /// <summary>Release 资产命名：vkd3d-proton-{版本}.tar.zst（包内 x64/ 为 64 位组件）</summary>
    public const string VkdxAssetTemplate = "vkd3d-proton-{0}.tar.zst";

    public static string BinDirectory => Path.Combine(PathsList.RenderBackendPath, "bin");
    public static string D3D12DLL => Path.Combine(BinDirectory, "d3d12.dll");
    public static string D3D12DLL_CORE => Path.Combine(BinDirectory, "d3d12core.dll");
    public static bool IsInstalled() => File.Exists(D3D12DLL) && File.Exists(D3D12DLL_CORE);

    /// <summary>已安装组件的版本记录文件（内容为 Release Tag，如 v3.2）</summary>
    public static string VersionFile => Path.Combine(PathsList.RenderBackendPath, "version.json");

    public static string GetAssetUrl(string tag) =>
        $"{VKD3D_URL}/releases/download/{tag}/{string.Format(VkdxAssetTemplate, tag.TrimStart('v'))}";
}