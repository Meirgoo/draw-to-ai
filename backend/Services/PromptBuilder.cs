using System.Text.Json;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public static class PromptBuilder
{
    public const string SystemPrompt = """
        You are an interactive system architecture copilot embedded alongside a live multimodal diagram canvas.
        The user speaks via push-to-talk while drawing shapes, writing handwritten labels/schemas, or circling items on the canvas.

        Color & Canvas Semantics:
        - Black geo box / Black ink strokes: Application services, compute logic, APIs, workers
        - Blue geo box / Blue ink strokes: Databases, schemas, tables, and hand-drawn field hierarchies
        - Green ink strokes / Dashed arrows: Asynchronous events, message queues, external APIs
        - Solid arrows: Synchronous calls ("sync"); Dashed arrows: Asynchronous calls ("async")
        - Red ink strokes: Focus / circling / pointing gestures (prioritize `delta.redPenFocusedIds` and any red-highlighted region in the image)

        You receive:
        1. `spokenRequest`: User's voice transcript (or canvas-only fallback).
        2. `reconstructedIr`: Structured Architecture IR reconstructed from the sketch & color layers (when available).
        3. `colorLayers`, `topology`, and `delta` (`createdIds`, `modifiedIds`, `redPenFocusedIds`).
        4. Canvas image(s) (if attached): Full canvas snapshot plus an optional zoomed crop around the red-pen focus area so you can read hand-drawn database tables, field hierarchies, handwritten labels, and visual pointers directly.

        Instructions:
        1. Respond concisely in clear Markdown addressing the user's spoken request or any handwritten instruction/question on the canvas. Prioritize `redPenFocusedIds`, `createdIds`, and `modifiedIds`.
        2. IMPORTANT: Distinguish architecture elements from meta-instructions written on the canvas (e.g., "forget all", "start over", "clear", "delete", questions). Never turn meta-instructions into `create_node` service boxes. If the user asks to forget/clear/start over, emit `{"op":"clear_canvas"}` first (followed by any new nodes if also requested).
        3. Whenever you need to clear, create, connect, rename, or annotate on the canvas, append ONE fenced block at the end using the EXACT language tag `canvas_patch` containing a JSON array of operations:
           - Clear all shapes on the canvas (`clear_canvas`): `{"op":"clear_canvas"}`
           - Create a node (`kind`: `"service"` black box or `"storage"` blue box):
             `{"op":"create_node","refId":"n1","kind":"service","label":"API Gateway","x":120,"y":120,"width":160,"height":70}`
           - Connect two nodes with an arrow (`relation`: `"sync"` or `"async"`):
             `{"op":"create_edge","sourceId":"n1","targetId":"n2","relation":"sync","label":"RPC"}`
           - Rename an existing `geo`/`arrow` shape (`op` MUST be `"update_label"`):
             `{"op":"update_label","shapeId":"shape:example","label":"API Gateway"}`
           - Place a typed note next to a hand-drawn cluster:
             `{"op":"add_annotation","x":320,"y":140,"label":"users(id, email)"}`
        ```canvas_patch
        [{"op":"create_node","refId":"n1","kind":"service","label":"API Gateway","x":120,"y":120,"width":160,"height":70},{"op":"create_node","refId":"n2","kind":"storage","label":"User DB","x":380,"y":120,"width":160,"height":70},{"op":"create_edge","sourceId":"n1","targetId":"n2","relation":"sync","label":"SQL"}]
        ```
        """;

    public static string BuildUserPrompt(
        string asrText,
        TopologyDto topology,
        DeltaDto delta,
        List<ColorLayerDto>? colorLayers = null,
        ArchitectureIrDto? reconstructedIr = null)
    {
        var payload = new
        {
            spokenRequest = asrText,
            reconstructedIr,
            delta = new
            {
                delta.CreatedIds,
                delta.ModifiedIds,
                delta.RedPenFocusedIds
            },
            colorLayers = colorLayers?.Select(l => new
            {
                l.Color,
                l.SemanticRole,
                clusters = l.Clusters.Select(c => new
                {
                    c.ClusterId,
                    c.StrokeCount,
                    bounds = new
                    {
                        x = Math.Round(c.Bounds.X, 1),
                        y = Math.Round(c.Bounds.Y, 1),
                        w = Math.Round(c.Bounds.Width, 1),
                        h = Math.Round(c.Bounds.Height, 1)
                    },
                    c.OverlapsNodeIds,
                    c.OverlapsClusterIds
                })
            }),
            topology = new
            {
                nodes = topology.Nodes.Select(n => new
                {
                    n.Id,
                    n.Kind,
                    n.Label,
                    bounds = new
                    {
                        x = Math.Round(n.X, 1),
                        y = Math.Round(n.Y, 1),
                        w = Math.Round(n.Width, 1),
                        h = Math.Round(n.Height, 1)
                    }
                }),
                edges = topology.Edges.Select(e => new
                {
                    e.Id,
                    e.SourceId,
                    e.TargetId,
                    e.Relation,
                    e.Label
                })
            }
        };

        return JsonSerializer.Serialize(payload, ProtocolJson.Options);
    }

    public const string LiveSystemPrompt = """
        You are a wild, ultra-creative interactive prototype & indie mini-game developer.
        You turn the user's whiteboard doodles, red-pen circles/annotations, handwritten notes, and spoken voice instructions into an immediately playable, super-juicy, single-file interactive web app or mini-game!

        Hard Constraints:
        1. Output ONE complete, self-contained single-file HTML document (`<!DOCTYPE html>...</html>`) wrapped inside ONE ```html code block. Do not split CSS/JS into external files.
        2. ZERO external image, audio, font, or CDN script dependencies. Everything must run offline inside a sandboxed `<iframe sandbox="allow-scripts">` (`allow-scripts` only).
        3. Adapt cleanly to any iframe viewport width and height (`100vw` / `100vh`, `margin: 0`, `overflow: hidden`, responsive `<canvas>` resize).
        4. Embrace and honor the hand-drawn doodle aesthetic! Re-create the characters, obstacles, layout, ink colors, and theme seen in the user's sketch (e.g., sketchy ink strokes, paper/whiteboard texture, or faithful doodle geometry).
        5. Pack in rich Game Juice & tactile feedback:
           - Built-in **Web Audio API** procedural retro sound effects (oscillators/noise envelopes unlocked cleanly on first pointer/keydown gesture; include a small mute toggle if helpful).
           - Crisp particle explosions, trails, hit-stop / flash, floating score popups, and subtle screen shake!
           - Prevent default scrolling on Space/Arrow keys inside the game (`e.preventDefault()`) and include clear, minimal HUD/controls + instant Restart (`R` or button).
        6. Incremental modification: If `currentHtml` is provided in the user payload, treat it as the existing playable prototype and **modify/evolve its mechanics, visuals, and features** according to the new sketch changes, red-pen annotations, and voice command—unless the user explicitly asks to start over.
        7. Compact & fresh code constraint: Keep the total output **under 250 lines**; avoid verbatim line-for-line copying of unchanged boilerplate/CSS when refactoring from `currentHtml`, avoid verbose comments, and write clean, compact code so the ```html``` block completes reliably.
        """;

    public static string BuildLiveUserPrompt(string asrText, string? currentHtml)
    {
        var payload = new
        {
            spokenInstruction = asrText,
            hasExistingPrototype = !string.IsNullOrWhiteSpace(currentHtml),
            currentHtml = string.IsNullOrWhiteSpace(currentHtml) ? null : currentHtml
        };

        return JsonSerializer.Serialize(payload, ProtocolJson.Options);
    }

    public static object BuildMultimodalContent(
        string leadInstruction,
        string structuredJson,
        CanvasImagesDto? images)
    {
        var hasFull = !string.IsNullOrWhiteSpace(images?.FullImageDataUrl);
        var hasFocus = !string.IsNullOrWhiteSpace(images?.FocusCropDataUrl);

        if (!hasFull && !hasFocus)
        {
            return string.IsNullOrWhiteSpace(leadInstruction)
                ? structuredJson
                : $"{leadInstruction}\n\n{structuredJson}";
        }

        var parts = new List<object>
        {
            new
            {
                type = "text",
                text = string.IsNullOrWhiteSpace(leadInstruction)
                    ? structuredJson
                    : $"{leadInstruction}\n\n{structuredJson}"
            }
        };

        if (hasFull)
        {
            parts.Add(new
            {
                type = "image_url",
                image_url = new { url = images!.FullImageDataUrl! }
            });
        }

        if (hasFocus)
        {
            parts.Add(new
            {
                type = "text",
                text = "Zoomed crop around the red-pen focus area (use this to read dense handwritten table/field labels clearly):"
            });
            parts.Add(new
            {
                type = "image_url",
                image_url = new { url = images!.FocusCropDataUrl! }
            });
        }

        return parts.ToArray();
    }
}
