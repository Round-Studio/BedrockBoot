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

namespace BedrockBoot.Core.Models.Download.Scheduling;

internal enum RampDecision
{
    /// <summary>本轮不动，下一个评估周期再看。</summary>
    Hold,

    /// <summary>增加连接（翻倍）。</summary>
    Spawn,

    /// <summary>剩余工作量已经很少，本轮先不加（下一轮若变慢会重新考虑）。</summary>
    PausedByEta,

    /// <summary>已贴到服务器/链路的总带宽上限，停止增长。</summary>
    StopSaturated,

    /// <summary>新增的连接被限速（服务端限制单 IP 并发等），停止增长。</summary>
    StopQualityLimited,

    /// <summary>剩余数据不足以喂饱新连接，停止增长。</summary>
    StopNotEnoughData
}

/// <summary>
///     并发爬升决策。纯逻辑、不碰 IO 与时钟（时间由调用方传入），便于离线单测。
///     策略：2 → 4 → 8 → 16 翻倍增长，每一步都必须拿到可测量的收益才继续。
/// </summary>
internal sealed class RampController
{
    private readonly long _blockSize;
    private readonly AdaptiveDownloadOptions _options;
    private double _baselineSpeed;
    private int _baselineConcurrency;
    private int _concurrency;
    private bool _etaPaused;
    private bool _locked;
    private TimeSpan _lastSpawnAt;

    public RampController(AdaptiveDownloadOptions options, long blockSize, int initialConcurrency, TimeSpan now)
    {
        _options = options;
        _blockSize = Math.Max(1, blockSize);
        _concurrency = Math.Clamp(initialConcurrency, 1, options.MaxConcurrency);
        _lastSpawnAt = now;
    }

    /// <summary>当前已派生的连接数（含尚未真正开始下载的）。</summary>
    public int Concurrency => _concurrency;

    /// <summary>本轮需要新增的连接数。</summary>
    public int PendingAdd { get; private set; }

    /// <summary>最近一轮新增连接的起始编号，用于区分"老连接"和"新连接"。</summary>
    public int NewWorkerFrom { get; private set; }

    public bool Locked => _locked;

    public string LastReason { get; private set; } = string.Empty;

    public RampDecision Evaluate(in RateSnapshot snapshot, TimeSpan now)
    {
        PendingAdd = 0;
        LastReason = string.Empty;

        if (_locked) return RampDecision.Hold;
        if (_concurrency >= _options.MaxConcurrency)
            return Lock(RampDecision.Hold, $"已达最大连接数 {_options.MaxConcurrency}");

        // 所有块都已被认领 / 没有剩余数据 / 没有活着的连接（都在收尾），都没有增长的意义
        if (snapshot.Concurrency <= 0 || snapshot.AllBlocksClaimed || snapshot.RemainingBytes <= 0)
            return RampDecision.Hold;

        // 每次都等到"预热 + 一个完整周期"之后才判断：速率 EWMA 需要至少两个样本才可信，
        // 否则开局的爆发速率会把预计剩余时间算得过于乐观。
        if (now - _lastSpawnAt < _options.ProbeWarmup + _options.RampEpoch) return RampDecision.Hold;

        // 剩余工作量少：软暂停而不是锁死。开局估时偏乐观时，后续变慢还能自动重新考虑。
        var threshold = _options.EtaToGrow.TotalSeconds * (_etaPaused ? 1.5 : 1.0);
        if (snapshot.Eta < threshold)
        {
            _etaPaused = true;
            LastReason = $"预计剩余 {snapshot.Eta:F0}s，暂不增加连接";
            return RampDecision.PausedByEta;
        }

        _etaPaused = false;

        if (_baselineConcurrency == 0)
        {
            // 第一次增长：还没有可比对的基线，只看"剩下的活够不够多"
            var firstAdd = Math.Min(_options.MaxConcurrency, _concurrency * 2) - _concurrency;
            if (firstAdd <= 0) return Lock(RampDecision.Hold, "无法继续翻倍");
            if (snapshot.RemainingBytes < _blockSize * firstAdd)
                return Lock(RampDecision.StopNotEnoughData, "剩余数据不足以喂饱新连接");

            return Spawn(firstAdd, snapshot, now);
        }

        var added = Math.Max(1, _concurrency - _baselineConcurrency);
        if (snapshot.RemainingBytes < _blockSize * added)
            return Lock(RampDecision.StopNotEnoughData, "剩余数据不足以喂饱新连接");

        // 每条新增连接平均产出了多少条"老连接"的吞吐：1.0 = 完美线性，0 = 完全没提速
        var averageBefore = _baselineSpeed / Math.Max(1, _baselineConcurrency);
        var efficiency = averageBefore > 1
            ? (snapshot.AggregateSpeed - _baselineSpeed) / (added * averageBefore)
            : 0;

        if (efficiency < _options.MinGrowEfficiency)
        {
            var ratio = snapshot.OldWorkersMedianRate > 1
                ? snapshot.NewWorkersMedianRate / snapshot.OldWorkersMedianRate
                : 1;

            if (ratio < _options.LowQualityRatio)
                return Lock(RampDecision.StopQualityLimited,
                    $"新连接速率仅为中位数的 {ratio:P0}，判定为连接受限");

            return Lock(RampDecision.StopSaturated,
                $"新增连接只带来 {efficiency:P0} 的平均产出，判定为带宽饱和");
        }

        var nextAdd = Math.Min(_options.MaxConcurrency, _concurrency * 2) - _concurrency;
        if (nextAdd <= 0) return Lock(RampDecision.Hold, $"已达最大连接数 {_options.MaxConcurrency}");

        return Spawn(nextAdd, snapshot, now);
    }

    private RampDecision Spawn(int add, in RateSnapshot snapshot, TimeSpan now)
    {
        _baselineConcurrency = _concurrency;
        _baselineSpeed = snapshot.AggregateSpeed;
        NewWorkerFrom = _concurrency;
        _concurrency += add;
        PendingAdd = add;
        _lastSpawnAt = now;
        return RampDecision.Spawn;
    }

    private RampDecision Lock(RampDecision decision, string reason)
    {
        _locked = true;
        LastReason = reason;
        return decision;
    }
}
