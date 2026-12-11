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
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Models.Account.Microsoft;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Capes;
using BedrockBoot.Models.Pack.Game.ShareData;
using BedrockBoot.Standard.Entity.Game.Pack.Capes;
using BedrockBoot.Standard.Entity.Info.Data;
using ICSharpCode.SharpZipLib.Zip;
using Round.SDK.Entity;

namespace BedrockBoot.Microsoft
{
    class Program
    {
        static async Task Main(string[] args)
        {
            var folder = "D:\\BedrockBoot";
            var core = new ShareCore(folder);
            Console.WriteLine("Generating data hash index...");
            var dataIndex =
                core.GenerateDataHashIndex(
                    GameInfoHelper.GetVersionConfig("D:\\BedrockBoot\\bedrock_versions\\Fake Java"));
            Console.WriteLine("Data hash index generated.");
            Console.WriteLine($"Data count: {dataIndex.Count}");

            var config = new ConfigEntity<List<InstanceDataFileInfo>>("E://testIndex.json");
            config.Data = dataIndex;
            config.Save();
        }
    }
}

