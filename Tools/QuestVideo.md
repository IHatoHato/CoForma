# Quest 现场视频

在 Unity 的 Android Build Profiles 中选择 Build，生成一次 APK。两台头显可以同时连接，也可以依次插线。把下面的文件名换成刚生成的 APK，在项目根目录的 PowerShell 中运行。

```powershell
.\Tools\Install-CoFormaQuest.ps1 -Apk .\CoForma.apk
```

脚本会处理已授权的 Quest 3 和 3S。只装指定头显时加上 `-Serial 设备序列号`。出现 Verified 表示头显里的 APK 与电脑上的文件校验值一致。只插了一台时，换线后对另一台运行同一条命令。安装后从头显内打开应用。

## 在头显内切换

进房后，现场端点击共享按钮下方的模式按钮即可切换。选择「仅房间中继」可跳过 WebRTC，画面使用房间已有连接，目标 640×480、最多 10 帧每秒。选择「自动切换高清」会先发送房间预览，远端显示 WebRTC 视频后停止预览。Relay 标记代表房间预览，Live 代表 WebRTC。两种方式都只采集现场摄像头。

## 局域网画质设置

两台头显连接同一个 Wi-Fi 后，仍需联网使用 Unity Relay 建房。现场端保持「自动切换高清」，首次点击「共享现场视角」并授权摄像头后，打开「画质设置」。灰色的预设表示相机没有报告对应分辨率。点击预设或逐项点击分辨率、帧率、码率，再选「应用画质」。当前选择保留到本次应用退出。

| 预设 | 输出分辨率 | 帧率上限 | 首帧确认后的码率上限 |
|---|---|---|---|
| 标准 | 1280×960 | 30 FPS | 10 Mbps |
| 高清 | 1280×1280 | 30 FPS | 12 Mbps |
| 流畅 | 1280×960 | 60 FPS | 16 Mbps |
| 超清方形 | 1728×1728 | 30 FPS | 20 Mbps |
| 超清横屏（支持时默认） | 1728×972 | 60 FPS | 20 Mbps |

超清横屏从 1728×1728 的原始画面上下各裁掉 378 像素，保留完整宽度。点「输出分辨率」还可以选 1728×1296（4:3）或 1600×900（16:9）。横屏可切到 30 FPS。上限不代表实际帧率，采集、编码和解码分别以两端面板为准。

查看建筑纹理时，打开远程端的独立大窗，对比同一距离的静止细节。小窗会居中裁剪。现场端面板显示采集与编码数据，远程端面板显示解码数据。RTT 表示网络往返时间。切换摄像头规格时视频会短暂重启，房间保持连接。若设备不支持超清，优先选择高清。若采集或首帧超时，会尝试回到标准档。

## 可选的高清 TURN 中继

没有 TURN 账户也可使用房间预览。若有 TURN 服务，在电脑项目目录之外准备 UTF-8 文件 SiteTurn.json，仅填入服务商生成的短期访问凭据。不要写入管理令牌、永久密钥或将凭据提交到版本库。

```json
{
  "urls": ["turn:turn.example.org:3478?transport=udp", "turns:turn.example.org:443?transport=tcp"],
  "username": "temporary-username",
  "credential": "temporary-password"
}
```

将示例域名和端口替换为服务商给出的地址。在配置文件所在目录通过 Android SDK 的 adb 将文件分别推送到两台已运行过本应用的头显。下方命令适用于一次只连接一台的情况。

```powershell
adb push .\SiteTurn.json /sdcard/Android/data/com.UnityTechnologies.com.unity.template.urpblank/files/SiteTurn.json
```

停止共享后用自动模式重新共享即可加载，凭据更新无需重打包。日志中的 TURN configuration loaded 只表示配置已读取，Local candidate relay 表示已取得中继地址。要确认视频已连通，检查 WebRTC Connected 和远端画面。使用第三方 TURN 可能产生流量费用。
