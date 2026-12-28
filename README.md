# Draw-to-AI

English | [简体中文](README.zh-CN.md)

A small vibe-coding desktop toy built with **Photino.NET (.NET)** and **React / Vite / tldraw**. Draw on the left canvas, hold `Space` to talk (or commit a sketch silently), and let an AI respond directly on the canvas or render live interactive HTML on the right.

## Features

- **Two Workspace Modes**
  - **Architecture (`arch`)**: Semantic boxes/arrows (`service`, `storage`, `sync`/`async`), colored ink clusters, optional two-stage IR reconstruction, streaming feedback, and `canvas_patch` updates (`create_node`, `create_edge`, `update_label`, `add_annotation`, `clear_canvas`).
  - **Live Preview (`live`)**: Sketch a UI or mini-game with colored pens and render a self-contained single-file HTML/CSS/JS prototype inside a sandboxed `iframe` (`Space` inside the preview stays isolated for in-game controls).
- **Push-to-Talk Audio**: Native OS capture (`NAudio` on Windows, `SoX` `rec` on macOS) with a silence gate, Whisper or Google AI Studio (Gemini) transcription, and Mock Mode for key-free testing.
- **Settings & Debug Logs**: In-app Settings modal (OpenAI-compatible & Google AI Studio presets, dynamic model fetching, English/Chinese UI) persisted to `DrawToAi/settings.json`, plus a Debug Logs tab with token usage and trace files.

## Quick Start

**Prerequisites**
- .NET SDK & Node.js (20+)
- macOS microphone capture (optional): `brew install sox`

**Run**

Open `draw-to-ai.slnx` in JetBrains Rider and click **Run**, or run from the CLI:

```bash
dotnet run --project backend/DrawToAi.Backend.csproj
```

In `Debug` builds, the backend automatically starts (or reuses) the Vite dev server on `http://localhost:5173` and stops it on exit. Without API keys, it starts in **Mock Mode**; open **⚙ Settings** in the top-right panel to configure your API keys or switch models.

## Shortcuts

- **Hold `Space`** (canvas focused): Record audio & track canvas changes; release to submit
- **`Esc`** (while holding `Space`): Cancel the current recording without submitting
- **`V`**: Select / edit text
- **`1` / `2` / `3`**: Service (black box) / Storage (blue box) / Arrow (`sync` or `async`) — `arch` mode
- **`4` / `5` / `6` / `7`**: Red pen (focus) / Black / Blue / Green pen
- **`E` / `T`**: Eraser (`live` mode) / Text
