# PukeySpeed —《酒鬼女神的酒诡》加速器 / Speed-up Tool

给《酒鬼女神的酒诡》（Steam，英文名 *Drunken Goddess Reflux*）的独立加速工具。

[中文](#中文) | [English](#english)

---

<a id="中文"></a>

## 中文

### 介绍

游戏运行时，PukeySpeed 把引擎实时推进的演出（过场动画、镜头运动、对话文字、部分界面动画等）按 **1.5 / 2 / 3 / 4 倍速**播放；停止加速后立即恢复 1 倍速。

- 免安装，单个 exe（约 44 KB）
- 不修改游戏文件，不写注册表，不创建配置文件
- 不读写存档，不含作弊功能

### 下载

在 [Releases](../../releases/latest) 页面下载 `PukeySpeed.exe`，放到任意目录运行（不需要放进游戏目录）。

### 运行要求

- Windows 10/11，64 位
- 系统自带的 .NET Framework 4.8
- 游戏已启动并进入可操作画面（工具只识别主进程 `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe`，不处理启动器）
- 游戏以管理员身份运行时，工具也要以管理员身份运行；默认使用普通权限

### 使用

1. 启动游戏，进入标题画面或对局。
2. 双击 `PukeySpeed.exe`，窗口顶部显示「游戏：运行中」后，点击 `2x` / `3x` / `4x`，或按 `F6` 开始加速。
3. 点击 `1x` 或再按 `F6` 停止加速，游戏立刻恢复原速。关闭工具窗口前会先自动停止加速。

| 快捷键 | 作用 |
| --- | --- |
| `F6` | 用当前倍率开启；正在加速时停止 |
| `F7` | 降低一档；在 `1.5x` 时再按一次会停止加速 |
| `F8` | 提高一档，最高 `4x` |

热键在游戏窗口处于前台时也有效。

### 适用范围和限制

- 开启时，游戏里所有依赖引擎时间的进度都会一起变快。工具不会自动识别过场，也不会在过场结束时自动关闭；回到需要自己操作的部分时，请按 `F6` 或点 `1x`。
- 预渲染视频和音频不跟随加速：开场 OP、Logo、部分 MP4 片段、语音和音乐保持原速。带语音的对白可能出现声画不同步；主要是预渲染视频的过场请使用游戏自带的跳过功能。
- v1.0.0 曾在加速一段时间后出现数秒的画面完全卡死（加速桩自旋锁在游戏多线程爆发时的优先级反转），v1.1.0 已修复该根因。加速中遇到语音、视频等真实时钟等待后，恢复的那一帧会按倍率积累虚拟时间，表现为短暂跳帧，这是加速引擎时钟的固有行为，倍率越高越明显；

### 原理与详细文档

工具只在游戏进程内替换 `QueryPerformanceCounter` 的导入地址（IAT），把时钟调用转到注入的 x64 计时桩，按倍率推进一个虚拟时钟；停止或工具退出时安全回到 1 倍速，不修改游戏文件、不写注册表。

完整中文文档（常见问题、权限错误、强制结束后的残留与重新接管等）见 **[PukeySpeed/README.md](PukeySpeed/README.md)**。

### 构建与测试

需要系统自带的 .NET Framework 4.8，在 `PukeySpeed/` 目录运行：

```bat
build.cmd
```

产物为 `dist\PukeySpeed.exe`。构建只调用系统自带的 `csc.exe`，不需要 Visual Studio 或 NuGet。自动化测试运行 `tests\run-tests.cmd`（测试用到的 Tiny C Compiler 已放在 `tools/tcc`，仅开发时使用）。

### 免责声明

本工具为非官方工具，与 Alliance Arts、WHO YOU 没有关联，也没有得到官方认可。游戏及其素材归各自权利人所有；本工具不分发任何游戏文件。请支持正版：[Steam 商店页](https://store.steampowered.com/app/4150720/)。

---

<a id="english"></a>

## English

### What is this?

PukeySpeed is a standalone speed-up tool for 《酒鬼女神的酒诡》 (*Drunken Goddess Reflux*). While the game is running, it plays engine-driven real-time sequences — cutscene animations, camera moves, dialogue text, some UI animations — at **1.5× / 2× / 3× / 4×** speed, and instantly restores normal speed when stopped.

- No installation needed: a single ~44 KB exe
- Does not modify game files, write to the registry, or create config files
- Does not touch saves and contains no cheat features; single-player use recommended

### Download

Grab `PukeySpeed.exe` from the [Releases](../../releases/latest) page and run it from any folder (it does not need to be inside the game folder).

### Requirements

- Windows 10/11, 64-bit
- The built-in .NET Framework 4.8
- The game already running and past loading (the tool only attaches to the main process `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe`, not the launcher)
- If the game runs elevated (as administrator), run the tool elevated too; normal privileges are the default

### Usage

1. Start the game and get to the title screen or a match.
2. Double-click `PukeySpeed.exe`. Once the window shows the game as running, click `2x` / `3x` / `4x`, or press `F6`, to start speeding up.
3. Click `1x` or press `F6` again to stop; the game instantly returns to normal speed. Closing the tool window stops the speed-up first.

| Hotkey | Action |
| --- | --- |
| `F6` | Start with the current multiplier; stop if already speeding |
| `F7` | Lower one step; pressing again at `1.5x` stops the speed-up |
| `F8` | Raise one step, up to `4x` |

Hotkeys also work while the game window is in the foreground.

### Scope and limitations

- While active, everything in the game that depends on engine time speeds up together. The tool does not auto-detect cutscenes and won't turn itself off when one ends — press `F6` or click `1x` when gameplay resumes.
- Pre-rendered video and audio do not speed up: the intro OP, logos, some MP4 segments, voice and music keep their own clocks. Dialogue with voice may go out of sync; for video-heavy cutscenes, use the game's built-in skip.
- v1.0.0 could freeze the game for seconds after accelerating for a while (a priority-inversion stall in the timing stub's spin lock); v1.1.0 fixes that root cause. After real-time waits (voice, video decoding), the frame that resumes integrates virtual time at the multiplier and may briefly jump — inherent to accelerating the engine clock, more visible at higher factors.

### How it works & full documentation

The tool only replaces the `QueryPerformanceCounter` import address (IAT) inside the game process, redirecting clock calls to an injected x64 timing stub that advances a virtual clock by the chosen multiplier, and safely falls back to 1× when stopped or closed. No game files are modified and nothing is written to the registry.

Since v1.1.0 the timing stub is lock-free: every thread advances a (real, virtual) time pair with a single `lock cmpxchg16b`, so contention can never hold a lock (an earlier spin-lock design degenerated into seconds-long priority-inversion stalls when the game burst into all-core workloads — the cause of "the game stutters after accelerating for a while"). Known boundary effects, such as brief frame jumps when the engine catches up on real-time waits at high factors, are inherent to accelerating the engine clock and are documented in the full notes.

Full Chinese documentation (FAQ, permission errors, leftover stubs after a force-kill, re-attaching, implementation details, etc.): **[PukeySpeed/README.md](PukeySpeed/README.md)**.

### Build & test

Requires the built-in .NET Framework 4.8. From the `PukeySpeed/` folder:

```bat
build.cmd
```

The output is `dist\PukeySpeed.exe`. The build only invokes the system `csc.exe` — no Visual Studio or NuGet needed. Automated tests: `tests\run-tests.cmd` (the Tiny C Compiler used by the tests is vendored under `tools/tcc`, dev-only).

### Disclaimer

This is an unofficial tool, not affiliated with or endorsed by Alliance Arts or WHO YOU. The game and its assets belong to their respective owners; this tool does not distribute any game files. Support the developers on [Steam](https://store.steampowered.com/app/4150720/).
