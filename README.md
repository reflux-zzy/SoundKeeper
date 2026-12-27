# SoundKeeper Timer

让 Windows 上的蓝牙音箱晚一点休眠，同时保留自动关机。自动跟随系统默认播放设备，也可手动固定一个输出，设置希望它在安静多久后休眠，其他输出和麦克风不受影响。

A Windows tray companion for a **single selected playback device**. It delays speaker sleep, then releases the audio stream so the speaker can still power itself off.

## 使用

1. 在 Windows 10/11 x64（.NET Framework 4.8）上，从此目录运行 `powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\BuildTimer.ps1`。首次构建从 NuGet 获取两个校验过 SHA-256 的 NAudio 2.2.1 包，无需 Visual Studio。
2. 启动 `Bin\SoundKeeperTimer.exe`，右击通知区图标，默认跟随 Windows 多媒体输出（约每秒检测一次），也可以点击设备名称固定输出。旧版配置首次升级时改为自动跟随，时间设置保留。不要同时运行原版 SoundKeeper。
3. 将「设备自带休眠时间」设为实测值，再选择目标时间（30、45、60、90 分钟）。默认按 20 分钟原生休眠、45 分钟目标计算。设置保存在程序旁的 timer.ini。固定模式下设备断开会等待重新连接。自动模式随系统切换并重新计时，不跟踪单独应用的音频路由。
4. 选择「关闭保活」或退出即可恢复原有行为。勾选「开机自启」后在当前用户登录时启动，取消勾选即可移除。默认关闭。

## 计时原理和限制

默认在检测到最后一次播放后维持微弱信号 25 分钟，再让音箱自行倒计时约 20 分钟。启动、重新连接或更改设置也会重新计时。目标不大于设备自带时间时不保活。没有硬件关机指令，无法让本来不会自动休眠的音箱关机。

每 200 毫秒读取所选输出的峰值，超过 0.0002 就重新计时。无需录音。短促或极轻的声音可能漏检，其他程序的提示音也可能重新计时。部分设备会过滤微弱信号，建议先验证能否超过原生休眠时间。实际休眠时间受设备、休眠唤醒和其他音源影响。

## 开发

独立控制器移植了 [vrubleg/SoundKeeper](https://github.com/vrubleg/soundkeeper) 的 Fluctuate 交替脉冲算法，使用 [NAudio](https://github.com/naudio/NAudio) 直接选择 WASAPI 端点。无需运行上游 EXE。原有 C++ 项目及 [原版说明](ReadMe.txt) 保留。两项目均使用 MIT 许可证，见 [License.md](License.md)。

运行 `(Start-Process .\Bin\SoundKeeperTimer.exe -ArgumentList --test -Wait -PassThru).ExitCode` 检查计时边界、信号和设备枚举。0 表示通过，不代表音箱固件已接受保活信号。
