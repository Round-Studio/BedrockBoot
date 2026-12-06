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

namespace BedrockBoot.Core.Models.Download;

/// <summary>
///     服务器未按请求的 Range 返回数据（例如忽略 Range 直接返回整份文件），或分段长度与预期不符。
///     出现该异常时必须回退单线程下载，否则合并结果必然损坏。
/// </summary>
internal sealed class RangeNotHonoredException : Exception
{
    public RangeNotHonoredException(string message) : base(message)
    {
    }
}
