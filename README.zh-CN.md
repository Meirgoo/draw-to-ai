# Draw-to-AI

[English](README.md) | 简体中文

一个基于 **Photino.NET (.NET)** 与 **React / Vite / tldraw** 的 vibe coding 桌面创意小玩具。在左侧画布涂鸦或画图，按住 `Space` 说话（或不说话直接提交画面），右侧即可实时生成架构分析并回写画布，或直接跑出可交互的单文件 HTML 原型与小游戏。

## 功能概览

- **双工作模式**
  - **架构模式 (`arch`)**：支持服务/存储框与同步/异步连线、彩色手绘簇识别、可选两阶段架构 IR 重构、流式分析以及 `canvas_patch` 自动画图与改名。
  - **所见即所得 (`live`)**：用彩色画笔涂鸦并结合语音或手写批注，直接生成自适应宽高的单文件 HTML/CSS/JS 作品并在右侧沙盒 `iframe` 中实时运行（焦点在右侧预览内时屏蔽全局 `Space` 录音，避免与小游戏按键冲突）。
- **原生按住说话（PTT）**：Windows 使用 `NAudio`、macOS 使用 `SoX` (`rec`) 采集音频，内置静音过滤，支持 Whisper 与 Google AI Studio (Gemini) 语音识别；无 API Key 时可用 Mock 模式直接体验。
- **配置持久化与调试日志**：内置设置面板（支持 OpenAI 兼容与 Google AI Studio 预设、动态拉取可用模型、中英界面切换），配置固化在本地 `DrawToAi/settings.json`，并提供带 Token 统计的请求调试日志面板。

## 快速运行

**环境准备**
- .NET SDK 与 Node.js (20+)
- macOS 如需启用真实麦克风采集：`brew install sox`

**启动**

用 JetBrains Rider 打开 `draw-to-ai.slnx` 直接运行，或在终端执行：

```bash
dotnet run --project backend/DrawToAi.Backend.csproj
```

`Debug` 模式下后端会自动拉起（或复用）`http://localhost:5173` 的 Vite 前端服务并在退出时清理。未配置 API Key 时默认开启 **Mock Mode**，可在右侧面板点击 **⚙ Settings** 配置服务商与 Key。

## 快捷键

- **按住 `Space`**（画布聚焦时）：开始录音并追踪画布变更，松开提交
- **`Esc`**（按住 `Space` 期间）：直接终止本次记录且不提交
- **`V`**：选择 / 双击编辑文字
- **`1` / `2` / `3`**：Service（黑框）/ Storage（蓝框）/ 箭头（`sync`/`async`）—— 仅 `arch` 模式
- **`4` / `5` / `6` / `7`**：红笔（圈选聚焦）/ 黑笔 / 蓝笔 / 绿笔
- **`E` / `T`**：橡皮擦（`live` 模式）/ 文字
