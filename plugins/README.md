# SharpExplorer Preview Plugins

SharpExplorer supports **out-of-process preview plugins** written in any language (C#, Rust, Python, Go, C++, PowerShell). Plugins are discovered lazily on first preview lookup (`0 ms` startup impact) and override built-in handlers for matching extensions.

## Where Plugins Live

```text
%LocalAppData%\SharpExplorer\plugins\<plugin-folder>\
├── plugin.json
└── <executable>
```

You can install `.zip` packages or plugin folders directly from **Settings → Plugins → Install plugin…**, or drop a folder manually and click **Reload**.

## Manifest Schema (`plugin.json`)

```json
{
  "id": "sharpexplorer.plugin.pdf",
  "name": "PDF Preview (Windows built-in)",
  "extensions": ["pdf"],
  "executable": "SharpExplorer.Plugin.Pdf.exe",
  "args": ["{path}", "--max-width", "960"],
  "output": "image",
  "timeoutSeconds": 10
}
```

| Field | Description |
|---|---|
| `id` | Unique identifier (lowercase, e.g. `author.plugin.name`) |
| `name` | Human-readable display name shown in Settings → Plugins |
| `extensions` | File extensions without leading dot (e.g. `["pdf"]`) |
| `executable` | Executable filename relative to the plugin folder (or absolute path) |
| `args` | Argument list; `{path}` is replaced with the selected file's full path |
| `output` | `"image"` (raw PNG/JPEG/BMP bytes on stdout) or `"text"` (UTF-8 text on stdout) |
| `timeoutSeconds` | Execution timeout clamped between `2` and `30` seconds |

- Exit code `0` with non-empty **stdout** renders the preview.
- Non-zero exit code writes the first line of **stderr** as the preview fallback message (never write errors to stdout).

## Included Reference Plugin: `SharpExplorer.Plugin.Pdf`

Renders page 1 of `.pdf` files using the built-in Windows 10/11 `Windows.Data.Pdf` API (no Poppler / `pdftoppm` required).

```powershell
# Build and install to %LocalAppData%\SharpExplorer\plugins\sharpexplorer.plugin.pdf\
.\plugins\SharpExplorer.Plugin.Pdf\install.ps1
```

## Minimal 10-Line Text Plugin Example (Python)

```json
{
  "id": "example.hello-txt",
  "name": "Hello Preview",
  "extensions": ["hello"],
  "executable": "python",
  "args": ["preview.py", "{path}"],
  "output": "text",
  "timeoutSeconds": 5
}
```

```python
import sys, pathlib
p = pathlib.Path(sys.argv[1])
print(f"File: {p.name}\nSize: {p.stat().st_size} bytes")
```
