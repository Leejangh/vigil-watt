using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 插件改名 AsusRog → Asus 后的配置迁移。不迁移的话老用户升级后：插件开关回落到默认关闭、
/// 自定义图片图标消失、音频自动切换的触发设备认不出来。
/// </summary>
public class PluginRenameMigrationTests
{
    private static AppSettings Legacy()
    {
        var s = new AppSettings();
        s.PluginEnabled["AsusRog"] = true;
        s.AutoSwitchTriggerDeviceId = "asusrog:0268615A1C2F3FED";
        s.DeviceCustomizations["asusrog:0268615A1C2F3FED"] = new DeviceCustomization { IconImage = "a.png" };
        s.BlockedDevices["asusrog:0268615A1C2F3FED"] = new BlockedDevice { Name = "ROG DELTA II" };
        s.DismissedDevices["asusrog:0268615A1C2F3FED"] = 123;
        s.IgnoredDevices["asusrog:0268615A1C2F3FED"] = new IgnoredDevice { Name = "ROG DELTA II" };
        return s;
    }

    [Fact]
    public void MovesEveryDeviceScopedKeyToTheNewPrefix()
    {
        var s = Legacy();

        AppSettings.MigrateRenamedPlugins(s);

        Assert.True(s.PluginEnabled["Asus"]);
        Assert.Equal("asus:0268615A1C2F3FED", s.AutoSwitchTriggerDeviceId);
        Assert.True(s.DeviceCustomizations.ContainsKey("asus:0268615A1C2F3FED"));
        Assert.Equal("a.png", s.DeviceCustomizations["asus:0268615A1C2F3FED"].IconImage);
        Assert.True(s.BlockedDevices.ContainsKey("asus:0268615A1C2F3FED"));
        Assert.True(s.DismissedDevices.ContainsKey("asus:0268615A1C2F3FED"));
        Assert.True(s.IgnoredDevices.ContainsKey("asus:0268615A1C2F3FED"));
        Assert.DoesNotContain(s.DeviceCustomizations.Keys, k => k.StartsWith("asusrog:"));
        Assert.DoesNotContain(s.BlockedDevices.Keys, k => k.StartsWith("asusrog:"));
        Assert.DoesNotContain(s.DismissedDevices.Keys, k => k.StartsWith("asusrog:"));
        Assert.DoesNotContain(s.IgnoredDevices.Keys, k => k.StartsWith("asusrog:"));
    }

    [Fact]
    public void KeepsKeysThatNeverUsedTheOldPrefix()
    {
        var s = Legacy();
        s.DeviceCustomizations["rapoo:3B213820E0E8EBA2"] = new DeviceCustomization { Name = "VT3 MAX" };

        AppSettings.MigrateRenamedPlugins(s);

        Assert.Equal("VT3 MAX", s.DeviceCustomizations["rapoo:3B213820E0E8EBA2"].Name);
    }

    [Fact]
    public void IsIdempotent()
    {
        var s = Legacy();

        AppSettings.MigrateRenamedPlugins(s);
        AppSettings.MigrateRenamedPlugins(s);

        Assert.Single(s.DeviceCustomizations);
        Assert.Equal("asus:0268615A1C2F3FED", s.AutoSwitchTriggerDeviceId);
    }

    [Fact]
    public void CleanSettingsAreUntouched()
    {
        var s = new AppSettings();
        var before = s.AutoSwitchTriggerDeviceId;

        AppSettings.MigrateRenamedPlugins(s);

        Assert.Equal(before, s.AutoSwitchTriggerDeviceId);
        Assert.Empty(s.DeviceCustomizations);
        Assert.False(s.PluginEnabled["Asus"]);
    }
}
