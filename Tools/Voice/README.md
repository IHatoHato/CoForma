# Quest 3S 点位语音

运行时无需联网。随项目分发的插件支持 Android ARM64（Quest 3S）及 Windows x64 编辑器。首次转写从 APK 解出模型到应用缓存，约占 148 MB。模型按需加载，串行推理，每条处理完释放。

长按点位或点位详情中的麦克风开始录音。绿色光圈和实时波形出现后说话，松开保存，B 键取消，单条上限 60 秒。若首次授权打断手势，请重新长按。短按点位打开详情，短按麦克风查看按时间倒序排列的录音列表，点击 Play 回听对应原声，长按 Hold to record 新增录音。转写按原语言输出，古建词汇用于提示识别器。

音频、文字和照片仅在本机保存，目录为 Application.persistentDataPath/RemoteFollowVoice。每条新录音以点位 ID 和 UTC 时间戳命名，PCM 文件开头是小端 int32 采样率、通道数和帧数，后接交错 float32 音频。同名 txt 保存离线转写，旧版无时间戳的录音仍可回听。手动编辑的文字和照片分别保存为 .note 和 .jpg。

A 键创建会话内的 Point F 模型示例。指向该点反复按 A，在 Point E 照片示例和 Point F 之间切换。两个示例使用独立的记录 ID。开发者工具中的 View Viewpoint 可切换照片呈现方式，选择会保存在本机。

- 窗口式（默认）会在微缩图标出点位。使用底部拖动条移动照片窗口，或与展开的微缩图、实时画面合并。
- 沉浸式会在打开时将照片固定在正前方 2.4 米处。转头或侧移可查看照片的不同区域。按右手 B 键退出，桌面模拟按 X 键。

## 验证

在 Unity 编辑器运行 CoForma → Checks → Point voice。测试包含 Android 插件导入、预览点屏蔽、短按、长按、取消及 PCM 写入和替换。设置 COFORMA_TEST_PCM 为一段 16 kHz 单声道小端 float32 裸音频的路径后启动编辑器，可额外检查 Windows 插件推理。命令行入口为 CoForma.MRUI.Editor.PointVoiceChecks.Run。

真机检查需在现场、远程模型、Follow 和现场复原点分别测试录音、取消、再次录制和回放。断网后首次识别仍应可用。保存后立即切换角色时，转写完成应更新原点位。

## 重新编译插件

已提交的二进制可直接使用。重新编译时先关闭 Unity，避免编辑器锁定 DLL。在项目根目录将以下两个压缩包解压到 Temp，保留其顶层目录，然后运行 Tools/Voice/build.ps1。可传入 -AndroidPlayer 指定 Unity AndroidPlayer 安装目录，使用其中的 NDK 和 CMake 3.22.1。

- [whisper.cpp v1.7.6](https://codeload.github.com/ggml-org/whisper.cpp/zip/refs/tags/v1.7.6) SHA256 8c579f4468fc23ddd64092ca9d8f3933d831a358ae9b7fcc09b43d9496a020c5
- [LLVM-MinGW UCRT](https://github.com/mstorsjo/llvm-mingw/releases/download/20250613/llvm-mingw-20250613-ucrt-x86_64.zip) SHA256 45145c035d9246e1de16f1873aa9afa863d93909f4a8f363e2eb38a04031d3c3
- [多语言 Whisper Base](https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin) SHA256 60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe。模型及许可证位于 Assets/StreamingAssets。更换模型时同步修改文件名、缓存键及长度检查。

