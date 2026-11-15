# ADR 002: One scene renderer for canvas, PDF, video and slideshow

Status: accepted (draft), 2026-11-15

## Context

The editor shows a page, the photo book prints it, the video animates it and the slideshow rasterizes
it. Using Avalonia controls for the editor and a separate layout for exports would make "what you see is
what you get" an aspiration and double every element feature.

## Decision

`Jourfin.Rendering` builds an `SKPicture` per page at time `t` with SkiaSharp. The Avalonia canvas draws
that picture through Avalonia's Skia backend; the PDF output records it into `SKDocument`; the video
output rasterizes it per frame; the slideshow output rasterizes it per slide. Templates resolve to
concrete elements before rendering. Text shaping and font resolution live in the renderer, with the
project's bundled fonts first.

## Consequences

- Every element feature (crop, perspective, map layer, binding) is implemented once and appears
  identically everywhere; render tests on one output cover the others' geometry.
- The editor's interaction layer (handles, guides, selection) is Avalonia; it draws over the picture and
  never participates in output rendering.
- Headless rendering is available to the CLI and the MCP `render_preview` without a window.
- SkiaSharp (already a transitive Avalonia dependency) becomes a direct dependency of `Jourfin.Rendering`;
  its native assets ship per RID as they already do with Avalonia.
