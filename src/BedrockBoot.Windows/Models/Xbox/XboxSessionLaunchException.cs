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

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     多账户启动时 Xbox 会话的准备或传输失败。启动已中止，游戏没有被启动。
///     不回退到本机账户：用户选的是另一个账户，悄悄换人启动只会让人以为切换成功。
/// </summary>
public sealed class XboxSessionLaunchException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>会话申请任务被用户取消：启动照常中止，但界面不必再当成错误去提示。</summary>
    public bool IsCancelled { get; init; }
}
