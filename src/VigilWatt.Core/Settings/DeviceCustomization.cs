using VigilWatt.Core.Models;

namespace VigilWatt.Core.Settings;

/// <summary>
/// 功 能： 保存单台设备的名称、图标与各状态的数字颜色覆盖值。
/// 2026/10/18 12:19:45 20211
/// 颜色为 null 表示跟随全局状态色；四档与 UiPalette.BatteryLevel 的阈值保持一致（≤20 低 / ≤50 中）。
/// </summary>
public sealed class DeviceCustomization
{
    public string? Name { get; set; }
    public DeviceKind? IconKind { get; set; }

    /// <summary>正常电量（>50%）的数字颜色，"#RRGGBB"。</summary>
    public string? ColorNormal { get; set; }

    /// <summary>中间电量（≤50%）的数字颜色。</summary>
    public string? ColorMid { get; set; }

    /// <summary>低电量（≤20%）的数字颜色。</summary>
    public string? ColorLow { get; set; }

    /// <summary>充电中的数字颜色。</summary>
    public string? ColorCharging { get; set; }

    /// <summary>
    /// 自定义图标图片的文件名（存在 AppPaths.RootDir\icons 下，只记文件名）。
    /// 设了就盖掉 <see cref="IconKind"/> 的内置图标，列表 / 小组件 / 贴片三处一起生效。
    /// </summary>
    public string? IconImage { get; set; }

    public bool HasColor =>
        ColorNormal != null || ColorMid != null || ColorLow != null || ColorCharging != null;

    public bool IsEmpty => Name == null && IconKind == null && !HasColor && IconImage == null;

    /// <summary>
    /// 当前状态该用哪一档颜色（返回十六进制串，null 表示没有覆盖）。
    /// 没单独设的档位回落到 <see cref="ColorNormal"/>，所以只设一个颜色就能管住整台设备。
    /// </summary>
    public string? ColorFor(int? percent, bool charging)
    {
        string? specific = charging ? ColorCharging
            : percent is null ? null
            : percent <= 20 ? ColorLow
            : percent <= 50 ? ColorMid
            : null;
        return specific ?? ColorNormal;
    }
}

public static class DeviceCustomizationResolver
{
    public static DeviceStatus ApplyName(DeviceStatus source, IReadOnlyDictionary<string, DeviceCustomization> customizations)
    {
        var result = source.Clone();
        if (customizations.TryGetValue(source.Id, out var custom) && !string.IsNullOrWhiteSpace(custom.Name))
            result.Name = custom.Name;
        return result;
    }

    public static DeviceStatus Apply(DeviceStatus source, IReadOnlyDictionary<string, DeviceCustomization> customizations)
    {
        var result = source.Clone();
        if (customizations.TryGetValue(source.Id, out var custom))
        {
            if (!string.IsNullOrWhiteSpace(custom.Name)) result.Name = custom.Name;
            if (custom.IconKind is { } kind) result.Kind = kind;
        }
        return result;
    }

    public static string DisplayName(string id, string fallback, IReadOnlyDictionary<string, DeviceCustomization> customizations) =>
        customizations.TryGetValue(id, out var custom) && !string.IsNullOrWhiteSpace(custom.Name)
            ? custom.Name
            : fallback;
}
