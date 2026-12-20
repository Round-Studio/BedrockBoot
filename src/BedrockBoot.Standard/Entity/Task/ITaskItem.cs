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

namespace BedrockBoot.Standard.Entity.Task;

public interface ITaskItem
{
    double Progress { get; }
    string StatusText { get; }
    string Title { get; }
    bool IsCompleted { get; }
    bool IsIndeterminate { get; }

    event Action<ITaskItem>? ProgressUpdated;

    /// <summary>
    ///     请求取消该任务（尽力而为：置取消令牌、终止子进程等），
    ///     支持取消的任务项重写此方法，不支持的走默认实现返回 false。
    /// </summary>
    /// <returns>true = 已发出取消请求</returns>
    virtual bool TryCancel() => false;
}
