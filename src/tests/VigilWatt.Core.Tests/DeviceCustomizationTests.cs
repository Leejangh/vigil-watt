using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using System.Text.Json;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 覆盖设备自定义值解析及原始状态隔离。
/// 2026/10/18 12:19:45 20211
/// </summary>
public sealed class DeviceCustomizationTests
{
    [Fact]
    public void Apply_OverridesPresentationWithoutMutatingSource()
    {
        var source = new DeviceStatus
        {
            Id = "ble:device-1", Name = "原始名称", Source = DeviceSource.Ble, Kind = DeviceKind.Headset,
        };
        var customizations = new Dictionary<string, DeviceCustomization>
        {
            [source.Id] = new() { Name = "书房耳机", IconKind = DeviceKind.Unknown },
        };

        var result = DeviceCustomizationResolver.Apply(source, customizations);

        Assert.NotSame(source, result);
        Assert.Equal("书房耳机", result.DisplayName);
        Assert.Equal(DeviceKind.Unknown, result.Kind);
        Assert.Equal("原始名称", source.DisplayName);
        Assert.Equal(DeviceKind.Headset, source.Kind);
    }

    [Fact]
    public void DisplayName_UsesOverrideAndFallsBackForUncustomizedDevice()
    {
        var customizations = new Dictionary<string, DeviceCustomization>
        {
            ["device-1"] = new() { Name = "桌面鼠标" },
        };

        Assert.Equal("桌面鼠标", DeviceCustomizationResolver.DisplayName("device-1", "Mouse", customizations));
        Assert.Equal("Keyboard", DeviceCustomizationResolver.DisplayName("device-2", "Keyboard", customizations));
    }

    [Fact]
    public void ApplyName_KeepsOriginalDeviceKindForHistorySamples()
    {
        var source = new DeviceStatus
        {
            Id = "device-1", Name = "Headset", Source = DeviceSource.Ble, Kind = DeviceKind.Headset,
        };
        var customizations = new Dictionary<string, DeviceCustomization>
        {
            [source.Id] = new() { Name = "Desk", IconKind = DeviceKind.Mouse },
        };

        var result = DeviceCustomizationResolver.ApplyName(source, customizations);

        Assert.Equal("Desk", result.Name);
        Assert.Equal(DeviceKind.Headset, result.Kind);
    }

    [Fact]
    public void ImageKey_UsesOverrideAndFallsBack()
    {
        var customizations = new Dictionary<string, DeviceCustomization>
        {
            ["device-1"] = new() { ImageKey = "color-pink-side" },
            ["device-2"] = new() { ImageKey = "  " },
        };

        Assert.Equal("color-pink-side", DeviceCustomizationResolver.ImageKey("device-1", customizations));
        Assert.Null(DeviceCustomizationResolver.ImageKey("device-2", customizations));
        Assert.Null(DeviceCustomizationResolver.ImageKey("device-3", customizations));
    }

    [Fact]
    public void Customization_RoundTripsThroughSettingsJsonShape()
    {
        var value = new Dictionary<string, DeviceCustomization>
        {
            ["device-1"] = new()
            {
                Name = "Desk", IconKind = DeviceKind.Mouse, ImageKey = "color-pink-side",
                OriginalName = "MX Master 3S",
            },
        };

        var json = JsonSerializer.Serialize(value);
        var restored = JsonSerializer.Deserialize<Dictionary<string, DeviceCustomization>>(json)!;

        Assert.Equal("Desk", restored["device-1"].Name);
        Assert.Equal(DeviceKind.Mouse, restored["device-1"].IconKind);
        Assert.Equal("color-pink-side", restored["device-1"].ImageKey);
        Assert.Equal("MX Master 3S", restored["device-1"].OriginalName);
    }

    [Fact]
    public void ColorFor_PicksSlotMatchingBatteryLevel()
    {
        var custom = new DeviceCustomization
        {
            ColorNormal = "#111111",
            ColorMid = "#222222",
            ColorLow = "#333333",
            ColorCharging = "#444444",
        };

        Assert.Equal("#111111", custom.ColorFor(80, false));
        Assert.Equal("#222222", custom.ColorFor(50, false));
        Assert.Equal("#333333", custom.ColorFor(20, false));
        Assert.Equal("#444444", custom.ColorFor(80, true));
    }

    [Theory]
    [InlineData(80)]
    [InlineData(50)]
    [InlineData(20)]
    [InlineData(null)]
    public void ColorFor_FallsBackToNormalWhenSpecificSlotUnset(int? percent)
    {
        // 只设一个颜色就该管住整台设备，包括低电量与未知电量
        var custom = new DeviceCustomization { ColorNormal = "#ABCDEF" };
        Assert.Equal("#ABCDEF", custom.ColorFor(percent, false));
    }

    [Fact]
    public void ColorFor_ChargingFallsBackToNormalWhenChargingSlotUnset()
    {
        var custom = new DeviceCustomization { ColorNormal = "#ABCDEF" };
        Assert.Equal("#ABCDEF", custom.ColorFor(80, true));
    }

    [Fact]
    public void ColorFor_ReturnsNullWhenNothingConfigured()
    {
        Assert.Null(new DeviceCustomization().ColorFor(42, false));
        Assert.Null(new DeviceCustomization().ColorFor(42, true));
    }

    [Fact]
    public void IsEmpty_TracksAllFourKindsOfOverride()
    {
        Assert.True(new DeviceCustomization().IsEmpty);
        Assert.False(new DeviceCustomization { Name = "x" }.IsEmpty);
        Assert.False(new DeviceCustomization { IconKind = DeviceKind.Mouse }.IsEmpty);
        Assert.False(new DeviceCustomization { ColorLow = "#123456" }.IsEmpty);
        Assert.False(new DeviceCustomization { IconImage = "abcd_123.png" }.IsEmpty);
        Assert.False(new DeviceCustomization { ImageKey = "color-pink-side" }.IsEmpty);
        Assert.True(new DeviceCustomization { OriginalName = "Mouse" }.IsEmpty);
    }

    [Fact]
    public void Colors_SurviveSettingsJsonRoundTrip()
    {
        var value = new Dictionary<string, DeviceCustomization>
        {
            ["device-1"] = new() { Name = "Desk", ColorNormal = "#112233", ColorCharging = "#445566" },
        };

        var restored = JsonSerializer.Deserialize<Dictionary<string, DeviceCustomization>>(
            JsonSerializer.Serialize(value))!;

        Assert.Equal("#112233", restored["device-1"].ColorNormal);
        Assert.Equal("#445566", restored["device-1"].ColorCharging);
        Assert.Null(restored["device-1"].ColorLow);
    }
}
