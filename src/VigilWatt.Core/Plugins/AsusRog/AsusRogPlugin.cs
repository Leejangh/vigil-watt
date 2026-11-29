using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.AsusRog;

/// <summary>
/// 功 能： 华硕 ROG 无线耳机（0B05:1AFA）插件 —— 0xCC/12 读电源与充电状态。
/// 2026/10/24 01:30:00 Leejangho
/// 帧与字段见 docs/hardware/asus-rog.md §1；本机 ROG DELTA II 实测。
/// </summary>
public sealed class AsusRogPlugin : BatteryPluginBase
{
    public const ushort AsusVid = 0x0B05;

    /// <summary>厂商集合的 usage page；本机 dongle 上是 0xFF00:0x0001。</summary>
    private const ushort VendorUsagePage = 0xFF00;

    private const int VendorReportLength = 64;

    public override string Name => "AsusRog";
    public override string DisplayName => "华硕";
    public override string DisplayNameEn => "ASUS";
    public override DeviceKind Kind => DeviceKind.Headset;

    /// <summary>要发查询帧，只能走 SupportsDiscoveryProbe 这条节拍，不能走纯被动那一条。</summary>
    public override bool SupportsDiscoveryProbe => true;

    /// <summary>
    /// 2.5 秒 &lt; 15 秒节拍，每一拍都能重探；同时是"耳机接入自动切换输出"的开机探测节拍
    /// （AudioAutoSwitch 每 2.5 秒催一轮单插件轮询，耳机关机→开机的发现延迟压到 3 秒内）。
    /// </summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// 有查询命令、空读即"耳机没开或没连上"，按传统查询型插件计失败。
    /// MaxFailures=2（默认 3）：耳机开关机要尽快反映到"自动切换声音输出"，多容忍一次偶发丢帧即可。
    /// BackoffCap=5 秒：熔断退避沿用全局 30 秒起步会把下次开机确认拖到 30 秒后，封顶 5 秒才对得起秒级切换。
    /// </summary>
    protected override OfflinePolicy Offline { get; } = new()
    {
        Silence = TimeSpan.Zero,
        CountPollFailures = true,
        MaxFailures = 2,
        BackoffCap = TimeSpan.FromSeconds(5),
    };

    /// <summary>同品牌其它接口（consumer/audio 控制）不带 64 字节双向厂商通道，只有它说本协议。</summary>
    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (info.VendorId != AsusVid) return false;
        if (info.UsagePage != VendorUsagePage && info.Usage != VendorUsagePage) return false;
        return info.InputReportLength == VendorReportLength
            && info.OutputReportLength == VendorReportLength;
    }

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        var power = ReadPower(handle);
        if (power == null)
        {
            Log.Once(LogLevel.Debug, $"{handle.Info.DevicePath}|no-power", "华硕耳机 POWER 无应答（未开机或未连上）");
            return null;
        }
        return ("rog-0xCC", power.Value.Percent, power.Value.Charging);
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;

        var power = ReadPower(dev.Handle);
        if (power == null)
        {
            ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return (power.Value.Percent, power.Value.Charging);
    }

    protected override string BuildDisplayName(HidDeviceInfo info)
        => string.IsNullOrEmpty(info.Product) ? $"华硕 ({info.VidPid})" : $"华硕 {info.Product}";

    /// <summary>先读电源；充电位单独一条命令，读不到就留 Unknown，不影响电量。</summary>
    private static (int Percent, ChargingState Charging)? ReadPower(HidDeviceHandle handle)
    {
        var data = Query(handle, AsusRogCodec.CmdPower);
        if (data == null || !AsusRogCodec.TryParsePower(data, out int percent, out _, out _)) return null;

        var charging = ChargingState.Unknown;
        var chargeData = Query(handle, AsusRogCodec.CmdCharging);
        if (chargeData != null && AsusRogCodec.TryParseCharging(chargeData, out bool isCharging))
            charging = isCharging ? ChargingState.Charging : ChargingState.Discharging;

        return (percent, charging);
    }

    /// <summary>发一条读命令并等回显 group+command 的应答。先排空迟到帧，避免把上一条结果当本轮。</summary>
    private static byte[]? Query(HidDeviceHandle handle, byte command)
    {
        Drain(handle);
        if (!handle.WriteOutput(AsusRogCodec.BuildRead(command), TimeSpan.FromMilliseconds(500))) return null;

        var deadline = DateTime.UtcNow + ReplyWindow;
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(300));
            if (input == null) continue;
            if (AsusRogCodec.TryParse(input, command, out var payload)) return payload;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"华硕 无关帧: {Log.Hex(input)}");
        }
        return null;
    }

    /// <summary>最多丢 4 条残留帧；超时读会被下一次调用取走，不会堆积。</summary>
    private static void Drain(HidDeviceHandle handle)
    {
        for (int i = 0; i < 4; i++)
        {
            if (handle.ReadInput(TimeSpan.FromMilliseconds(1)) == null) return;
        }
    }

    /// <summary>应答窗口 1.2 秒：本机往返 &lt;30ms，耳机从休眠唤醒时要更久。</summary>
    private static readonly TimeSpan ReplyWindow = TimeSpan.FromMilliseconds(1200);
}
