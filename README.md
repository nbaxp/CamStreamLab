# CamStreamLab · 摄像头低延迟直播

把本机摄像头（或默认的模拟时间码画面）推成一路低延迟直播流，同一个窗口里用内嵌浏览器按四行两列并排对比四套服务端、八种播放效果：

| 位置 | 服务端 / 播放方式 | 特点 |
|---|---|---|
| 第 1 行左 | mediamtx · WebRTC（WHEP，UDP） | 无分片，延迟最低 |
| 第 1 行右 | mediamtx · LL-HLS（200 ms 分片） | 走 HTTP，兼容性最好 |
| 第 2 行左 | SRS 8 · WebRTC（WHEP，UDP） | 同一路画面、各自编码，对比服务端实现差异 |
| 第 2 行右 | SRS 8 · HTTP-FLV（mpegts.js） | 走 HTTP，亚秒级延迟 |
| 第 3 行左 | ZLMediaKit · WebRTC（WHEP，UDP） | 同一路画面、各自编码，对比第三套服务端 |
| 第 3 行右 | ZLMediaKit · HTTP-FLV（mpegts.js） | 走 HTTP，亚秒级延迟 |
| 第 4 行左 | go2rtc · WebRTC（WHEP，UDP） | 同一路画面、各自编码，对比第四套服务端 |
| 第 4 行右 | go2rtc · HTTP-FLV（mpegts.js） | 走 HTTP，亚秒级延迟 |

ffmpeg 只采集一次，四路各自编码后分别推给 mediamtx、SRS 8、ZLMediaKit 与 go2rtc，八格来自同一路画面（带毫秒时间码的模拟画面或真实摄像头）：手在镜头前快速横挥，可以横向比较四套服务端与不同协议的延迟差。

自包含发布：不用装 .NET、不用装 ffmpeg、不用装媒体服务器（mediamtx、SRS 8、ZLMediaKit 与 go2rtc 已内置）。

## 怎么用

1. 双击 `CamStreamLab.exe`
2. 下拉框默认选中「模拟：毫秒时间码测试画面」（没有摄像头也能直接跑）；有摄像头时可改选真实设备 → 点「开始推流」
3. 窗口中间八格自动出画面；底部状态栏显示分辨率、输出 fps、运行时长、本机地址
4. 想在手机或别的电脑上看：点「复制地址」发给对方，对方浏览器打开复制到的地址；
   本机想用浏览器看就点「浏览器打开」
5. 点「停止」结束推流；关窗口会把 ffmpeg、mediamtx、SRS、ZLMediaKit 与 go2rtc 一起收掉，不留后台进程
6. 命令行加 `--auto` 可跳过选择、直接用默认的模拟画面启动（调试用）

## 页面

只有一个页面，四行两列：

```
http://<ip>:<动态端口>/  第 1 行 mediamtx（WebRTC / LL-HLS 200 ms）
                     第 2 行 SRS 8（WebRTC / HTTP-FLV）
                     第 3 行 ZLMediaKit（WebRTC / HTTP-FLV）
                     第 4 行 go2rtc（WebRTC / HTTP-FLV）
```

页面底部实时显示 `hls.latency`、HLS 帧率、SRS-FLV / ZLM-FLV / G2-FLV 帧率、dropped。推流还没起来时会显示「等待推流…」，起来后自己连上，不用手动刷新。

## 对比延迟

注意 `hls.latency` 只是播放器侧缓冲量，不等于「摄像头到屏幕」的端到端时间。

v1.4.0 历史实测（1280×720@30 合成源，90 帧样本）：

| 方案 | 端到端中位延迟 |
|---|---|
| LL-HLS（200 ms 分片） | 287 ms |
| 普通 HLS（1 s 分片，mpegts） | 3014 ms |

口径为 ffmpeg 送进编码器 → 浏览器上屏，不含摄像头采集段。v1.5.0 起接入 SRS 8、v1.6.0 起接入 ZLMediaKit、v1.7.0 起接入 go2rtc，尚未对 WebRTC / HTTP-FLV 做同口径实测，可用页面底部帧率与肉眼对比作初步判断。模拟画面本身带毫秒时间码，可直接读出各格延迟差。

## 构建与发布

```bash
dotnet build                                             # 本地编译
dotnet publish -r win-x64 --self-contained true -c Release   # 自包含发布（含 .NET 运行时与 vendor\）
```

须先按「源码与版本库」把五个组件的二进制放进 `vendor\`，发布目录会连同 `vendor\` 一起复制；拷走整个发布目录即可在没装 .NET 的 Windows 上运行。

## 技术链路

```
摄像头 / 模拟源 → ffmpeg（dshow 直采或 lavfi testsrc2 + drawtext 毫秒时间码 + libx264 ultrafast/zerolatency + CFR 30）
       ├─ libx264 → RTMP 127.0.0.1:1935/live/test → mediamtx（LL-HLS 200 ms 分片 + WebRTC）
       ├─ libx264 → RTMP 127.0.0.1:1936/live/test → SRS 8（WebRTC + HTTP-FLV）
       ├─ libx264 → RTMP 127.0.0.1:1937/live/test → ZLMediaKit（WebRTC + HTTP-FLV）
       └─ libx264 → RTMP 127.0.0.1:1938/test      → go2rtc（WebRTC + HTTP-FLV）
       → 页面（内嵌 WebView2 或外部浏览器）
```

采集只开一次：摄像头被 ffmpeg 独占，所以页面里不再用 `getUserMedia` 开摄像头（会报 NotReadableError）。dshow 常输出 MJPEG，四路输出需各自编码为 H.264（`-c:v copy` 无法把 MJPEG 封装进 FLV/RTMP，`tee` 输出的 AVC sequence header 又会被 SRS 拒绝）。模拟源用 `lavfi` 产生 1280×720@30 测试图并叠加上 `%{pts\:hms}` 毫秒时间码，经 `split=4` 分给四路编码器。

## ffmpeg 参数

`appsettings.json` 的 `ffmpegOutput` 是编码参数数组，改完重启程序生效；采集输入段（模拟源 `testsrc2` + 毫秒时间码、摄像头 `dshow`）和 RTMP 推流目标固定写在代码里，目标端口仍来自 `vendor/` 配置。

数组可含占位符 `{gop}`（关键帧间隔，默认 SRS 一路 10、其余 30）。程序按四路目标循环展开，逐项传给 ffmpeg，可直接增删任意编码参数。

## 端口

下表是 `vendor/` 下各配置文件里的默认值，也是唯一端口来源：程序启动时直接解析这些配置，自动生成推流目标和页面播放地址，改端口只需改对应配置文件；端口被占用时由服务自身绑定失败并报错。

| 端口 | 用途 |
|---|---|
| 8888 | mediamtx LL-HLS；自带播放页 `http://<ip>:8888/live/test` 仍可用 |
| 8889 | mediamtx WebRTC（WHEP，UDP ICE 8189） |
| 1935 | mediamtx RTMP 推流 |
| 1936 | SRS 8 RTMP 推流 |
| 8080 | SRS 8 HTTP-FLV（`http://<ip>:8080/live/test.flv`） |
| 1985 | SRS 8 HTTP API / WebRTC WHEP（`http://<ip>:1985/rtc/v1/whep/?app=live&stream=test`） |
| 8000 | SRS 8 WebRTC UDP ICE（candidate 为本机局域网 IP） |
| 1937 | ZLMediaKit RTMP 推流 |
| 8081 | ZLMediaKit HTTP-FLV（`http://<ip>:8081/live/test.live.flv`）与 WebRTC WHEP（`http://<ip>:8081/index/api/whep?app=live&stream=test`） |
| 8001 | ZLMediaKit WebRTC UDP / TCP（externIP 为本机局域网 IP） |
| 1938 | go2rtc RTMP 推流（`/test`） |
| 1984 | go2rtc HTTP API / WebRTC WHEP（`/api/webrtc?src=test`）/ HTTP-FLV（`/api/stream.flv?src=test`），`origin: "*"` 允许 8890 跨域 |
| 8555 | go2rtc WebRTC TCP / UDP |
| 动态 | 程序自带的网页服务，启动时由系统分配空闲端口（页面已内嵌进 exe，无外部网页文件），地址见状态栏或「复制地址」 |
| 9223 | 内嵌浏览器的本地调试端口（只监听 127.0.0.1） |

## 注意事项

- 端口 8888 / 8889 / 1935 / 1936 / 1937 / 1938 / 8080 / 8081 / 1984 / 1985 / 8555，以及 UDP 8000 / 8001 / 8555 必须空闲；提示被占用时先把别的 mediamtx / SRS / ZLMediaKit / go2rtc 服务关掉。UDP 8000 同时是 SRS WebRTC 的 ICE 端口和 mediamtx RTSP 的 RTP 端口，用 RTSP 客户端播放 mediamtx 的流时会与 SRS 冲突。
- SRS 8 官方仍标注为开发态（v8.0-d4 / 8.0.82），适合本地对比实验，不建议直接用于生产。
- ZLMediaKit 官方不提供 GitHub Release，Windows x64 使用社区构建 `AvenSun/ZLMediaKit`；Linux x64 / ARM64 可用官方 CI 产物或 Docker 镜像 `zlmediakit/zlmediakit:master`。本项目本体为 Windows x64 桌面程序，跨平台覆盖指 ZLMediaKit 服务端本身。
- 内嵌浏览器需要系统里有 WebView2 Runtime。Win10/11 一般随 Edge 自带，当前版本号会显示在底部状态栏（例如 `WebView2 159.0.4402.78`）。
  - 完全没有 Runtime，或被系统策略禁用：窗口中间直接提示「内嵌浏览器起不来」并给出下载地址，此时点「浏览器打开」用外部浏览器照样能看。
  - 版本能起但太旧：页面里会标出来——某格横幅显示「浏览器不支持 WebRTC」或「浏览器不支持 MSE」，看到这两个就说明内嵌浏览器太老，更新 Runtime 即可（外部浏览器一般不受影响）。
- 第一次运行时 Windows 防火墙可能弹窗，需要允许，否则手机连不上。
- 手机必须和电脑在同一个局域网。
- 摄像头暗光下帧率会被自动曝光拖低，这是硬件行为；流仍是 30 fps，只是画面有点卡，对准亮处或换支持 30 fps 的摄像头即可跑满。
- 摄像头是独占的：ffmpeg 打开期间，别的程序（包括网页 `getUserMedia`）打不开同一个摄像头。

## 目录说明

```
CamStreamLab.exe      主程序（网页与 hls.js / mpegts.js 都内嵌，无外部网页文件）
vendor\ffmpeg.exe     采集 + 编码（dshow 直采，摄像头只由它打开）
vendor\mediamtx\      mediamtx 流媒体服务器 + 配置（LL-HLS 200 ms 分片）
vendor\srs\           SRS 8 流媒体服务器 + 配置（WebRTC + HTTP-FLV）
vendor\zlm\           ZLMediaKit 流媒体服务器 + 配置（WebRTC + HTTP-FLV）
vendor\go2rtc\        go2rtc 流媒体服务器 + 配置（WebRTC + HTTP-FLV）
web\                  页面源码：compare.html、hls.min.js、mpegts.min.js（编译时内嵌进 exe）
tools\shot_window.ps1 截图脚本，输出到 tmp\（已忽略，不进库）
```

## 源码与版本库

- `.gitignore` 忽略：`bin/` `obj/` `publish/` `*.zip` `*.user` `*.suo` `.vs/` `*.log` `*.tmp`、`tmp/` `_tmp/`，
  以及 `vendor\` 下除 `.gitkeep`、`mediamtx.yml`、`srs.conf`、`zlm\config.ini`、`go2rtc\go2rtc.yaml` 之外的所有文件
  （ffmpeg.exe 96 MB、mediamtx.exe 56 MB、srs.exe 20 MB、ZLMediaKit 约 20 MB、go2rtc 约 21 MB 不进库）。
- `.gitattributes`：源码与文档统一 CRLF、js/yml 存 LF、exe/dll/png/zip 标 binary，`hls.min.js` 与 `mpegts.min.js` 标 `-diff` 且视为第三方库，`*.cs` 用 csharp diff。
- 换机器 clone 之后，按 `vendor\.gitkeep` 里写的地址把五个组件放回原位置：
  - `vendor\ffmpeg.exe`：ffmpeg 8.1-essentials_build（gyan.dev）
  - `vendor\mediamtx\mediamtx.exe`：mediamtx 1.23.0（GitHub release）
  - `vendor\srs\srs.exe`：SRS 8.0 dev4（v8.0-d4，Windows x64 zip）
  - `vendor\zlm\MediaServer.exe` 及同目录 DLL：ZLMediaKit 2026-06-06（AvenSun/ZLMediaKit Windows x64 7z）
  - `vendor\go2rtc\go2rtc_windows_amd64.exe`：go2rtc 1.11.0（AlexxIT/go2rtc Windows x64 zip）
  - `mediamtx.yml`、`srs.conf`、`zlm\config.ini` 和 `go2rtc\go2rtc.yaml` 是配置、已在库里，不要用发行包里的同名文件覆盖。
- 缺任一二进制时，程序启动会在状态栏写明缺哪个，并禁用「开始推流」。
- 想改用 Git LFS 管这些大文件：删掉 `.gitignore` 里那组 vendor 规则，再放开 `.gitignore` 与 `.gitattributes` 末尾注释掉的 LFS 规则。

## 版本记录

### v1.7.0

- 摄像头下拉框新增「模拟：毫秒时间码测试画面」并默认选中：无摄像头电脑也能直接运行，模拟画面叠 `%{pts\:hms}` 时间码便于横向读延迟。
- 接入 go2rtc 1.11.0（独立进程 `go2rtc_windows_amd64.exe`）做第四套服务端；ffmpeg 单进程采集、四路独立编码推 RTMP，页面改为四行两列、八格对照。
- 新增端口 1938 / 1984 / 8555；`vendor\go2rtc\go2rtc.yaml` 声明 `test` 流、开启 `origin: "*"` 允许 8890 页面跨域拉 WHEP 与 HTTP-FLV；底部增加 G2-FLV 帧率统计。

### v1.6.0

- 接入 ZLMediaKit（独立进程 `MediaServer.exe`，Windows x64 社区构建）做第三套服务端：ffmpeg 单进程采集、三路独立编码推 RTMP，三套服务端共享同一摄像头。
- 页面改为三行两列：上排 mediamtx WebRTC / LL-HLS，中排 SRS 8 WebRTC / HTTP-FLV，下排 ZLMediaKit WebRTC / HTTP-FLV。
- 新增端口 1937 / 8081 / 8001，`vendor\zlm\config.ini` 关闭未用服务并避开既有端口；底部增加 ZLM-FLV 帧率统计。

### v1.5.0

- 接入 SRS 8（Windows x64 原生版）做第二套服务端：ffmpeg 单路采集、双路编码推 RTMP，mediamtx 与 SRS 共享同一摄像头。
- 页面改为两行两列：上排 mediamtx WebRTC / LL-HLS，下排 SRS WebRTC / HTTP-FLV（mpegts.js 替代已停更的 flv.js）。
- 底部增加 FLV 帧率统计；SRS 的 WebRTC candidate 设为本机局域网 IP。

### v1.4.0

- 窗口内嵌 WebView2，页面直接在窗口里显示，不用再切浏览器。
- 网页回归单一页面：一行两列（左 WebRTC / 右 LL-HLS），去掉多出来的 WebRTC 单屏页与顶部导航。
- 界面只有一行操作栏（摄像头 + 刷新 + 开始/停止 + 复制地址 + 浏览器打开 + 刷新画面），底部一条状态栏。
- 页面加自动重试；内嵌浏览器加 WebRTC / MSE 能力检测与版本号显示。
