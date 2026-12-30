# Plan: Reference-plugin til PDF Preview (`SharpExplorer.Plugin.Pdf`)

Formålet er at bygge **ét konkret, brugbart reference-plugin**, som både:
1. Giver rigtig grafisk PDF-forhåndsvisning i SharpExplorer **uden** at brugeren skal installere Poppler (`pdftoppm`).
2. Viser tydeligt og enkelt, hvordan SharpExplorers plugin-system fungerer, og hvordan man laver, pakker og integrerer sine egne plugins.

---

## 1. Hvordan SharpExplorers plugin-kontrakt allerede virker

I [`src/SharpExplorer.App/Services/PreviewPlugins.cs`](src/SharpExplorer.App/Services/PreviewPlugins.cs) findes der allerede et fuldt fungerende, *lazy* out-of-process plugin-system:

- **Placering:** `%LocalAppData%\SharpExplorer\plugins\<plugin-mappe>\`
- **Discovery:** Først ved første opslag i Preview Pane (0 ms overhead ved opstart).
- **Prioritet:** Eksterne plugins **overskriver** indbyggede handlers (fx `builtin.pdf`).
- **Kørsel:** SharpExplorer starter `Executable` fra `plugin.json` med `Args` (hvor `{path}` erstattes med filstien), uden vindue (`CreateNoWindow = true`), med timeout (2–30 sek.).
- **Output:** Læses direkte fra **stdout**:
  - `"output": "image"` → rå PNG/JPEG/BMP-bytes vises som billede.
  - `"output": "text"` → UTF-8 tekst vises som tekstpreview.
  - Non-zero exit code eller tom stdout → SharpExplorer viser `FallbackMessage`.

> **Note:** Fordi plugin-kontrakten er proces-baseret (`stdout`), kan man skrive plugins i **hvilket som helst sprog** (C#, Rust, Python, Go, C++), og et plugin kan aldrig crashe hovedappen.

---

## 2. Valg af PDF-rendering i reference-plugin'et

| Valg | Fordele | Ulemper |
| :--- | :--- | :--- |
| **A. Windows' indbyggede `Windows.Data.Pdf`** *(anbefalet)* | **Ingen** eksterne afhængigheder – virker ud af boksen på Windows 10/11. Lille exe, hurtig render, viser perfekt hvorfor et eksternt Windows-specifikt plugin er smart. | Kun Windows (men `SharpExplorer.App` har allerede et cross-platform fallback i `builtin.pdf`). |
| **B. Wrap af `pdftoppm` / PDFium** | Cross-platform. | Kræver bundling eller manuel installation af store native binærfiler. |

**Anbefaling:** Brug **`Windows.Data.Pdf`** (`PdfDocument.LoadFromFileAsync` + `RenderToStreamAsync` til PNG i `MemoryStream` → `Console.OpenStandardOutput()`).

---

## 3. Projekt- og mappestruktur i repoet

```text
plugins/
├── README.md                           # Kort guide: sådan laver & installerer du et plugin
└── SharpExplorer.Plugin.Pdf/
    ├── SharpExplorer.Plugin.Pdf.csproj # net10.0-windows10.0.19041.0 (lille konsolapp, evt. PublishAot/SelfContained)
    ├── Program.cs                      # ~70 linjer: læs filsti -> render side 1 til PNG -> skriv til stdout
    ├── plugin.json                     # Manifest som kopieres med i output
    └── install.ps1                     # Kopierer buildet til %LocalAppData%\SharpExplorer\plugins\pdf\
```

*(Alternativt udenfor `SharpExplorer.slnx` eller i en separat `plugins`-solution-folder, så `dotnet build` på hovedappen forbliver hurtig og uafhængig.)*

### `plugin.json` (matcher `ExternalPreviewPluginManifest` i [`src/SharpExplorer.Core/Cache/PreviewParsers.cs`](src/SharpExplorer.Core/Cache/PreviewParsers.cs))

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

### Flow i `Program.cs`

1. Parse argumenter (`<pdfPath>` og valgfri `--max-width <px>`, default `960`).
2. Åbn PDF via `Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(...)`.
3. Hent side 0 (`GetPage(0)`).
4. Skaler proportionelt så bredde ≤ `--max-width`.
5. Render direkte til en `InMemoryRandomAccessStream` som PNG.
6. Skriv rå PNG-bytes til `Console.OpenStandardOutput()` og returnér exit code `0`.
7. Ved fejl: skriv kort fejlbesked til `stderr` (ikke `stdout`!) og returnér exit code `1`.

---

## 4. Brugervenlig plugin-håndtering (Settings → Plugins)

For at gøre det nemt for almindelige brugere at vælge, installere og administrere plugins uden scripts:

### A. Datamodel & `PreviewPluginHost`
- Tilføj `HashSet<string> DisabledPreviewPlugins` (eller `List<string>`) i `AppSettings.cs`, så brugeren kan slå både indbyggede og eksterne plugins til/fra.
- Tilføj `ListPlugins()` på `PreviewPluginHost`, som returnerer metadata (`Id`, `Name`, `Extensions`, `IsExternal`, `IsEnabled`, `DirectoryPath`).
- Tilføj `ReloadExternalPlugins()` på `PreviewPluginHost` (rydder `_external`-cachen thread-safe), så install/uninstall/toggle virker **uden genstart**.
- Tilføj `PluginInstaller`-helper:
  - **Installér fra `.zip` eller mappe:** Find og validér `plugin.json` (tjek `id`, `executable`, `extensions`, path-traversal-beskyttelse mod `../` ved unzip), pak ud til `%LocalAppData%\SharpExplorer\plugins\<safe-id>\`, og kald `ReloadExternalPlugins()`.
  - **Afinstallér:** Slet plugin-mappen under `%LocalAppData%\SharpExplorer\plugins\` (kun tilladt inden for `pluginsRoot`) og kald `ReloadExternalPlugins()`.

### B. UI i Settings-dialogen (`AppDialogs.cs` / Settings)
En ny **Plugins**-sektion med:
- **Liste over installerede plugins:** Navn, `id`, understøttede filtyper (fx `.pdf`), badge (*Built-in* / *External*), **Enable/Disable**-toggle og **Uninstall**-knap på eksterne plugins.
- **Knapper:**
  - **Install plugin…** (vælg `.zip` eller mappe).
  - **Reload** (opdatér listen efter manuelle ændringer).
  - **Open plugins folder** (`%LocalAppData%\SharpExplorer\plugins\`).

### C. Fremtidig udvidelse (Fase 3 – Online katalog)
- En lille, kurateret `plugins-catalog.json` (fx i repoet/GitHub Releases) med officielle/godkendte plugins (navn, beskrivelse, version, download-URL, SHA-256).
- Brugeren kan vælge og klikke **Install** direkte fra en **Available plugins**-liste i Settings.
- PDF-tippet i Preview Pane kan linke direkte til **Settings → Plugins** for nem installation med ét klik.

---

## 5. Små forbedringer i hovedappen (for god plugin-DX)

Disse gør det meget tydeligere for både bruger og udvikler, hvad plugins gør:

1. **Vis aktiv plugin-kilde:** I Preview Pane (eller som tooltip) vises hvilket plugin der håndterer den aktuelle fil (fx `Preview: sharpexplorer.plugin.pdf` vs. `builtin.pdf`).
2. **Klart `stderr`-signal:** I `ExternalProcessPreviewPlugin` gemmes `stderr` ikke i dag. Hvis exit code != 0, inkluderes første linje fra `stderr` i `FallbackMessage`, så plugin-udviklere straks ser hvorfor deres plugin fejlede.

---

## 6. Implementeringsrækkefølge

1. **Fase 1 – Reference-plugin (`plugins/SharpExplorer.Plugin.Pdf/`):**
   - Opret `.csproj`, `Program.cs`, `plugin.json` og `install.ps1`.
   - Byg plugin'et (og pak evt. en `SharpExplorer.Plugin.Pdf.zip` til test af installeren).
   - Tilføj `plugins/README.md` med manifest-skema, et 10-linjers "Hello World"-tekstplugin og fejlfinding.
2. **Fase 2 – Settings → Plugins & live DX:**
   - Tilføj `DisabledPreviewPlugins` i `AppSettings.cs`.
   - Udvid `PreviewPluginHost` med `ListPlugins()`, `ReloadExternalPlugins()` og `stderr` i `FallbackMessage`.
   - Tilføj `PluginInstaller` (install fra `.zip`/mappe med path-traversal-guard + uninstall).
   - Tilføj **Plugins**-sektionen i Settings-dialogen.
3. **Fase 3 – (Valgfri) Online plugin-katalog:**
   - Kurateret `plugins-catalog.json` + **Available plugins**-liste med SHA-256-verificering.
4. **Verificering:**
   - Åbn SharpExplorer → Settings → Plugins → **Install plugin…** → vælg `SharpExplorer.Plugin.Pdf.zip`.
   - Markér en `.pdf` i Preview Pane → bekræft at side 1 vises som skarp PNG (uden Poppler og uden genstart).
   - Slå plugin'et **fra** i Settings → bekræft rent fallback til `builtin.pdf`.
   - Test **Uninstall** og en ugyldig/tom PDF → bekræft ren fejlhåndtering (ingen hang eller crash).
   - Kør `dotnet test` + verificér NativeAOT-publish.
