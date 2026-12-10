# 个人自用版（fork）说明

> 这一支不是官方发布。它以上游 [evren-oct/vigil-watt](https://github.com/evren-oct/vigil-watt) 为基础，
> 加了这台机器日常要用的几处改动，并把差异、实测证据和已知边界都记在这里。
> 想装就走 [fork 的 Releases](https://github.com/Leejangh/vigil-watt/releases)，源码看分支 `release/1.4.2`。

## 1. 定位

- **只为本机自用**：作者发新版我不跟，版本号是我自己的；不做自动更新（见 §10）。
- **不动作者仓库**：这个分支只在本人的 fork 上；作者仓库（issue、PR、Release）由我另外按 PR 流程提交，见 §2。
- **数据位置与官方版相同**：Velopack 的 `packId` 仍是 `VigilWattApp`，设置和历史在 `%LOCALAPPDATA%\VigilWatt`。装过官方版再装这一版会**接管同一安装位置**（不会删数据）；两者共存只能用 Portable。
- 许可证沿用上游 MIT；上游的协议、安全与文档约定（`AGENTS.md`）照旧适用。

## 2. 与上游的关系

- 基线：`origin/dev` 的 `e57d11e`（2026-12 的上游 UI 重构那批）。相对 `origin/dev` 是 **65 个文件 +2384/−174**。
- 纯新增 10 个文件：`docs/hardware/asus-headset.md`、`docs/hardware/keychron.md`、`Services/AudioAutoSwitch.cs`、`Services/AudioDefaultSwitcher.cs`、`Services/DeviceIconStore.cs`、`Plugins/Asus/AsusConnectionPolicy.cs`、`Plugins/Mchose/MchoseG87V3Codec.cs`、`AsusConnectionPolicyTests.cs`、`MchoseG87V3CodecTests.cs`、`PluginRenameMigrationTests.cs`。
- 值得给上游的部分已经拆成 5 个独立 PR（base = `dev`，都是单提交、从 `origin/dev` 起、没带 `-s ours` 那条合并提交）：

  | PR | 分支 | 内容 |
  |---|---|---|
  | [#137](https://github.com/evren-oct/vigil-watt/pull/137) | `fix/device-image-failure-kind` | 产品图双源失败保留原因 + 失败种类 |
  | [#138](https://github.com/evren-oct/vigil-watt/pull/138) | `feat/mchose-g87-v3-keyboard` | 迈从 G87 V3 电量 |
  | [#139](https://github.com/evren-oct/vigil-watt/pull/139) | `feat/asus-rog-headset` | 华硕 ROG 耳机 0xCC 通道 |
  | [#140](https://github.com/evren-oct/vigil-watt/pull/140) | `feat/ui-icons-window-memory` | 主窗口记忆 + 自定义图标 |
  | [#141](https://github.com/evren-oct/vigil-watt/pull/141) | `feat/audio-auto-switch` | 耳机接入自动切换音频输出 |

- 只留本地的部分（进 PR 没意义）：启动时检查更新开关、`asusrog:`→`asus:` 的配置/历史库迁移、版本号与打包文档、`docs/INDEX.md`。

## 3. 耳机接入后自动切换系统默认音频输出

- 触发条件：指定某台设备（`AutoSwitchTriggerDeviceId`，本机为 `asus:0268615A1C2F3FED`）从离线变上线，就把它对应的输出端点设为默认；下线则切回原来那台。
- 端点选择：优先用显式配好的端点 Id（`AutoSwitchOnConnectEndpointId` / `AutoSwitchOffConnectEndpointId`）；没配才按名字模式（`AutoSwitchAudioPattern`，默认 `ROG DELTA`）回落——**配了 Id 却找不到就不动手**，不瞎猜别的设备。
- 上线时最多等 6 次、每次 1 秒，等目标端点出现；离线期间每 2.5 秒催一次插件轮询，好让"耳机回来了"尽早被发现。
- 切回时会记住切换前的端点，不靠"第一个不匹配的端点"这种猜测（那条只是兜底）。
- 实现：`Services/AudioAutoSwitch.cs`（283 行）+ `Services/AudioDefaultSwitcher.cs`（167 行，WinRT 枚举端点 + `IPolicyConfigVista` 设默认）。设置页「提醒」组四个下拉/勾选。

## 4. 耳机开机后 3 秒内切回（原 30.2 秒）

- 现象：耳机断电时快（接收器自己发休眠/关机帧，0.05 秒就判离线）；再开机却要等 **30.2 秒**，三次插拔都一样。
- 原因：断电时 3 次查询失败触发写熔断，退避 30 秒内**一帧都不发**，而华硕接收器在耳机开机时不主动上报（`Plugins/Asus` 没有被动流），只能等退避期满发出第一帧才知道耳机回来了——慢在"发现"，不在"切换"。
- 做法：`AsusPlugin` 覆写 `BreakerProbeInterval = 3 秒`（半开探活，熔断期每 3 秒发一帧探活，失败不计账、不升档）。实测熔断后 7.6 / 12.7 秒即恢复应答，切回耗时约 3~5 秒。
- 代价：耳机不在时 ≈20 帧/分钟，且只在熔断期；退回原行为只删这一行。规则见 `hardware/safety.md` §3 规则 3 ③。
- 试过并否掉的方案：监听音频端点到达（`DeviceInformation.CreateWatcher(MediaDevice.GetAudioRenderSelector())`）——本机端点节点开机即常驻、耳机断电也不移除，永远收不到 Added。

## 5. 华硕 ROG 耳机（`0B05:1AFA`）

- 通道：HID 厂商自定义 `usage=0xFF00/0x0001`，in/out 各 64 字节，report id `0xCC`；电量帧 `0x07`、充电帧 `0x08`。协议细节见 `hardware/asus-headset.md`，品牌记录见 `hardware/brands/asus-rog.md` §5。
- 徽标：`0xCC` 帧里没有连接方式字段，而规则不允许把 HID 来源兜底成 2.4G，于是列表一直显示「未知」。新增 `AsusConnectionPolicy`：只对这条已核实的接收器指纹记 `Inferred(Wireless24G)`，键盘通道 `0x1ACE` 保持空值（本机没有华硕键盘真机，接收器槽位里可能是任何 ROG 设备，标错会一直错）。
- USB-C 接线实测：插线那一秒 PnP 新到 `USB\VID_0B05&PID_1B5F`（自述 `Airoha Headset Gaming`，只有两列 HID、**没有音频节点**），与 dongle `1AFA` 并存；它不在 `KnownProductIds`，扫描到但不认领。插线状态下 dongle 照常应答（44% → 46%，无熔断），所以"2.4G"这条推断在插线时也成立。

## 6. 迈从 G87 V3 键盘（`3837:1015`）

- `FF80` 通道、64 字节 `0x4D` 帧（flags `0x03`、`0x0900` 设备信息查询），电量从设备信息里取；协议名 `mchose-0x4d`。
- 只对 `0x1015` 这一型号开（`MchoseG87V3Codec` + 目录里的 `mchose-catalog.json`），不从 0x4D 协议族外推别的键盘。品牌记录见 `hardware/brands/mchose.md`。

## 7. 主窗口记住尺寸与所在屏

- 存 `WindowWidth` / `WindowHeight` / `WindowScreen`（显示器设备路径）；下次启动按屏幕还原，屏幕不在了就回落主屏。
- **DPI 必须问目标屏幕**（`MonitorCatalog.DpiScaleOf`），不能问窗口：还原逻辑在构造函数里跑，那时窗口还在主屏上；问窗口会每次启动缩水 1/scale，缩完的尺寸又被写回设置，于是越开越小。这条是本机踩过的坑，改动时别退回去。

## 8. 设备图标可换成自定义图片

- `Services/DeviceIconStore.cs`（166 行）：图片存 `data/icons/`，导入时复制进来、换名去冲突；启动时 `PruneOrphans` 清掉没人引用的文件（删除失败就留到下次）。
- 一套文件三处用：设备列表（WPF `ImageSource`）、任务栏贴片与小组件（GDI 绘制），因此同时提供 `Bitmap` 与 `Drawing` 两种取法。

## 9. 产品图下载失败保留原因与种类

- 原来两个源都失败一律返回「两个源都不可用」，把「123/R2 返回的不是图片」这类可诊断信息丢掉，`N4_HTML即使200也拒绝` 因此长期红。
- 现在按源顺序拼接各源原因，并新增 `DeviceImageFailureKind`（`None/InvalidPath/InsecureSource/NotConfigured/Http/InsecureRedirect/TooLarge/NotImage/Timeout/Cancelled/Network/Other`）；判断分支看种类、不再匹配中文串；`http://` 源从「地址非法」里单列成 `InsecureSource`。单源路径文案不变。

## 10. 零散改动

- **启动时检查更新默认关**（`AppSettings.CheckUpdatesOnStartup = false`）：本地自用版不跟作者发版走。这条链路本身也坏——Velopack 的 `GiteaSource` 打 Gitee 的 `/api/v1`，Gitee 官方是 `/api/v5`（实测前者 401、后者 200），GitHub 匿名限流会 403，于是每次启动白等 8 秒再记失败。关于页的手动「检查更新」按钮保留。
- **`asusrog:` → `asus:` 迁移**：上游 PR #75 把插件改名成 `Asus`，设备 Id 前缀随之变了；不迁移的话插件开关、屏蔽、忽略、自定义设置全部失效。启动时一次性迁移（`AppSettings.MigrateRenamedPlugins`），历史库里的旧键同样迁。
- **设置页搜索**：输入防抖 150 毫秒、命中行加高亮。
- **文档**：`docs/hardware/keychron.md` 记的是负结果（Keychron Ultra-Link 8K `3434:D028` 固件没有电量命令），免得下次重做一遍。

## 11. 版本与安装包

- 当前版本 **1.4.2**（`VigilWatt.App.csproj` 的 `<Version>`）。安装包里 `ProductVersion` 带源提交号，便于对账。
- 包用 Velopack 出：`VigilWattApp-win-Setup.exe`（当前用户安装、无 UAC）、`VigilWattApp-win-Portable.zip`（解压即用，不写注册表）、`*-full.nupkg` / `*-delta.nupkg`（增量，`1.4.1 → 1.4.2` 只 patch 几个文件）。
- `packId` 与官方版相同是**有意的**（这样老版本能平滑升级、数据位置不变），代价是两者不能共存。
- 具体哈希、体积和本次更新说明在对应 Release 页面上，不写进仓库（`AGENTS.md` §3）。

## 12. 自己构建

- 需要 .NET 8 SDK。构建：`dotnet build VigilWatt.sln -c Debug`；测试：`dotnet test src/tests/VigilWatt.Core.Tests --no-build`（本机全量 ≈2058 例）。
- 打包走 `scripts/build-installer.ps1`（publish → `vpk pack`），或手动 `dotnet publish -c Release -p:Platform=x64` + `vpk pack --packId VigilWattApp --mainExe VigilWatt.App.exe --runtime win-x64`。`vpk` 默认在 `%USERPROFILE%\.dotnet\tools`。
- 文档门禁：`python scripts/gen-doc-index.py`、`check-doc-links.py`、`check-doc-health.py`（改完文档三个都跑一遍）。
- 打包前先退掉正在运行的应用，否则 `VigilWatt.Core.dll` 被占用会报 `MSB3027/MSB3021`。

## 13. 已知限制

- 真机只覆盖：华硕 ROG DELTA II（2.4G，`0B05:1AFA`）、迈从 G87 V3（`3837:1015`）、雷柏 VT3 MAX，以及原本就在支持矩阵里的那些设备。别的机型没测，不要当成结论。
- 没验证蓝牙/有线形态下的电量读取；USB-C 只验证了"是独立设备、不影响 dongle"。
- 音频切换依赖 Windows 的 `IPolicyConfigVista`（本机 Win11 build 26300 可用），别的系统版本没测。
- Gitee 回退更新源在本仓库配置下恒失败（见 §10），即使打开检查更新也只有 GitHub 那条可能生效。
- 上游 `README.md` 与 `DeviceDisplayDeduplicator` 在 `origin/dev` 上的写法没跟进到这一支，本分支保持它们原样，不擅自改。

## 14. 截图

安装版 1.4.2（`ProductVersion 1.4.2+663ca9f`）本机实拍，Win11 2560×1440 / 150% 缩放：

<p align="center">
  <img src="../../assets/screenshot-fork-devices.png" width="49%" alt="设备列表：自定义图片图标、2.4G 徽标、离线占位">
  <img src="../../assets/screenshot-fork-audio.png" width="49%" alt="设置页：启动时检查更新、设备接入时自动切换输出">
</p>

- 左：设备列表。三项设备的图标都是自定义图片（§8），徽标 2.4G 来自 §5 的推断与雷柏/迈从插件自身上报；华硕那台当时没开机，所以显示「离线」。
- 右：设置页。「启动时检查更新」默认关（§10），下面是 §3 的自动切换四项：要检测的设备、接上时切到、断开时切到。
