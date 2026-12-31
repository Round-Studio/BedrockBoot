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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer
{
    public class LipClient
    {
        private readonly HttpClient httpClient = new HttpClient(LauncherHttp.CreateHandler());
        private readonly GithubFilesDownloader _downloader;
        private string installDir;
        private string label;
        private string version;
        private string tooth;
        private string toothPath;
        private HashSet<string> installedDependencies = new HashSet<string>();
        // 下载包与解压用的工作目录（启动器临时目录下，一次安装一个），安装结束即清理
        private string workDir;

        public int TotalProgress { get; private set; }
        public event EventHandler<int> ProgressChanged;
        public event Action<int, DownloadProgress?>? ProgressWithTransfer;
        public string InstallDirectory { get; set; } = Environment.CurrentDirectory;

        // levimc.org API 提供的权威清单地址（GitHub blob 页面 URL，下载前转 raw）
        public string ManifestUrl { get; set; }

        public LipClient()
        {
            TotalProgress = 0;
            _downloader = new GithubFilesDownloader();
        }

        public LipClient(string installDirectory)
        {
            TotalProgress = 0;
            InstallDirectory = installDirectory;
            _downloader = new GithubFilesDownloader();
        }

        public async Task InstallAsync(string installString)
        {
            try
            {
                ParseInstallString(installString);

                installDir = InstallDirectory;
                workDir = Path.Combine(PathsList.TempPath, $"levimod_{Guid.NewGuid():N}");
                Directory.CreateDirectory(workDir);

                if (!Directory.Exists(installDir))
                {
                    Directory.CreateDirectory(installDir);
                }

                Console.WriteLine($@"安装目标: {tooth}");
                Console.WriteLine($@"版本: {version}");
                Console.WriteLine($@"变体: {(string.IsNullOrEmpty(label) ? "默认" : label)}");
                Console.WriteLine($@"安装目录: {installDir}");

                UpdateProgress(5);

                var config = await LoadConfigAsync();
                UpdateProgress(15);

                var variant = SelectVariant(config);
                UpdateProgress(20);

                await DownloadDependenciesAsync(variant.Dependencies, tooth);
                UpdateProgress(50);

                await DownloadAndExtractMainAssetAsync(config, variant);
                UpdateProgress(80);

                if (variant?.Scripts != null) await ExecuteScriptsAsync(variant.Scripts.PostInstall);
                UpdateProgress(95);

                Console.WriteLine(@"安装完成");
                UpdateProgress(100);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"安装失败: {ex.Message}");
                throw;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
                }
                catch
                {
                    // 临时目录清理失败不影响安装
                }
            }
        }

        private void ParseInstallString(string installString)
        {
            if (string.IsNullOrEmpty(installString))
                throw new ArgumentException(I18nManager.Instance["Pack.Lip.EmptyInstallString"]);

            string toothPart = installString;
            string versionPart = null;
            string labelPart = null;

            int atIndex = installString.LastIndexOf('@');
            if (atIndex > 0)
            {
                versionPart = installString.Substring(atIndex + 1);
                toothPart = installString.Substring(0, atIndex);
            }
            else
            {
                throw new ArgumentException(string.Format(I18nManager.Instance["Pack.Lip.MissingVersion"], installString));
            }

            int hashIndex = toothPart.LastIndexOf('#');
            if (hashIndex > 0)
            {
                labelPart = toothPart.Substring(hashIndex + 1);
                toothPart = toothPart.Substring(0, hashIndex);
            }

            if (string.IsNullOrEmpty(toothPart))
                throw new ArgumentException($"安装字符串缺少仓库地址: {installString}");

            if (string.IsNullOrEmpty(versionPart))
                throw new ArgumentException(string.Format(I18nManager.Instance["Pack.Lip.MissingVersion"], installString));

            tooth = toothPart;
            version = versionPart;
            label = labelPart;

            if (!string.IsNullOrEmpty(tooth) && tooth.StartsWith("github.com/"))
                toothPath = tooth.Substring(11);
            else
                toothPath = tooth;

            Console.WriteLine($@"解析结果: tooth={tooth}, version={version}, label={label ?? "默认"}");
        }

        private void UpdateProgress(int progress, DownloadProgress? transfer = null)
        {
            TotalProgress = Math.Min(100, Math.Max(0, progress));
            ProgressChanged?.Invoke(this, TotalProgress);
            ProgressWithTransfer?.Invoke(TotalProgress, transfer);
        }

        private async Task<LeviConfig> LoadConfigAsync()
        {
            // 与主程序下载一致的 GitHub 请求方式：走 SourceList 加速源竞速获取清单。
            // LiteLDev 正在把 tooth.json 迁移为 lip.toml（format = 4），两种格式并存：
            // 同时对 lip.toml 和 tooth.json 发起下载解析竞速，哪个先成功就用哪个；
            // 新旧仓库、代理把 404 包成错误页等情况全部覆盖。
            try
            {
                var fetchTasks = GetConfigUrls().Select(FetchAndParseConfigAsync).ToList();

                // 竞速：任一候选成功即用；全失败则抛最后一个异常
                while (fetchTasks.Count > 0)
                {
                    var completed = await Task.WhenAny(fetchTasks);

                    try
                    {
                        var config = await completed;

                        Console.WriteLine($@"配置加载成功: {config.Info?.Name ?? "未知"} v{config.Version}");
                        return config;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($@"清单候选失败，等待其余候选: {ex.Message}");
                        fetchTasks.Remove(completed);
                    }
                }

                throw new Exception("所有清单候选均不可用");
            }
            catch (Exception ex)
            {
                throw new Exception($"无法获取配置文件 (版本 {version}): {ex.Message}");
            }
        }

        // 清单候选地址：API 给出的权威清单优先，lip.toml 与 tooth.json 按 tag 约定兜底竞速
        private IEnumerable<string> GetConfigUrls()
        {
            if (!string.IsNullOrEmpty(ManifestUrl))
                yield return ManifestUrl.Replace("/blob/", "/raw/");

            yield return $"https://github.com/{toothPath}/raw/v{version}/lip.toml";
            yield return $"https://github.com/{toothPath}/raw/v{version}/tooth.json";
        }

        // 单个清单候选：下载 → 先 TOML 后 JSON 双解析，任一环节失败抛异常（竞速中被忽略）
        private async Task<LeviConfig> FetchAndParseConfigAsync(string configUrl)
        {
            string tempFile = Path.Combine(PathsList.TempPath, $"tooth-{Guid.NewGuid():N}.json");

            try
            {
                Console.WriteLine($@"加载配置: {configUrl}");

                await _downloader.DownloadAsync(configUrl, tempFile, null, CancellationToken.None);

                var text = await File.ReadAllTextAsync(tempFile);

                // lip.toml（新）优先；TOML 解析不成立（含 JSON 文本）再按 tooth.json（旧）反序列化
                var config = LipToml.Parse(text)
                             ?? JsonSerializer.Deserialize<LeviConfig>(text, new JsonSerializerOptions
                             {
                                 PropertyNameCaseInsensitive = true
                             });

                if (config?.Variants == null || config.Variants.Count == 0)
                    throw new Exception("配置解析失败或无可用变体");

                return config;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempFile)) File.Delete(tempFile);
                }
                catch
                {
                    // 临时文件清理失败不影响安装
                }
            }
        }

        private Variant SelectVariant(LeviConfig config)
        {
            var pool = config.Variants ?? new List<Variant>();

            // 安装串带标签时优先精确匹配该变体（client / client_lua / client_quickjs…）
            if (!string.IsNullOrEmpty(label))
            {
                var labeled = pool
                    .Where(v => string.Equals(v.Label, label, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (labeled.Count > 0) pool = labeled;
            }

            // 启动器只做客户端侧安装：优先 client 变体（side 字段或旧 label 约定）
            var clientVariant = pool.FirstOrDefault(v =>
                string.Equals(v.Side, "client", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v.Label, "client", StringComparison.OrdinalIgnoreCase));
            if (clientVariant != null)
            {
                Console.WriteLine(@"使用客户端变体");
                return clientVariant;
            }

            if (pool.Count > 0)
            {
                Console.WriteLine(
                    $@"使用变体索引 0 {(pool[0].Label != null ? $"({pool[0].Label})" : "")}");
                return pool[0];
            }

            throw new Exception("未找到可用的安装变体");
        }

        private async Task DownloadDependenciesAsync(Dictionary<string, string> dependencies, string mainTooth)
        {
            if (dependencies == null || dependencies.Count == 0)
            {
                Console.WriteLine(@"无依赖需要安装");
                return;
            }

            Console.WriteLine($@"安装依赖 ({dependencies.Count} 个)");

            int depIndex = 0;
            foreach (var dep in dependencies)
            {
                try
                {
                    // 依赖键可携带变体标签：github.com/Owner/Repo#client_lua
                    var depKey = dep.Key;
                    var depTooth = depKey;
                    var depLabel = "";
                    var hashIndex = depKey.LastIndexOf('#');
                    if (hashIndex > 0)
                    {
                        depTooth = depKey.Substring(0, hashIndex);
                        depLabel = depKey.Substring(hashIndex + 1);
                    }

                    // 自身引用：同变体跳过，防止递归死循环；
                    // 不同变体的自引用（如聚合变体引用 #client_quickjs）是真实依赖，照常安装
                    if (depTooth == mainTooth &&
                        (depLabel.Length == 0 || depLabel == (label ?? "")))
                    {
                        Console.WriteLine($@"跳过自身依赖: {depKey} ({dep.Value})");
                        depIndex++;
                        continue;
                    }

                    // LeviLamina 本体由启动器随实例安装，模组依赖一律跳过
                    if (string.Equals(depTooth, "github.com/LiteLDev/LeviLamina", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine(@"依赖为 LeviLamina 本体，跳过安装");
                        depIndex++;
                        continue;
                    }

                    Console.WriteLine($@"安装依赖 [{depIndex + 1}/{dependencies.Count}]: {depKey} ({dep.Value})");

                    string resolvedVersion = await ResolveDependencyVersionAsync(depTooth, dep.Value);

                    if (string.IsNullOrEmpty(resolvedVersion))
                    {
                        Console.WriteLine($@"警告: 无法解析版本 {dep.Value}，跳过依赖 {depKey}");
                        depIndex++;
                        continue;
                    }

                    string depInstallString = $"{depKey}@{resolvedVersion}";
                    if (installedDependencies.Contains(depInstallString))
                    {
                        Console.WriteLine($@"依赖已安装: {depInstallString}");
                        depIndex++;
                        continue;
                    }

                    var depInstaller = new LipClient(installDir);
                    depInstaller.ProgressWithTransfer += (p, transfer) =>
                    {
                        int baseProgress = 20;
                        int rangeProgress = 30;
                        int depProgress = baseProgress + (depIndex * rangeProgress / dependencies.Count) +
                                          (p * rangeProgress / 100 / dependencies.Count);
                        UpdateProgress(depProgress, transfer);
                    };

                    await depInstaller.InstallAsync(depInstallString);
                    installedDependencies.Add(depInstallString);
                    depIndex++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"依赖安装失败: {ex.Message}");
                    depIndex++;
                }
            }
        }

        private async Task<string> ResolveDependencyVersionAsync(string depName, string versionSpec)
        {
            if (string.IsNullOrWhiteSpace(versionSpec))
                return versionSpec;

            Console.WriteLine($@"解析版本: {versionSpec}");

            // 优先 levimc.org API：全量版本表支持区间约束（>x <y），且覆盖非 GitHub 托管的依赖
            try
            {
                var detail = await LeviModsSource.GetModDetailAsync(depName);
                var resolved = LeviVersionSpec.SelectBest(
                    detail?.Versions?.Where(v => !string.IsNullOrEmpty(v.Version)).Select(v => v.Version),
                    versionSpec);

                if (!string.IsNullOrEmpty(resolved))
                {
                    Console.WriteLine($@"匹配到版本: {resolved} (levimc.org)");
                    return resolved;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"levimc.org 版本解析失败，回落 GitHub: {ex.Message}");
            }

            // 精确版本号：按清单声明直接使用
            if (!versionSpec.Contains('*'))
                return versionSpec;

            string pattern = "^" + Regex.Escape(versionSpec).Replace("\\*", ".*") + "$";
            var regex = new Regex(pattern);

            string repoPath = depName.Replace("github.com/", "");

            try
            {
                string tagsUrl = $"https://api.github.com/repos/{repoPath}/tags?per_page=100";
                httpClient.DefaultRequestHeaders.UserAgent.TryParseAdd("LipClient");

                var response = await httpClient.GetAsync(tagsUrl);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync();
                    var tags = JsonSerializer.Deserialize<List<GitHubTag>>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (tags != null && tags.Count > 0)
                    {
                        var matchedVersions = tags
                            .Where(t => t.Name != null && regex.IsMatch(t.Name))
                            .Select(t => t.Name)
                            .ToList();

                        if (matchedVersions.Count > 0)
                        {
                            string latest = GetLatestVersion(matchedVersions);
                            Console.WriteLine($@"匹配到版本: {latest}");
                            return latest;
                        }
                    }
                }

                string releasesUrl = $"https://api.github.com/repos/{repoPath}/releases?per_page=100";
                response = await httpClient.GetAsync(releasesUrl);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync();
                    var releases = JsonSerializer.Deserialize<List<GitHubRelease>>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (releases != null && releases.Count > 0)
                    {
                        var matchedVersions = releases
                            .Where(r => r.TagName != null && regex.IsMatch(r.TagName))
                            .Select(r => r.TagName)
                            .ToList();

                        if (matchedVersions.Count > 0)
                        {
                            string latest = GetLatestVersion(matchedVersions);
                            Console.WriteLine($@"匹配到版本: {latest}");
                            return latest;
                        }
                    }
                }

                Console.WriteLine($@"未找到匹配版本: {versionSpec}");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"版本解析失败: {ex.Message}");
                return null;
            }
        }

        private string GetLatestVersion(List<string> versions)
        {
            var sorted = versions
                .Select(v => new { Version = v, Parts = ParseVersion(v) })
                .Where(v => v.Parts != null)
                .OrderByDescending(v => v.Parts[0])
                .ThenByDescending(v => v.Parts.Length > 1 ? v.Parts[1] : 0)
                .ThenByDescending(v => v.Parts.Length > 2 ? v.Parts[2] : 0)
                .ToList();

            if (sorted.Count == 0)
                return versions.OrderByDescending(v => v).First();

            var stable = sorted.Where(v => !v.Version.Contains('-')).ToList();
            if (stable.Count > 0)
                return stable.First().Version;
            else
                return sorted.First().Version;
        }

        private int[] ParseVersion(string version)
        {
            try
            {
                string clean = version.TrimStart('v');
                int dashIndex = clean.IndexOf('-');
                if (dashIndex > 0)
                    clean = clean.Substring(0, dashIndex);

                int plusIndex = clean.IndexOf('+');
                if (plusIndex > 0)
                    clean = clean.Substring(0, plusIndex);

                var parts = clean.Split('.').Select(int.Parse).ToArray();
                return parts;
            }
            catch
            {
                return null;
            }
        }

        private async Task DownloadAndExtractMainAssetAsync(LeviConfig config, Variant variant)
        {
            // type = "self" 的清单（如 levilamina-loc）没有 urls，只有放置规则
            var asset = variant.Assets?.FirstOrDefault(a => a.Urls is { Count: > 0 });
            if (asset == null)
            {
                if (variant.Assets is { Count: > 0 })
                {
                    Console.WriteLine(@"资源无下载地址（self 类型），直接执行放置规则");
                    await ExtractAndPlaceFilesAsync(null, variant);
                    return;
                }

                throw new Exception("未找到可用的资源文件");
            }

            var url = asset.Urls.FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))
                ?.Replace("{{tooth}}", tooth)
                ?.Replace("{{id}}", tooth)
                ?.Replace("{{version}}", version);

            Console.WriteLine($@"下载主程序: {url}");

            // type = "mcmod"（如 YsmBedrock）：包内不带放置规则，整个压缩包就是一个模组目录，
            // 解压到 ll.mods 下（一模一文件夹），不走 placements
            if (string.Equals(asset.Type, "mcmod", StringComparison.OrdinalIgnoreCase))
            {
                await DownloadAndExtractMcmodAsync(url);
                return;
            }

            string fileName = $"temp-{Guid.NewGuid():N}.zip";
            string filePath = Path.Combine(workDir, fileName);

            try
            {
                // 使用 GithubFilesDownloader 下载
                var progress = new Progress<DownloadProgress>();
                progress.ProgressChanged += (s, p) =>
                {
                    int progressPercent = (int)(p.ProgressPercentage);
                    UpdateProgress(50 + (progressPercent * 30 / 100), p);
                };

                bool success = await _downloader.DownloadAsync(
                    url,
                    filePath,
                    progress,
                    CancellationToken.None);

                if (!success)
                    throw new Exception("下载失败");

                Console.WriteLine($@"下载完成");

                // 优先使用包内自带的清单（lip.toml / tooth.json），其放置规则与压缩包实际结构一致；
                // 仓库 tag 里的清单可能与发布包不同步，导致放置源目录找不到。
                var effectiveVariant = await TryLoadEmbeddedVariantAsync(filePath) ?? variant;

                await ExtractAndPlaceFilesAsync(filePath, effectiveVariant);
            }
            catch (Exception ex)
            {
                throw new Exception($"下载或解压失败: {ex.Message}");
            }
        }

        // mcmod 包：解压到 ll.mods/<manifest.json 的 name>；该目录已存在（重装/升级）时原地覆盖，保留 .bb 来源标记等文件
        private async Task DownloadAndExtractMcmodAsync(string url)
        {
            string filePath = Path.Combine(workDir, $"asset-{Guid.NewGuid():N}.zip");
            string extractDir = Path.Combine(workDir, $"extract_{Guid.NewGuid():N}");

            try
            {
                var progress = new Progress<DownloadProgress>();
                progress.ProgressChanged += (s, p) =>
                {
                    UpdateProgress(50 + ((int)p.ProgressPercentage * 30 / 100), p);
                };

                if (!await _downloader.DownloadAsync(url, filePath, progress, CancellationToken.None))
                    throw new Exception("下载失败");

                Console.WriteLine(@"下载完成");

                ZipFile.ExtractToDirectory(filePath, extractDir);

                string modRoot = ResolveMcmodRoot(extractDir, out string manifestName);
                string folderName = SanitizeFolderName(manifestName)
                                    ?? SanitizeFolderName(tooth.Split('/').LastOrDefault())
                                    ?? "ImportedMod";
                string destDir = Path.Combine(installDir, "config", "BedrockBoot2", "levilamina", "ll.mods", folderName);

                Console.WriteLine($@"解压模组目录: {destDir}");
                CopyDirectory(modRoot, destDir);
            }
            catch (Exception ex)
            {
                throw new Exception($"下载或解压失败: {ex.Message}");
            }
        }

        // 模组根 = manifest.json 所在目录：优先压缩包根，其次唯一顶层目录，最后全盘搜索到的第一处
        private static string ResolveMcmodRoot(string extractDir, out string manifestName)
        {
            manifestName = null;

            var rootManifest = Path.Combine(extractDir, "manifest.json");
            if (File.Exists(rootManifest))
            {
                manifestName = ReadManifestName(rootManifest);
                return extractDir;
            }

            var topDirs = Directory.GetDirectories(extractDir);
            if (topDirs.Length == 1)
            {
                var topManifest = Path.Combine(topDirs[0], "manifest.json");
                if (File.Exists(topManifest))
                {
                    manifestName = ReadManifestName(topManifest);
                    return topDirs[0];
                }
            }

            var manifest = Directory.GetFiles(extractDir, "manifest.json", SearchOption.AllDirectories).FirstOrDefault();
            if (manifest != null) manifestName = ReadManifestName(manifest);
            return manifest != null ? Path.GetDirectoryName(manifest) : extractDir;
        }

        private static string ReadManifestName(string manifestPath)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                return doc.RootElement.TryGetProperty("name", out var name) ? name.GetString() : null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"读取 {manifestPath} 失败: {ex.Message}");
                return null;
            }
        }

        private static string SanitizeFolderName(string name)
        {
            var clean = string.IsNullOrWhiteSpace(name) ? "" : string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim();
            return clean.Length == 0 ? null : clean;
        }

        // 读取发布包根目录下的清单（lip.toml 优先，回落 tooth.json），用于获取与压缩包结构一致的变体与放置规则
        private async Task<Variant> TryLoadEmbeddedVariantAsync(string zipPath)
        {
            try
            {
                using var archive = ZipFile.OpenRead(zipPath);
                var entry = archive.Entries.FirstOrDefault(e =>
                    string.Equals(e.FullName.TrimStart('.', '/'), "lip.toml", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(e.FullName.TrimStart('.', '/'), "tooth.json", StringComparison.OrdinalIgnoreCase));
                if (entry == null) return null;

                using var stream = entry.Open();
                using var reader = new StreamReader(stream);
                var text = await reader.ReadToEndAsync();

                var embedded = LipToml.Parse(text)
                               ?? JsonSerializer.Deserialize<LeviConfig>(text, new JsonSerializerOptions
                               {
                                   PropertyNameCaseInsensitive = true
                               });

                if (embedded?.Variants == null || embedded.Variants.Count == 0) return null;

                Console.WriteLine($@"使用包内 {entry.Name} 的放置规则");
                return SelectVariant(embedded);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"读取包内清单失败，将使用仓库配置: {ex.Message}");
                return null;
            }
        }

        private async Task ExtractAndPlaceFilesAsync(string zipPath, Variant variant)
        {
            Console.WriteLine(@"解压并放置文件");

            string tempExtractDir = null;

            try
            {
                if (zipPath != null)
                {
                    tempExtractDir = Path.Combine(workDir, $"extract_{Guid.NewGuid():N}");
                    Directory.CreateDirectory(tempExtractDir);
                    ZipFile.ExtractToDirectory(zipPath, tempExtractDir);
                    Console.WriteLine($@"解压到临时目录: {tempExtractDir}");
                }
                else
                {
                    // type = "self"：资源即安装目录本身，放置源直接取 installDir
                    tempExtractDir = installDir;
                }

                foreach (var placement in variant.Assets.First().Placements)
                {
                    string srcPath = Path.Combine(tempExtractDir, placement.Src);
                    string destPath = Path.Combine(installDir, placement.Dest);

                    destPath = destPath.Replace("mods",
                        Path.Combine("config", "BedrockBoot2", "levilamina", "ll.mods"));

                    Console.WriteLine($@"处理: {placement.Src} -> {placement.Dest}");

                    if (placement.Type == "dir")
                    {
                        var resolvedSrc = ResolveDirSource(tempExtractDir, placement.Src);
                        if (resolvedSrc != null)
                        {
                            Directory.CreateDirectory(destPath);
                            CopyDirectory(resolvedSrc, destPath);
                            Console.WriteLine($@"已复制目录: {destPath}");
                        }
                        else
                        {
                            Console.WriteLine($@"警告: 源目录不存在 {srcPath}");
                        }
                    }
                    else if (placement.Type == "file")
                    {
                        if (File.Exists(srcPath))
                        {
                            string destFile = Path.Combine(destPath, Path.GetFileName(srcPath));
                            Directory.CreateDirectory(Path.GetDirectoryName(destFile) ?? destPath);
                            File.Copy(srcPath, destFile, true);
                            Console.WriteLine($@"已复制文件: {destFile}");
                        }
                        else
                        {
                            Console.WriteLine($@"警告: 源文件不存在 {srcPath}");
                        }
                    }
                    else
                    {
                        Console.WriteLine($@"警告: 未知的 placement 类型: {placement.Type}");
                    }
                }
            }
            finally
            {
                // self 类型时 tempExtractDir 即 installDir，绝不能删
                if (tempExtractDir != null && tempExtractDir != installDir && Directory.Exists(tempExtractDir))
                {
                    try
                    {
                        Directory.Delete(tempExtractDir, true);
                        Console.WriteLine($@"清理临时目录: {tempExtractDir}");
                    }
                    catch
                    {
                        // 忽略清理错误
                    }
                }
            }

            if (variant.RemoveFiles != null)
            {
                foreach (var file in variant.RemoveFiles)
                {
                    string filePath = Path.Combine(installDir, file);
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                        Console.WriteLine($@"删除: {file}");
                    }
                }
            }
        }

        // 兼容部分发布包结构与 tooth.json 的 placements.src 不一致的情况：
        // 1. 直接匹配；2. 去掉结尾的 "/*" 再匹配；3. 退到 manifest.json 所在目录（模组根目录）；4. 退到压缩包根目录
        private string ResolveDirSource(string extractRoot, string placementSrc)
        {
            var direct = Path.Combine(extractRoot, placementSrc);
            if (Directory.Exists(direct)) return direct;

            var trimmed = placementSrc.TrimEnd('*').TrimEnd('/');
            if (!string.IsNullOrEmpty(trimmed))
            {
                var trimmedPath = Path.Combine(extractRoot, trimmed);
                if (Directory.Exists(trimmedPath))
                {
                    Console.WriteLine($@"{placementSrc} 未匹配到目录，改用 {trimmed}/");
                    return trimmedPath;
                }
            }

            var manifest = Directory.GetFiles(extractRoot, "manifest.json", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (manifest != null)
            {
                Console.WriteLine(@"警告: 放置源目录不存在，改用 manifest.json 所在目录");
                return Path.GetDirectoryName(manifest);
            }

            Console.WriteLine(@"警告: 放置源目录不存在，改用压缩包根目录");
            return extractRoot;
        }

        private void CopyDirectory(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);

            foreach (string filePath in Directory.GetFiles(sourceDir))
            {
                string fileName = Path.GetFileName(filePath);
                string destFilePath = Path.Combine(destDir, fileName);
                File.Copy(filePath, destFilePath, true);
            }

            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                string dirName = Path.GetFileName(subDir);
                string destSubDir = Path.Combine(destDir, dirName);
                CopyDirectory(subDir, destSubDir);
            }
        }

        private async Task ExecuteScriptsAsync(List<string> scripts)
        {
            if (scripts == null || scripts.Count == 0)
            {
                Console.WriteLine(@"无需执行脚本");
                return;
            }

            Console.WriteLine(@"执行脚本");

            foreach (var script in scripts)
            {
                try
                {
                    await ExecuteSingleScriptAsync(script);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"脚本执行失败: {script}");
                    Console.WriteLine($@"错误: {ex.Message}");
                }
            }
        }

        private async Task ExecuteSingleScriptAsync(string script)
        {
            if (script.Contains("IF EXIST") || script.Contains("IF NOT EXIST"))
            {
                await ExecuteBatchScriptAsync(script);
                return;
            }

            var parts = script.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return;

            string command = parts[0];
            string arguments = string.Join(" ", parts.Skip(1));

            if (command.StartsWith(".\\"))
            {
                string exePath = Path.Combine(installDir, command.Substring(2));
                if (!File.Exists(exePath))
                {
                    Console.WriteLine($@"警告: 找不到 {exePath}");
                    return;
                }

                command = exePath;
            }

            Console.WriteLine($@"执行: {script}");

            var processStartInfo = new ProcessStartInfo
            {
                FileName = command,
                Arguments = arguments,
                WorkingDirectory = installDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var process = Process.Start(processStartInfo))
            {
                if (process == null)
                    throw new Exception("无法启动进程");

                await process.WaitForExitAsync();

                string output = await process.StandardOutput.ReadToEndAsync();
                string error = await process.StandardError.ReadToEndAsync();

                if (!string.IsNullOrEmpty(output))
                    Console.WriteLine($@"输出: {output.Trim()}");

                if (!string.IsNullOrEmpty(error))
                    Console.WriteLine($@"错误: {error.Trim()}");

                if (process.ExitCode != 0)
                    Console.WriteLine($@"警告: 退出代码 {process.ExitCode}");
            }
        }

        private async Task ExecuteBatchScriptAsync(string script)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.WriteLine($@"[lip] 非 Windows 平台跳过批处理脚本: {script}");
                return;
            }

            string batchFile = Path.Combine(installDir, $"temp_install_{Guid.NewGuid():N}.bat");

            try
            {
                string batchContent = script.Replace(".\\", $"{installDir}\\");
                await File.WriteAllTextAsync(batchFile, batchContent);

                Console.WriteLine($@"执行批处理: {script}");

                var processStartInfo = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"{batchFile}\"",
                    WorkingDirectory = installDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(processStartInfo))
                {
                    if (process == null)
                        throw new Exception("无法启动进程");

                    await process.WaitForExitAsync();

                    string output = await process.StandardOutput.ReadToEndAsync();
                    string error = await process.StandardError.ReadToEndAsync();

                    if (!string.IsNullOrEmpty(output))
                        Console.WriteLine($@"输出: {output.Trim()}");

                    if (!string.IsNullOrEmpty(error))
                        Console.WriteLine($@"错误: {error.Trim()}");
                }
            }
            finally
            {
                if (File.Exists(batchFile))
                    File.Delete(batchFile);
            }
        }

        public void Dispose()
        {
            httpClient?.Dispose();
        }
    }

    // GitHub API 响应类
    public class GitHubTag
    {
        [JsonPropertyName("name")] public string Name { get; set; }

        [JsonPropertyName("zipball_url")] public string ZipballUrl { get; set; }

        [JsonPropertyName("tarball_url")] public string TarballUrl { get; set; }

        [JsonPropertyName("commit")] public GitHubCommit Commit { get; set; }
    }

    public class GitHubCommit
    {
        [JsonPropertyName("sha")] public string Sha { get; set; }

        [JsonPropertyName("url")] public string Url { get; set; }
    }

    public class GitHubRelease
    {
        [JsonPropertyName("url")] public string Url { get; set; }

        [JsonPropertyName("html_url")] public string HtmlUrl { get; set; }

        [JsonPropertyName("assets_url")] public string AssetsUrl { get; set; }

        [JsonPropertyName("upload_url")] public string UploadUrl { get; set; }

        [JsonPropertyName("tarball_url")] public string TarballUrl { get; set; }

        [JsonPropertyName("zipball_url")] public string ZipballUrl { get; set; }

        [JsonPropertyName("id")] public int Id { get; set; }

        [JsonPropertyName("tag_name")] public string TagName { get; set; }

        [JsonPropertyName("name")] public string Name { get; set; }

        [JsonPropertyName("body")] public string Body { get; set; }

        [JsonPropertyName("draft")] public bool Draft { get; set; }

        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }

        [JsonPropertyName("created_at")] public DateTime CreatedAt { get; set; }

        [JsonPropertyName("published_at")] public DateTime PublishedAt { get; set; }
    }

    // JSON配置类
    public class LeviConfig
    {
        [JsonPropertyName("format_version")] public int FormatVersion { get; set; }

        [JsonPropertyName("format_uuid")] public string FormatUuid { get; set; }

        [JsonPropertyName("tooth")] public string Tooth { get; set; }

        [JsonPropertyName("version")] public string Version { get; set; }

        [JsonPropertyName("info")] public Info Info { get; set; }

        [JsonPropertyName("variants")] public List<Variant> Variants { get; set; }
    }

    public class Info
    {
        [JsonPropertyName("name")] public string Name { get; set; }

        [JsonPropertyName("description")] public string Description { get; set; }

        [JsonPropertyName("tags")] public List<string> Tags { get; set; }

        [JsonPropertyName("avatar_url")] public string AvatarUrl { get; set; }
    }

    public class Variant
    {
        [JsonPropertyName("label")] public string Label { get; set; }

        // lip.toml（format = 4）新增：区分 client / server，替代旧的 label = "client" 约定
        [JsonPropertyName("side")] public string Side { get; set; }

        [JsonPropertyName("platform")] public string Platform { get; set; }

        [JsonPropertyName("dependencies")] public Dictionary<string, string> Dependencies { get; set; }

        [JsonPropertyName("assets")] public List<Asset> Assets { get; set; }

        [JsonPropertyName("remove_files")] public List<string> RemoveFiles { get; set; }

        [JsonPropertyName("scripts")] public Scripts Scripts { get; set; }
    }

    public class Asset
    {
        [JsonPropertyName("type")] public string Type { get; set; }

        [JsonPropertyName("urls")] public List<string> Urls { get; set; }

        [JsonPropertyName("placements")] public List<Placement> Placements { get; set; }
    }

    public class Placement
    {
        [JsonPropertyName("type")] public string Type { get; set; }

        [JsonPropertyName("src")] public string Src { get; set; }

        [JsonPropertyName("dest")] public string Dest { get; set; }
    }

    public class Scripts
    {
        [JsonPropertyName("post_install")] public List<string> PostInstall { get; set; }

        [JsonPropertyName("post_uninstall")] public List<string> PostUninstall { get; set; }
    }
}