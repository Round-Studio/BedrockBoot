/*
 * BedrockBoot - A launcher for Minecraft Bedrock Edition.
 * Copyright (C) 2025-2026 Round-Studio
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;
using BedrockLauncher.Core;
using Round.SDK.Entity;

namespace BedrockBoot.Microsoft;

// dotnet run --project tests/BedrockBoot.Test -- --pclse
internal static class PclSeImportTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("BedrockBoot-");
        var previous = GlobalModel.Config;
        try
        {
            var root = temp.FullName;
            var config = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "PCL")).FullName, "config.v1.yml");
            var data = Path.Combine(root, ".minecraft", "bedrock");
            var nested = Path.Combine(data, "versions", "extracted", "1.2.3", "inner");
            MakeGame(nested);
            File.WriteAllText(config, "");
            Check(PclSeImport.Discover(root).SequenceEqual([data]), "默认路径及 extracted/inner");

            var legacy = Path.Combine(root, "legacy");
            Directory.CreateDirectory(Path.Combine(legacy, "versions", "empty"));
            MakeGame(Path.Combine(legacy, "bedrock_versions", "1.2.4"));
            var direct = Path.Combine(root, "%variable%");
            var uwp = Path.Combine(direct, "1.2.5");
            Directory.CreateDirectory(uwp);
            File.WriteAllText(Path.Combine(uwp, "Minecraft.Windows.exe"), "");
            File.WriteAllText(Path.Combine(uwp, "appxmanifest.xml"),
                """<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Identity Name="Minecraft" Version="1.2.5.0"/></Package>""");
            File.WriteAllText(config, $"""
                BedrockFolder: '{nested}'
                BedrockExternalFolders:
                  - legacy
                  - '%variable%'
                  - legacy/./
                  - '\\invalid.example\share'
                """);
            var roots = PclSeImport.Discover(root);
            Check(roots.Count == 3 && roots.Contains(data) && roots.Contains(legacy) && roots.Contains(direct),
                "外部目录、去重和备用布局");
            Check(!Directory.Exists(Path.Combine(direct, "versions")), "根目录布局不创建链接");

            GlobalModel.Config = new ConfigEntity<ConfigEntry>(Path.Combine(root, "test.json"), false);
            var folders = GlobalModel.Config.Data.GameFolders;
            folders.Add(new GameFolderInfo { GameFolderPath = root, GameFolderType = GameFolderType.LeviLauncher });
            foreach (var path in roots)
                folders.Add(new GameFolderInfo { GameFolderPath = path, GameFolderType = GameFolderType.PCLSE });

            var game = GameInfoHelper.GetVersionConfigs(data).Single();
            Check(game.VersionPath == nested && game.BodyFile == "Minecraft.Windows.exe" &&
                  game.VersionsRootPath == data && game.Info.VersionName == "1.2.3" &&
                  game.Info.BuildType == MinecraftBuildTypeVersion.GDK, "嵌套 GDK 路径和名称");
            Check(game.VersionHash == game.GetVersionHash(), "保留版本哈希");
            Check(!Directory.Exists(Path.Combine(nested, "config")), "扫描不写入游戏目录");
            GameInfoHelper.SaveVersionConfig(game);
            Check(GameInfoHelper.GetVersionConfig(nested).Info.Version == "1.2.3", "重读已保存的实例");
            Check(GameInfoHelper.GetVersionRootFolderType(game) == GameFolderType.PCLSE, "最具体的目录");
            Check(GameInfoHelper.GetVersionRootFolderType(new VersionConfig { VersionPath = data + "-other" }) ==
                  GameFolderType.LeviLauncher, "路径前缀边界");
            Check(GameInfoHelper.GetVersionConfigs(legacy).Single().Info.Version == "1.2.4", "旧版回退");
            Check(GameInfoHelper.GetVersionConfigs(direct).Single().Info.Version == "1.2.5.0", "根目录 UWP");
            MakeGame(Path.Combine(root, "versions", "extracted"));
            Check(GameInfoHelper.GetVersionConfigs(root).Single().Info.VersionName == "extracted", "其他启动器");

            File.WriteAllText(config, "BedrockFolder: [missing]\nBedrockExternalFolders: ['legacy', 'legacy/']");
            Check(PclSeImport.Discover(root).SequenceEqual([legacy]), "行内序列");
            File.WriteAllText(config, "BedrockFolder: missing");
            Check(PclSeImport.Discover(root).Count == 0, "无效目录不能借用已有注册");
            foreach (var length in new[] { 2049, 512 * 1024 + 1 })
            {
                File.WriteAllText(config, new string('x', length));
                try
                {
                    PclSeImport.Discover(root);
                    throw new Exception("未拒绝超限配置");
                }
                catch (InvalidDataException) { }
            }

            CheckGrowingConfig();
            if (OperatingSystem.IsWindows()) CheckDirectoryLock(root);
            CheckLinks(root, config, nested);
            Console.WriteLine("PCLSE 导入回归测试通过");
        }
        finally
        {
            GlobalModel.Config = previous;
            temp.Delete(true);
        }
    }

    // 模拟读取前看到小文件，随后文件增长，超过 512 KiB 时必须停止读取。
    private sealed class GrowingConfig() : MemoryStream(new byte[1024 * 1024])
    {
        public override long Length => 1;
    }

    private static void CheckGrowingConfig()
    {
        using var stream = new GrowingConfig();
        try
        {
            PclSeConfig.Read(stream);
            throw new Exception("未拒绝读取中增长的配置文件");
        }
        catch (InvalidDataException)
        {
            Check(stream.Position == 512 * 1024 + 1, "配置读取必须受字节上限约束");
        }
    }

    private static void CheckDirectoryLock(string root)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "lock", "instance"));
        using (var pin = PclSeDirectory.Open(directory.FullName))
        {
            Check(pin != null, "未能打开测试目录");
            foreach (var path in new[] { directory.FullName, directory.Parent!.FullName })
            {
                try
                {
                    Directory.Move(path, path + "-moved");
                    throw new Exception("检查期间仍可替换目录");
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) == 32)
                {
                    // ERROR_SHARING_VIOLATION
                }
            }
        }
        Directory.Move(directory.FullName, directory.FullName + "-released");
    }

    private static void CheckLinks(string root, string config, string target)
    {
        var instance = Directory.CreateDirectory(Path.Combine(root, "links", "versions", "test")).FullName;
        File.WriteAllText(config, "BedrockFolder: links");
        File.WriteAllText(Path.Combine(instance, "Minecraft.Windows.exe"), "");
        try
        {
            File.CreateSymbolicLink(Path.Combine(instance, "MicrosoftGame.Config"), Path.Combine(target, "MicrosoftGame.Config"));
            Directory.CreateSymbolicLink(Path.Combine(root, "links", "versions", "alias"), target);
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine("当前账号不能创建符号链接，跳过链接测试。");
            return;
        }

        Check(PclSeImport.Discover(root).Count == 0, "拒绝元数据和版本目录链接");
        Console.WriteLine("链接测试通过");
    }

    private static void MakeGame(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "Minecraft.Windows.exe"), "");
        File.WriteAllText(Path.Combine(path, "MicrosoftGame.Config"), "");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
