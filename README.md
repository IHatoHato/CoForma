# CoForma

CoForma 是一个面向建筑遗产修复的混合现实协作原型，基于 Unity 和 Meta Quest，连接现场与远程参与者，辅助查看建筑模型、交流和记录修复信息。

## 功能

- 现场与远程角色协作，使用房间连接和共享微缩模型。
- 查看现场视频、标记点位，并记录文字、照片和语音。
- 点位语音支持离线转写；录音和记录保存在设备本地。详见 [语音说明](Tools/Voice/README.md)。
- 支持现场复原和远程查看场景。视频连接及安装说明见 [Quest 视频指南](Tools/QuestVideo.md)。

## 安装

在 [Releases](https://github.com/IHatoHato/CoForma/releases) 下载最新 APK，通过 Android Debug Bridge（ADB）或兼容的侧载工具安装到 Meta Quest 设备。启用设备开发者模式并授权 USB 调试后，也可以在 Windows PowerShell 中运行：

```powershell
.\Tools\Install-CoFormaQuest.ps1 -Apk .\v1.01.apk
```

协作房间使用 Unity Relay，需要网络连接；离线语音转写不需要联网。现场视频可能需要摄像头权限，语音录制需要麦克风权限。

## 开发

1. 安装 Unity **6000.6.8f1**，并安装 Android Build Support、SDK、NDK 和 OpenJDK。
2. 安装 Git LFS，再克隆仓库，以获取语音模型及项目依赖中的大文件：

   ```bash
   git lfs install
   git clone https://github.com/IHatoHato/CoForma.git
   ```

3. 使用 Unity Hub 打开项目根目录，等待 Package Manager 导入依赖。项目使用 Meta XR SDK、OpenXR、Unity Netcode、Unity Relay 和 WebRTC 等组件。
4. 打开 `Assets/CoForma/MRUI/Scenes/BackTraceMR.unity`。Android 构建使用 Unity 的 Build Profiles；真机功能需要在兼容 Quest 设备上验证。

`Tools/Voice/README.md` 包含点位语音操作、测试与原生插件重编译说明。`Tools/QuestVideo.md` 包含视频设置和可选 TURN 配置说明。

## 项目结构

- `Assets/CoForma/`：应用脚本、场景、界面与模型。
- `Assets/Plugins/`、`Assets/StreamingAssets/`：运行时插件和语音模型。
- `Packages/`：Unity 包依赖及本地包。
- `ProjectSettings/`：Unity 项目设置。
- `Tools/`：安装、视频与语音工具和说明。

本项目依赖的第三方组件及模型遵循各自的许可条款。
