<p align="center"><img src="echotap.png" alt="EchoTap" width="86"></p>

# EchoTap · 轻点录音

用鼠标侧键录一段话，自动贴进 ChatGPT 或 Codex 桌面端。你可以检查附件，再决定何时发送。

**[下载 Windows 64 位便携版](https://github.com/l61775193-cloud/EchoTap/releases/latest)**　·　[反馈问题](https://github.com/l61775193-cloud/EchoTap/issues)

## 第一次使用

1. 完整解压 ZIP 到可写目录，保留 `_internal` 文件夹。退出正在运行的 VoiceDrop，双击 `EchoTap.exe`。
2. 点进聊天输入框，按一次**鼠标侧键 2**。悬浮球变红，开始计时。
3. 说完再按一次。检查录音附件，确认后自行发送。

| 操作 | 效果 |
| --- | --- |
| 按住 Shift 再按录音侧键 | 临时使用侧键原有功能 |
| 单击悬浮球 | 展开面板，调整快捷键和自动贴入 |
| 拖动悬浮球 | 移动位置 |
| 右键悬浮球 | 打开录音目录、切换模式或退出 |

侧键 1 默认留给浏览器或聊天应用返回。没有侧键时，在面板选「键盘热键」，默认是 F9。

## 录音与隐私

- 默认使用本地音频模式。录音保存在应用旁的 `recordings`，默认保留最近 20 条。系统能找到 FFmpeg 时保存为 MP3，否则使用 WAV。
- 默认开启复制和自动贴入。EchoTap 只对 ChatGPT 和 Codex 桌面进程尝试按 Ctrl+V，**不会按回车**。将附件贴进第三方应用时，对方可能立即上传文件。敏感录音请先在面板关闭自动贴入。
- 程序检查窗口、焦点和剪贴板，无法识别同一窗口里的不同会话。录音中请留在原对话。跳过粘贴时可以手动拖入卡片。网页端及其他软件请手动操作。
- 悬浮球通过 Windows 分层窗口显示半透明边缘。应用图标包含 16 到 256 像素的多个尺寸。

## 从源码运行

Windows 10/11 x64，建议使用带 Tk 的 Python 3.13。

```powershell
py -3.13 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe app.py
```

用 `./build_exe.ps1` 运行测试并打包，输出在 `dist/EchoTap`。发布包只含音频模式。源码可另装 `requirements-stt.txt`，将 SenseVoice 的 `model.int8.onnx` 和 `tokens.txt` 放进 `models/sensevoice-onnx`，将 `silero_vad.onnx` 放进 `models`。可选的 AI 润色默认关闭。

## 项目来源

EchoTap 由 [l61775193-cloud](https://github.com/l61775193-cloud) 维护，基于 [VoiceDrop v1.0.0](https://github.com/weny7169-art/VoiceDrop/tree/v1.0.0) 开发。沿用 [MIT 许可证](LICENSE) 并保留原作者版权声明。EchoTap 增加了独立的声波图标、逐像素透明悬浮球、侧键临时放行和自动贴入保护。
