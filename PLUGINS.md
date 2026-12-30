# SharpExplorer Preview Plugins

SharpExplorer includes an **out-of-process preview plugin system** that lets you extend both the **Preview Pane** and **grid/tile thumbnails** in any language (C#, Rust, Python, Go, C++, PowerShell) with zero startup overhead and full process isolation.

---

## Architecture & Precedence

- **Lazy discovery (`0 ms` startup cost):** External plugins in `%LocalAppData%\SharpExplorer\plugins\*\plugin.json` are scanned only on the first preview or thumbnail lookup (`PreviewPluginHost` in [`src/SharpExplorer.App/Services/PreviewPlugins.cs`](src/SharpExplorer.App/Services/PreviewPlugins.cs)).
- **Built-in vs. external priority:** External plugins always take precedence over built-in handlers for matching extensions. When an active external plugin handles an extension already covered by a built-in plugin (for example, `sharpexplorer.plugin.pdf` overriding `builtin.pdf`), Settings marks the built-in entry with an **`Overridden`** badge.
- **Process isolation:** Each plugin runs in a hidden child process (`CreateNoWindow = true`) with a configurable timeout (`2`–`30` seconds). A crashing or hanging plugin is terminated cleanly and cannot destabilize SharpExplorer.
- **Live reload & per-plugin toggles:** Enabling, disabling, installing, or uninstalling plugins takes effect immediately without restarting the app. Disabled plugin IDs are persisted in `AppSettings.DisabledPreviewPlugins`.

### Built-in Preview Plugins

SharpExplorer ships with 8 built-in preview plugins:

| Plugin ID | Handles |
|---|---|
| `builtin.archive` | `.zip`, `.7z`, `.rar`, `.tar`, `.gz`, `.bz2`, `.xz`, `.tgz`, `.tbz2`, `.txz` |
| `builtin.office` | `.docx`, `.xlsx`, `.pptx`, `.odt`, `.ods`, `.odp` |
| `builtin.structured` | `.json`, `.xml`, `.yaml`, `.yml`, `.toml`, `.csv`, `.tsv`, `.ini`, `.cfg`, `.conf` |
| `builtin.audio` | `.mp3`, `.wav`, `.flac`, `.ogg`, `.m4a`, `.aac`, `.wma`, `.opus` |
| `builtin.pdf` | `.pdf` (metadata & fallback when no external PDF renderer is active) |
| `builtin.xcf` | `.xcf` (GIMP project metadata) |
| `builtin.nfo` | `.nfo` (CP437/ASCII art text) |
| `builtin.text` | Plain text, Markdown (`.md`), source code, logs, scripts |

---

## Managing Plugins in Settings

Open **Settings → Preview Plugins** (`src/SharpExplorer.App/Controls/AppDialogs.cs`) to manage all plugins from the UI:

- **Two collapsible sections:**
  - **Built-in plugins** (collapsed by default) — enable/disable any built-in handler and see `Overridden` badges when an external plugin takes priority.
  - **External plugins** (collapsed by default) — enable/disable or **Uninstall** installed external plugins.
- **Toolbar actions:**
  - **Install .zip…** — validates `plugin.json` (`id`, `executable`, `extensions`), extracts with path-traversal protection (`PluginInstaller.cs`) into `%LocalAppData%\SharpExplorer\plugins\<safe-id>\`, and reloads immediately.
  - **Install folder…** — copies a local plugin directory containing `plugin.json` and reloads immediately.
  - **Reload** — re-scans `%LocalAppData%\SharpExplorer\plugins\` after manual edits.
  - **Open folder** — opens `%LocalAppData%\SharpExplorer\plugins\` in SharpExplorer.

---

## Plugin Contract (`plugin.json`)

Every external plugin lives in its own subfolder under `%LocalAppData%\SharpExplorer\plugins\<plugin-folder>\` with a `plugin.json` manifest:

```json
{
  "id": "sharpexplorer.plugin.pdf",
  "name": "PDF Preview (Windows built-in)",
  "extensions": ["pdf"],
  "executable": "SharpExplorer.Plugin.Pdf.exe",
  "args": ["{path}", "--max-width", "{maxWidth}", "--page", "{page}"],
  "output": "image",
  "timeoutSeconds": 10
}
```

### Manifest Fields

| Field | Description |
|---|---|
| `id` | Unique lowercase identifier (e.g. `sharpexplorer.plugin.pdf`). |
| `name` | Display name shown in **Settings → Preview Plugins** and the Preview Pane. |
| `extensions` | File extensions without leading dots (e.g. `["pdf"]`). |
| `executable` | Executable path relative to the plugin folder (or an absolute path / command on `PATH`). |
| `args` | Argument list supporting placeholder tokens (see below). |
| `output` | `"image"` (raw PNG/JPEG/BMP bytes on **stdout**) or `"text"` (UTF-8 text on **stdout**). |
| `timeoutSeconds` | Per-invocation timeout clamped to `2`–`30` seconds. |

### Argument Placeholders & Protocol

- **`{path}`** — Full path to the target file.
- **`{page}`** — 1-based page number requested by the Preview Pane (defaults to `1`).
- **`{maxWidth}`** — Requested maximum pixel width (clamped to `120`–`4096`; used at smaller widths for grid thumbnails and wider widths for the Preview Pane).
- **Multi-page reporting (`stderr`):** An `"image"` plugin can emit `SHARPEXPLORER_PAGES=<N>` on **stderr** (while writing image bytes to **stdout**). SharpExplorer parses this to enable continuous multi-page scrolling.
- **Error reporting (`stderr`):** On a non-zero exit code (or empty **stdout**), the first non-metadata line of **stderr** is displayed in the Preview Pane as a clean fallback message. Never write error text to **stdout**.

---

## Multi-Page Viewer & Thumbnail Integration

When an active external plugin has `"output": "image"`:

1. **Grid & Tile Thumbnails:** `ThumbnailService` queries `PreviewPluginHost.FindImagePlugin(ext)` and renders page 1 at thumbnail width, caching the result like any other thumbnail.
2. **Continuous Lazy-Loaded Multi-Page Preview:** In the Preview Pane, documents with multiple pages (`SHARPEXPLORER_PAGES > 1`) render as a continuous vertical scroll stack of page containers. Pages are **lazy-loaded** on demand as they enter (or approach) the viewport so 200+ page documents stay responsive.
3. **Go to Page Bar:** For documents with **3 or more pages**, a sticky navigation bar appears above the viewer showing the current page (`1 / N`) with a direct **Go to page** input that scrolls straight to the requested page.
4. **True 1:1 Pixel Sizing:** Rendered preview images are capped to their native physical pixel width (`PixelSize / RenderScaling`) so they never upscale blurrily on high-DPI displays.

---

## Included Reference Plugin: `SharpExplorer.Plugin.Pdf`

Located in [`plugins/SharpExplorer.Plugin.Pdf/`](plugins/SharpExplorer.Plugin.Pdf/) with a pre-built zip package at `plugins/dist/SharpExplorer.Plugin.Pdf.zip`:

- **Backend:** Uses the built-in Windows 10/11 **`Windows.Data.Pdf`** WinRT API — **zero** third-party native dependencies (no Poppler / `pdftoppm` or PDFium required).
- **Safe file access:** Opens PDFs via `FileStream` (`FileShare.ReadWrite`) + `AsRandomAccessStream()` + `PdfDocument.LoadFromStreamAsync(...)` so files open cleanly even when locked for reading or located on restricted paths.
- **Features:**
  - Supports `--page <1-based>` and `--max-width <px>` (64–4096).
  - Emits `SHARPEXPLORER_PAGES=<PageCount>` on `stderr` for multi-page scrolling and `Go to page`.
  - Renders crisp white-backed PNGs directly to `stdout` for both the Preview Pane and grid/tile thumbnails.
- **Files:**
  - [`plugins/SharpExplorer.Plugin.Pdf/SharpExplorer.Plugin.Pdf.csproj`](plugins/SharpExplorer.Plugin.Pdf/SharpExplorer.Plugin.Pdf.csproj) — `net10.0-windows10.0.19041.0` console executable.
  - [`plugins/SharpExplorer.Plugin.Pdf/Program.cs`](plugins/SharpExplorer.Plugin.Pdf/Program.cs) — PDF page renderer (~90 lines).
  - [`plugins/SharpExplorer.Plugin.Pdf/plugin.json`](plugins/SharpExplorer.Plugin.Pdf/plugin.json) — Plugin manifest.
  - [`plugins/SharpExplorer.Plugin.Pdf/install.ps1`](plugins/SharpExplorer.Plugin.Pdf/install.ps1) — Builds and installs directly to `%LocalAppData%\SharpExplorer\plugins\sharpexplorer.plugin.pdf\`.

### Installing the PDF Plugin

- **From Settings (easiest):** Open **Settings → Preview Plugins → Install .zip…** and select `plugins/dist/SharpExplorer.Plugin.Pdf.zip`.
- **From PowerShell:**
  ```powershell
  .\plugins\SharpExplorer.Plugin.Pdf\install.ps1
  ```

---

## Writing Your Own Plugin

See [`plugins/README.md`](plugins/README.md) for a quick-start template, including a minimal 10-line Python text plugin example.
