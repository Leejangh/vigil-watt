using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 监听耳机类设备的离线→上线翻转，自动把系统默认输出切到匹配的音频端点；断开时切回。
/// 2026/11/30 02:50:00 Leejangho
/// DeviceUpdated 每个轮询周期都发，必须自己记上一次的在线状态，只在翻转瞬间动作。
/// </summary>
public static class AudioAutoSwitch
{
    private static readonly object Gate = new();
    private static bool? _headsetOnline;
    private static string? _savedEndpointId;
    private static string? _savedEndpointName;
    private static int _busy;

    /// <summary>上次切换到的耳机端点（用于日志与防重复）。</summary>
    private static string? _switchedEndpointId;

    /// <summary>
    /// 秒级响应的两个节拍，都只催耳机所属的那一个插件（RequestPollAsync(pluginName)），别的设备不被打扰：
    /// 在用期 1 秒一拍，两次失败即判离线 → 关机约 2 秒切回；离线期 2.5 秒一拍做在线探测 → 开机约 3 秒切过去。
    /// RequestPollAsync 与整轮互斥且复用，不会堆积。
    /// </summary>
    private static System.Threading.Timer? _inUseTimer;
    private static System.Threading.Timer? _probeTimer;
    private static string _pluginName = "";

    public static void OnDeviceUpdated(DeviceStatus device, AppSettings settings)
    {
        if (!settings.AutoSwitchAudio || string.IsNullOrWhiteSpace(settings.AutoSwitchAudioPattern))
        {
            StopTimers();
            return;
        }
        if (device.Kind != DeviceKind.Headset) return;

        lock (Gate)
        {
            if (_pluginName.Length == 0)
                _pluginName = device.Id.Contains(':') ? device.Id.Split(':')[0] : "AsusRog";
        }

        bool online = device.IsOnline;
        bool? previous;
        lock (Gate)
        {
            previous = _headsetOnline;
            _headsetOnline = online;
            if (previous == online)
            {
                // 首次更新即离线：没有翻转，但要开始在线探测（不然开机永远等 15 秒发现节拍）
                if (previous == false) StartProbeTimer();
                return;
            }
        }

        Log.Debug($"自动切换输出: 耳机状态翻转 Online={online}（上一态={previous?.ToString() ?? "无"}）");
        if (online)
        {
            StopProbeTimer();
            SwitchToHeadset(settings);
        }
        else
        {
            StopInUseTimer();
            RestorePrevious(settings);
            StartProbeTimer();
        }
    }

    private static void StopTimers()
    {
        StopInUseTimer();
        StopProbeTimer();
    }

    private static void StartInUseTimer()
    {
        lock (Gate)
        {
            _inUseTimer ??= new System.Threading.Timer(_ => KickPoll(), null,
                TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    private static void StopInUseTimer()
    {
        lock (Gate)
        {
            _inUseTimer?.Dispose();
            _inUseTimer = null;
        }
    }

    /// <summary>耳机离线期间的在线探测节拍：催一轮单插件轮询，探测成功即认领上线。</summary>
    private static void StartProbeTimer()
    {
        lock (Gate)
        {
            _probeTimer ??= new System.Threading.Timer(_ => KickPoll(), null,
                TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(2.5));
        }
    }

    private static void StopProbeTimer()
    {
        lock (Gate)
        {
            _probeTimer?.Dispose();
            _probeTimer = null;
        }
    }

    private static void KickPoll()
    {
        try
        {
            string plugin = _pluginName.Length > 0 ? _pluginName : "AsusRog";
            App.Services.Manager.RequestPollAsync(plugin);
        }
        catch (Exception ex)
        {
            Log.Debug($"自动切换看门狗轮询失败: {ex.Message}");
        }
    }

    /// <summary>切到匹配关键字的第一条端点；端点常比 HID 晚出现，重试 6 次 × 1 秒。</summary>
    private static void SwitchToHeadset(AppSettings settings)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                for (int attempt = 1; attempt <= 6; attempt++)
                {
                    var current = AudioDefaultSwitcher.GetDefault();
                    var endpoints = AudioDefaultSwitcher.ListRenderEndpoints();
                    var target = endpoints.FirstOrDefault(e =>
                        e.Name.Contains(settings.AutoSwitchAudioPattern, StringComparison.OrdinalIgnoreCase));

                    if (target == null)
                    {
                        Log.Once(LogLevel.Info, "audio-switch-no-endpoint",
                            $"自动切换输出: 没有名字含「{settings.AutoSwitchAudioPattern}」的音频端点（第 {attempt}/6 次等待）");
                        Thread.Sleep(1000);
                        continue;
                    }

                    // 默认输出已经是耳机：记下状态即可，别把耳机自己存成"之前的设备"
                    if (current != null && current.Id == target.Id)
                    {
                        Log.Once(LogLevel.Info, "audio-switch-already",
                            $"自动切换输出: 默认输出已是 {target.Name}");
                        return;
                    }

                    if (!AudioDefaultSwitcher.SetDefault(target.Id))
                    {
                        Log.Warn($"自动切换输出失败 (hr=0x{AudioDefaultSwitcher.LastHResult:X8}): {target.Name}");
                        return;
                    }

                    lock (Gate)
                    {
                        if (current != null)
                        {
                            _savedEndpointId = current.Id;
                            _savedEndpointName = current.Name;
                        }
                        _switchedEndpointId = target.Id;
                    }
                    Log.Info($"自动切换输出: {current?.Name ?? "(未知)"} → {target.Name}");
                    StopProbeTimer();
                    StartInUseTimer();
                    return;
                }
                Log.Info("自动切换输出: 等了 6 秒仍没出现匹配的音频端点，放弃本轮");
            }
            catch (Exception ex)
            {
                Log.Warn($"自动切换输出异常: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        });
    }

    /// <summary>耳机断开：切回连接耳机之前记下的那台设备（它必须还在系统里）。</summary>
    private static void RestorePrevious(AppSettings settings)
    {
        StopInUseTimer();
        if (!settings.AutoSwitchBackAudio) return;
        string? endpointId, endpointName, switchedId;
        lock (Gate)
        {
            endpointId = _savedEndpointId;
            endpointName = _savedEndpointName;
            switchedId = _switchedEndpointId;
            _savedEndpointId = null;
            _savedEndpointName = null;
            _switchedEndpointId = null;
        }

        // 从没切过（比如本功能装好前耳机就连着），没有"之前"可言
        if (endpointId == null || switchedId == null) return;

        bool stillExists = AudioDefaultSwitcher.ListRenderEndpoints()
            .Any(e => e.Id == endpointId);
        if (!stillExists)
        {
            Log.Info($"自动切回输出: 原设备 {endpointName} 已不在系统里，保持现状");
            return;
        }

        if (AudioDefaultSwitcher.SetDefault(endpointId))
            Log.Info($"自动切回输出: {endpointName}");
        else
            Log.Warn($"自动切回输出失败 (hr=0x{AudioDefaultSwitcher.LastHResult:X8}): {endpointName}");
    }
}
