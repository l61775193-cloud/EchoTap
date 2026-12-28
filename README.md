<p align="center"><img alt="EchoTap" src="echotap.png" width="88"></p>

# EchoTap 2.0 · 轻点录音

用鼠标侧键录音，结束时把录音文件贴进 ChatGPT 或 Codex 桌面端。检查附件后，由你决定是否发送。

**[下载 Windows x64 便携版](https://github.com/l61775193-cloud/EchoTap/releases/latest)** · [反馈问题](https://github.com/l61775193-cloud/EchoTap/issues)

## 开始使用

1. 将 ZIP 完整解压到有写入权限的目录。退出旧版 EchoTap 或 VoiceDrop。
2. 双击 `EchoTap.exe`，屏幕右下角会出现紫色声波悬浮球。
3. 点进聊天输入框。按鼠标侧键 2 开始说话，球变红并显示时间。再按一次结束。
4. 检查聊天框里的附件。没有自动贴入时，单击悬浮球，从最近录音中拖入文件。

| 操作 | 用途 |
| --- | --- |
| 单击悬浮球 | 录音、试听、复制、查看最近 20 条录音 |
| 右键悬浮球 | 选择麦克风、录音键、格式、粘贴与保留设置，或退出 |
| 拖动悬浮球 | 调整位置 |
| Shift + 录音侧键 | 临时使用该键原来的功能 |
| 键盘录音 | 从右键菜单选择 F6 到 F12 中的可用按键 |

## 数据与限制

- 默认收音设备为 Windows 默认麦克风。程序使用 WinMM 采集 44.1 kHz 单声道 PCM。单段最长 30 分钟，低于 0.2 秒的片段不保存。
- 录音位于程序旁的 `recordings`。默认仅保留最新 20 条符合 2.0 命名规则的录音，可在右键菜单关闭此限制。1.0 的历史录音不参与新版清理。
- 系统 PATH 中有 FFmpeg 时优先保存为 MP3，否则保存 WAV。仅在停止录音后调用本机编码器。程序不附带 FFmpeg。
- 自动贴入仅适用于 ChatGPT 和 Codex 桌面进程。程序核对前台窗口、原生焦点和剪贴板，尝试按一次 Ctrl+V。无法辨别同一窗口内的不同会话，请先点进目标输入框并留在原对话。
- EchoTap 不会按回车。第三方应用可能在粘贴时上传附件。敏感内容可提前关闭自动贴入和自动复制。
- 本版专注录音，不含本地转写、AI 润色或长静音压缩。设备、按键和粘贴偏好保存在 `preferences.xml`，与 1.0 的配置独立。

## 升级和构建

升级前先退出旧版并备份文件。保留旧版目录可供回退。新旧版本共用同一录音目录时，新版面板可以显示旧版 MP3 和 WAV 文件。不要同时运行两个版本。

适用 Windows 10/11 x64，使用 .NET Framework 4.8 和 WPF。无需 Python。源码目录中运行以下 PowerShell 命令即可测试并生成 `bin\EchoTap.exe`。

```powershell
.\build.ps1 -Test
```

自动测试使用合成音频，测试文件写入独立临时目录。测试不打开麦克风。

## 版本与来源

[EchoTap 1.0](https://github.com/l61775193-cloud/EchoTap/tree/v1.0.0) 基于 [VoiceDrop](https://github.com/weny7169-art/VoiceDrop) 开发，原版权和 MIT 许可保留在该版本及 Git 历史中。

2.0 使用 C#、WPF 和 WinMM 重新实现程序，沿用 EchoTap 的声波图标、操作方式和旧版的单实例互斥名称。[MIT 许可证](LICENSE)。
