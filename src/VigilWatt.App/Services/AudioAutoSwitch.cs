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
    /// 耳机在用时的快速看门狗。主轮询 60 秒一拍、判离线要 2 次失败，耳机关机最久要两分钟才反映出来；
    /// 这里每 4 秒催一轮，把"关机→切回"压到十秒级。RequestPollAsync 自带复用保护，不会堆积。
    /// </summary>
    private static System.Threading.Timer? _watchdog;

    public static void OnDeviceUpdated(DeviceStatus device, AppSettings settings)
    {
        if (!settings.AutoSwitchAudio || string.IsNullOrWhiteSpace(settings.AutoSwitchAudioPattern)) return;
        if (device.Kind != DeviceKind.Headset) return;

        bool online = device.IsOnline;
        bool? previous;
        lock (Gate)
        {
            previous = _headsetOnline;
            _headsetOnline = online;
            if (previous == online) return;   // 非翻转，或首次更新即离线：都不动
        }

        Log.Debug($"自动切换输出: 耳机状态翻转 Online={online}（上一态={previous?.ToString() ?? "无"}）");
        if (online) SwitchToHeadset(settings);
        else RestorePrevious(settings);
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
                    StartWatchdog();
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

    /// <summary>耳机正在当输出：每 5 秒催一轮轮询，让"耳机关机"尽快被插件判成离线（2 次失败约 10 秒）。</summary>
    private static void StartWatchdog()
    {
        lock (Gate)
        {
            _watchdog ??= new System.Threading.Timer(_ =>
            {
                try
                {
                    App.Services.Manager.RequestPollAsync();
                }
                catch (Exception ex)
                {
                    Log.Debug($"自动切换看门狗轮询失败: {ex.Message}");
                }
            }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
    }

    private static void StopWatchdog()
    {
        lock (Gate)
        {
            _watchdog?.Dispose();
            _watchdog = null;
        }
    }

    /// <summary>耳机断开：切回连接耳机之前记下的那台设备（它必须还在系统里）。</summary>
    private static void RestorePrevious(AppSettings settings)
    {
        StopWatchdog();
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
