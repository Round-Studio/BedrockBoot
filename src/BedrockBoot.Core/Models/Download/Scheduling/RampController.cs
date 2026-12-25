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

    /// <summary>增加连接。</summary>
    Spawn,

    /// <summary>剩余工作量已经很少，本轮先不加（下一轮若变慢会重新考虑）。</summary>
    PausedByEta,

    /// <summary>带宽饱和，暂缓增长，持续降速后重新探测。</summary>
    PausedBySaturation,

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
    private readonly AdaptiveDownloadOptions _options;
    private double _baselineSpeed;
    private double? _saturationSpeed;
    private int _lowSpeedSamples;
    private int _baselineConcurrency;
    private int _concurrency;
    private bool _etaPaused;
    private bool _locked;
    private TimeSpan _lastSpawnAt;

    public RampController(AdaptiveDownloadOptions options, int initialConcurrency, TimeSpan now)
    {
        _options = options;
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

        // 没有可切分区间 / 没有剩余数据 / 没有活着的连接（都在收尾），都没有增长的意义
        if (snapshot.Concurrency <= 0 || snapshot.NoSplittableWork || snapshot.RemainingBytes <= 0)
        {
            _lowSpeedSamples = 0;
            return RampDecision.Hold;
        }

        // 每次都等到"预热 + 一个完整周期"之后才判断：速率 EWMA 需要至少两个样本才可信，
        // 否则开局的爆发速率会把预计剩余时间算得过于乐观。
        if (now - _lastSpawnAt < _options.ProbeWarmup + _options.RampEpoch) return RampDecision.Hold;

        // 暂停期间也记录提速，即使当时的 ETA 很短，后续降速仍有参照。
        if (_saturationSpeed is double previousSpeed)
            _saturationSpeed = Math.Max(previousSpeed, snapshot.AggregateSpeed);

        // 剩余工作量少：软暂停而不是锁死。开局估时偏乐观时，后续变慢还能自动重新考虑。
        var threshold = _options.EtaToGrow.TotalSeconds * (_etaPaused ? 1.5 : 1.0);
        if (snapshot.Eta < threshold)
        {
            _etaPaused = true;
            _lowSpeedSamples = 0;
            LastReason = $"预计剩余 {snapshot.Eta:F0}s，暂不增加连接";
            return RampDecision.PausedByEta;
        }

        _etaPaused = false;

        if (_saturationSpeed is double referenceSpeed)
        {
            if (referenceSpeed > 0 && snapshot.AggregateSpeed <= referenceSpeed * _options.SaturationReprobeRatio)
                _lowSpeedSamples++;
            else
                _lowSpeedSamples = 0;

            if (_lowSpeedSamples < _options.SaturationReprobeSamples) return RampDecision.Hold;
            return TrySpawn(1, snapshot, now);
        }

        var nextAdd = Math.Min(_concurrency, _options.MaxConcurrency - _concurrency);
        if (_baselineConcurrency == 0) return TrySpawn(nextAdd, snapshot, now);

        var added = Math.Max(1, _concurrency - _baselineConcurrency);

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

            _saturationSpeed = Math.Max(_baselineSpeed, snapshot.AggregateSpeed);
            LastReason = $"新增连接只带来 {efficiency:P0} 的平均产出，持续降速后将重新探测";
            return RampDecision.PausedBySaturation;
        }

        return TrySpawn(nextAdd, snapshot, now);
    }

    private RampDecision TrySpawn(int add, in RateSnapshot snapshot, TimeSpan now)
    {
        // 大区间二分后两侧均应有足够的数据，收尾阶段限制扩容数量。
        add = (int)Math.Min(add, snapshot.RemainingBytes / _options.MinStealBytes - snapshot.Concurrency);
        if (add <= 0)
            return Lock(RampDecision.StopNotEnoughData, "剩余数据不足以喂饱新连接");

        _saturationSpeed = null;
        _lowSpeedSamples = 0;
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
