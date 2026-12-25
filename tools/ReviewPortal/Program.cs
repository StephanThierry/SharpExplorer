using System.Text.Json;
using System.Text.Json.Serialization;
using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Navigation;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5088");
builder.Logging.SetMinimumLevel(LogLevel.Warning);

var app = builder.Build();

var rootDir = AppContext.BaseDirectory;
var portalDir = FindPortalDir();
var dataDir = Path.Combine(portalDir, "data");
var wwwrootDir = Path.Combine(portalDir, "wwwroot");
var capturesDir = Path.Combine(wwwrootDir, "captures");
Directory.CreateDirectory(dataDir);
Directory.CreateDirectory(capturesDir);

var statePath = Path.Combine(dataDir, "state.json");
var stateLock = new SemaphoreSlim(1, 1);

var jsonOpts = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
};

// Ensure initial state file exists
await EnsureInitialStateAsync();

// Live interactive demo backed directly by SharpExplorer.Core
var demoQueueLock = new object();
var demoQueue = new OperationQueue { QueueFileOps = true };
demoQueue.Enqueue(OpKind.Copy, "MediaPack (1.4 GB)", [@"C:\Users\Demo\Downloads\MediaPack.iso"], @"D:\Archive");
demoQueue.Enqueue(OpKind.Move, "QuarterlyReport.pdf", [@"C:\Users\Demo\Desktop\QuarterlyReport.pdf"], @"D:\Archive");

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    await next();
});

app.MapGet("/", async ctx =>
{
    var index = Path.Combine(wwwrootDir, "index.html");
    ctx.Response.ContentType = "text/html; charset=utf-8";
    await ctx.Response.SendFileAsync(index);
});

app.MapGet("/icon.png", async ctx =>
{
    var icon = Path.Combine(wwwrootDir, "icon.png");
    if (!File.Exists(icon))
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    ctx.Response.ContentType = "image/png";
    await ctx.Response.SendFileAsync(icon);
});

app.MapGet("/captures/{file}", async (string file, HttpContext ctx) =>
{
    if (file.Contains("..") || file.Contains('/') || file.Contains('\\'))
    {
        ctx.Response.StatusCode = 400;
        return;
    }
    var full = Path.Combine(capturesDir, file);
    if (!File.Exists(full))
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    ctx.Response.ContentType = file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
        ? "image/png"
        : "application/octet-stream";
    await ctx.Response.SendFileAsync(full);
});

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", service = "SharpExplorer.ReviewPortal", port = 5088, utc = DateTimeOffset.UtcNow }));

app.MapGet("/api/state", async () =>
{
    await stateLock.WaitAsync();
    try
    {
        var state = await ReadStateUnsafeAsync();
        // Auto-discover any PNG captures on disk & refresh timestamps + global captureVersion
        var existingMap = state.Captures.ToDictionary(c => c.File, StringComparer.OrdinalIgnoreCase);
        long maxTicks = 0;
        if (Directory.Exists(capturesDir))
        {
            foreach (var f in Directory.GetFiles(capturesDir, "*.png").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var wt = File.GetLastWriteTimeUtc(f);
                if (wt.Ticks > maxTicks) maxTicks = wt.Ticks;
                var name = Path.GetFileName(f);
                if (name.StartsWith("q-", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (existingMap.TryGetValue(name, out var existing))
                {
                    existing.CapturedAtUtc = wt;
                }
                else
                {
                    state.Captures.Add(new CaptureItem
                    {
                        Id = Path.GetFileNameWithoutExtension(name),
                        File = name,
                        Title = Path.GetFileNameWithoutExtension(name).Replace('-', ' '),
                        Caption = "Desktop screenshot capture",
                        CapturedAtUtc = wt,
                        Milestone = state.CurrentMilestone
                    });
                }
            }
        }
        state.CaptureVersion = maxTicks > 0 ? maxTicks.ToString() : state.LastUpdatedUtc.UtcTicks.ToString();
        return Results.Json(state, jsonOpts);
    }
    finally
    {
        stateLock.Release();
    }
});

app.MapPost("/api/questions/{id}/answer", async (string id, AnswerRequest req) =>
{
    var selected = (req.SelectedOptions ?? [])
        .Select(s => s?.Trim() ?? "")
        .Where(s => s.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
    string custom = req.Answer?.Trim() ?? "";

    if (selected.Count == 0 && string.IsNullOrWhiteSpace(custom))
        return Results.BadRequest(new { error = "Answer cannot be empty." });

    await stateLock.WaitAsync();
    try
    {
        var state = await ReadStateUnsafeAsync();
        var q = state.Questions.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (q is null)
            return Results.NotFound(new { error = $"Question '{id}' not found." });

        if (q.AllowMultiple)
        {
            if (selected.Count == 0 && !string.IsNullOrWhiteSpace(custom))
                selected.Add(custom);
            else if (!string.IsNullOrWhiteSpace(custom) && !selected.Contains(custom, StringComparer.OrdinalIgnoreCase))
            {
                // Avoid duplicating joined summary if caller passed both answer & selectedOptions
                string joined = string.Join(" + ", selected);
                if (!string.Equals(custom, joined, StringComparison.OrdinalIgnoreCase))
                    selected.Add(custom);
            }
            q.UserAnswers = selected;
            q.UserAnswer = string.Join(" + ", selected);
        }
        else
        {
            string finalAnswer = !string.IsNullOrWhiteSpace(custom) ? custom : selected[0];
            q.UserAnswer = finalAnswer;
            q.UserAnswers = null;
        }

        q.AnsweredAtUtc = DateTimeOffset.UtcNow;
        q.Status = "answered";
        state.LastUpdatedUtc = DateTimeOffset.UtcNow;
        state.Activity.Insert(0, new ActivityItem
        {
            Utc = DateTimeOffset.UtcNow,
            Kind = "user",
            Message = $"Answered question [{q.Id}]: {q.UserAnswer}"
        });
        if (state.Activity.Count > 80) state.Activity.RemoveRange(80, state.Activity.Count - 80);

        await WriteStateUnsafeAsync(state);
        return Results.Json(q, jsonOpts);
    }
    finally
    {
        stateLock.Release();
    }
});

app.MapPost("/api/comments", async (CommentRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Text))
        return Results.BadRequest(new { error = "Comment text cannot be empty." });

    await stateLock.WaitAsync();
    try
    {
        var state = await ReadStateUnsafeAsync();
        var item = new CommentItem
        {
            Id = $"c-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            Text = req.Text.Trim(),
            Scope = string.IsNullOrWhiteSpace(req.Scope) ? "general" : req.Scope.Trim(),
            Target = string.IsNullOrWhiteSpace(req.Target) ? null : req.Target.Trim(),
            Status = "new",
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        state.Comments.Insert(0, item);
        state.LastUpdatedUtc = DateTimeOffset.UtcNow;
        state.Activity.Insert(0, new ActivityItem
        {
            Utc = DateTimeOffset.UtcNow,
            Kind = "user",
            Message = $"New reviewer comment ({item.Scope}{(item.Target is not null ? $": {item.Target}" : "")}): {item.Text}"
        });
        if (state.Activity.Count > 80) state.Activity.RemoveRange(80, state.Activity.Count - 80);

        await WriteStateUnsafeAsync(state);
        return Results.Json(item, jsonOpts);
    }
    finally
    {
        stateLock.Release();
    }
});

// Interactive Demo: Real SharpExplorer.Core FolderCatalog (NameKeys natural sort + CompiledFilter + OperationQueue markers)
app.MapPost("/api/demo/explorer", (ExplorerDemoRequest req) =>
{
    var catalog = new FolderCatalog(32);
    var now = new DateTime(2026, 12, 25, 15, 30, 0, DateTimeKind.Utc);
    catalog.Add("Projects", EntryFlags.Directory, 0, now.AddDays(-1).Ticks, now.AddDays(-10).Ticks);
    catalog.Add("Photos", EntryFlags.Directory, 0, now.AddDays(-5).Ticks, now.AddDays(-20).Ticks);
    catalog.Add("Specs", EntryFlags.Directory, 0, now.AddHours(-4).Ticks, now.AddDays(-3).Ticks);
    catalog.Add("report-2.pdf", EntryFlags.None, 1_240_300, now.AddMinutes(-20).Ticks, now.AddDays(-1).Ticks);
    catalog.Add("report-10.pdf", EntryFlags.None, 2_890_100, now.AddMinutes(-18).Ticks, now.AddDays(-1).Ticks);
    catalog.Add("release-notes.md", EntryFlags.None, 14_200, now.AddMinutes(-42).Ticks, now.AddDays(-1).Ticks);
    catalog.Add("hero-banner.png", EntryFlags.None, 4_520_000, now.AddDays(-2).Ticks, now.AddDays(-5).Ticks);
    catalog.Add("diagram.svg", EntryFlags.None, 89_400, now.AddDays(-3).Ticks, now.AddDays(-5).Ticks);
    catalog.Add("archive-2026.7z", EntryFlags.None, 128_400_000, now.AddDays(-4).Ticks, now.AddDays(-15).Ticks);
    catalog.Add("old-backup.zip", EntryFlags.None, 64_100_000, now.AddDays(-15).Ticks, now.AddDays(-30).Ticks);
    catalog.Add(".gitignore", EntryFlags.None, 620, now.AddMinutes(-5).Ticks, now.AddDays(-10).Ticks);

    var spec = new SortSpec();
    var sortKey = (req.SortBy ?? "name").ToLowerInvariant() switch
    {
        "size" => SharpExplorer.Core.Listing.SortKey.Size,
        "modified" => SharpExplorer.Core.Listing.SortKey.Modified,
        "type" => SharpExplorer.Core.Listing.SortKey.Type,
        _ => SharpExplorer.Core.Listing.SortKey.Name,
    };
    spec.SetPrimary(sortKey, req.Descending);
    catalog.Sort(spec);
    catalog.ApplyFilter(new FilterOptions { Query = req.Filter ?? "", ShowDotFiles = true });

    var rows = new List<DemoFileRow>(catalog.VisibleCount + 4);
    List<PendingListItem> markers;
    lock (demoQueueLock)
    {
        markers = demoQueue.GetPendingMarkersForFolder(@"D:\Archive");
    }
    var markerMap = markers.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    for (int i = 0; i < catalog.VisibleCount; i++)
    {
        ref readonly var e = ref catalog.GetVisibleEntry(i);
        string name = catalog.GetNameString(in e);
        string type = e.IsDirectory ? "Folder" : (e.ExtensionId == 0 ? "File" : catalog.Extensions.GetExtension(e.ExtensionId).ToUpperInvariant() + " File");
        string mod = e.ModifiedUtcTicks > 0 ? new DateTime(e.ModifiedUtcTicks, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm") : "—";
        string marker = "normal";
        int? opId = null;
        if (markerMap.TryGetValue(name, out var pm) && pm.Marker == PendingItemMarker.QueuedDelete)
        {
            marker = "queued-delete";
            opId = (int)pm.OperationId;
        }
        rows.Add(new DemoFileRow(name, e.IsDirectory, e.Size, type, mod, marker, opId));
    }

    foreach (var pm in markers)
    {
        if (pm.Marker is PendingItemMarker.QueuedArrival or PendingItemMarker.Arriving)
        {
            bool isQueued = pm.Marker == PendingItemMarker.QueuedArrival;
            rows.Add(new DemoFileRow(pm.Name, false, 0, isQueued ? "Queued arrival" : "Arriving...", isQueued ? "Waiting in queue" : "In progress", isQueued ? "queued-arrival" : "arriving", (int)pm.OperationId));
        }
    }

    var sampleDrives = new DriveModel[]
    {
        new('C', @"C:\", "Windows", "NTFS", 931UL * 1_073_741_824, 384UL * 1_073_741_824, DriveKind.Fixed),
        new('D', @"D:\", "1TB_SSD", "NTFS", 931UL * 1_073_741_824, 15UL * 1_073_741_824, DriveKind.Fixed),
        new('E', @"E:\", "Archive", "NTFS", 3726UL * 1_073_741_824, 1412UL * 1_073_741_824, DriveKind.External),
        new('Z', @"Z:\", "NAS", "SMB", 12288UL * 1_073_741_824, 6144UL * 1_073_741_824, DriveKind.Network),
    };
    var drives = sampleDrives.Select(d =>
    {
        ulong used = d.TotalBytes >= d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
        double usedPct = d.TotalBytes > 0 ? Math.Round((double)used / d.TotalBytes * 100.0, 1) : 0;
        string spaceText = DriveSpaceFormatter.FormatTreeDriveSpace(sampleDrives, d.RootPath, true, false) ?? "";
        return new DemoDriveCard(d.Letter.ToString(), d.Label, d.FileSystem, d.Kind.ToString(), usedPct, spaceText);
    }).ToList();

    return Results.Json(new { engine = "SharpExplorer.Core (FolderCatalog + NameKeys + CompiledFilter + OperationQueue + DriveSpaceFormatter)", items = rows, drives }, jsonOpts);
});

// Interactive Demo: Real SharpExplorer.Core AddressBarEngine
app.MapPost("/api/demo/address", (AddressDemoRequest req) =>
{
    var visited = new FolderVisit[]
    {
        new(@"\\nas.protek.dk\software\Install", 300, 6),
        new(@"\\nas.protek.dk\software\Tools", 250, 3),
        new(@"\\nas.protek.dk\media\Photos\2026", 190, 4),
        new(@"C:\Users\Demo\Documents\Specs", 400, 8),
        new(@"D:\dev\github.com\SharpExplorer", 500, 12),
    };
    var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["work"] = @"C:\Users\Demo\Work" };
    var shares = new[] { @"\\nas.protek.dk\software", @"\\nas.protek.dk\media", @"\\nas.protek.dk\backups" };

    string raw = (req.Input ?? "").Trim();
    var historySugs = AddressBarEngine.SuggestPrefixes(visited, raw, AddressBarEngine.MaxSuggestions);
    var liveSugs = raw.Replace('/', '\\').StartsWith(@"\\nas.protek.dk\", StringComparison.OrdinalIgnoreCase)
        ? shares.Where(s => s.StartsWith(raw.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase)).ToList()
        : new List<string>();
    var merged = AddressBarEngine.MergeSuggestions(historySugs, liveSugs, AddressBarEngine.MaxSuggestions);

    var res = AddressBarEngine.ClassifyInput(raw, aliases, fromCompletion: false, pickerOpen: false, addressCommandsEnabled: true, hasOpenDirectory: true);
    var historySet = new HashSet<string>(historySugs, StringComparer.OrdinalIgnoreCase);

    var ranked = merged.Select(p => new { Path = p, Kind = historySet.Contains(p) ? "History / Next Segment" : "Live Share (no auth prompt)" }).ToList();
    string classification = $"{res.Kind} (CanProbeFileOrCommand={res.CanProbeFileOrCommand})";
    return Results.Json(new { normalized = res.NormalizedPath, classification, suggestions = ranked }, jsonOpts);
});

// Interactive Demo: Real SharpExplorer.Core OperationQueue
app.MapPost("/api/demo/queue", (QueueDemoRequest req) =>
{
    lock (demoQueueLock)
    {
        switch ((req.Action ?? "list").ToLowerInvariant())
        {
            case "toggle-serial":
                demoQueue.QueueFileOps = !demoQueue.QueueFileOps;
                break;
            case "enqueue":
            {
                var kind = string.Equals(req.Kind, "Delete", StringComparison.OrdinalIgnoreCase) ? OpKind.Delete : OpKind.Copy;
                var name = string.IsNullOrWhiteSpace(req.Name)
                    ? (kind == OpKind.Delete ? "old-backup.zip" : $"Bundle-{demoQueue.Operations.Count + 1}.iso")
                    : req.Name;
                if (kind == OpKind.Delete)
                    demoQueue.Enqueue(OpKind.Delete, name, [Path.Combine(@"D:\Archive", name)]);
                else
                    demoQueue.Enqueue(OpKind.Copy, name, [Path.Combine(@"C:\Source", name)], @"D:\Archive");
                break;
            }
            case "run-now":
                if (req.Id is { } rid) demoQueue.RunNow((ulong)rid);
                break;
            case "cancel":
                if (req.Id is { } cid) demoQueue.Cancel((ulong)cid);
                break;
            case "complete-active":
            {
                var active = demoQueue.Operations.FirstOrDefault(o => o.Phase == OpPhase.Running);
                if (active is not null) demoQueue.Complete(active.Id, succeeded: true);
                break;
            }
            case "clear-finished":
                demoQueue.ClearFinished();
                break;
        }

        var ops = demoQueue.Operations.Select(o => new DemoOp(
            (int)o.Id,
            o.Kind.ToString(),
            o.Title,
            o.Sources.FirstOrDefault() ?? "",
            o.DestinationDirectory ?? "",
            o.Phase.ToString(),
            o.Phase == OpPhase.Done ? 100 : (o.Phase == OpPhase.Running ? 45 : 0),
            o.Paused,
            o.StartedUtc ?? o.CreatedUtc)).ToList();

        return Results.Json(new { queueFileOps = demoQueue.QueueFileOps, ops }, jsonOpts);
    }
});

// Interactive Demo: Real SharpExplorer.Core BulkRenamePlanner (two-phase swap + validation)
app.MapPost("/api/demo/bulk-rename", (BulkRenameDemoRequest req) =>
{
    var sampleDate = new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero);
    var sampleItems = new BulkRenameInput[]
    {
        new(@"D:\Demo\IMG_001.jpg", sampleDate, sampleDate.AddDays(-2), false),
        new(@"D:\Demo\IMG_002.jpg", sampleDate.AddHours(1), sampleDate.AddDays(-2), false),
        new(@"D:\Demo\report-2.pdf", sampleDate.AddDays(1), sampleDate.AddDays(-1), false),
        new(@"D:\Demo\report-10.pdf", sampleDate.AddDays(2), sampleDate.AddDays(-1), false),
        new(@"D:\Demo\notes draft.md", sampleDate.AddDays(3), sampleDate, false),
        new(@"D:\Demo\CON_backup.txt", sampleDate.AddDays(4), sampleDate, false),
    };

    var caseMode = (req.CaseMode ?? "unchanged").ToLowerInvariant() switch
    {
        "lower" => RenameCaseMode.Lower,
        "upper" => RenameCaseMode.Upper,
        "title" => RenameCaseMode.Title,
        _ => RenameCaseMode.Unchanged,
    };

    var opts = new BulkRenameOptions(
        Find: string.IsNullOrEmpty(req.Find) ? null : req.Find,
        Replace: req.Replace,
        UseRegex: req.UseRegex,
        Pattern: string.IsNullOrEmpty(req.Pattern) ? null : req.Pattern,
        Prefix: string.IsNullOrEmpty(req.Prefix) ? null : req.Prefix,
        Suffix: string.IsNullOrEmpty(req.Suffix) ? null : req.Suffix,
        CaseMode: caseMode,
        IncludeExtension: req.IncludeExtension,
        StartIndex: req.StartIndex <= 0 ? 1 : req.StartIndex);

    var plan = BulkRenamePlanner.Plan(sampleItems, opts, new DateTimeOffset(2026, 12, 25, 16, 0, 0, TimeSpan.Zero));
    var steps = plan.Steps.Select(s => new
    {
        Source = Path.GetFileName(s.SourcePath),
        Temp = Path.GetFileName(s.TempPath),
        Final = Path.GetFileName(s.FinalPath),
        Error = s.ValidationError
    }).ToList();

    return Results.Json(new
    {
        engine = "SharpExplorer.Core (BulkRenamePlanner · two-phase swap)",
        hasErrors = plan.HasErrors,
        steps
    }, jsonOpts);
});

app.Run();

string FindPortalDir()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    if (File.Exists(Path.Combine(dir.FullName, "SharpExplorer.ReviewPortal.csproj")))
        return dir.FullName;
    var sub = Path.Combine(dir.FullName, "tools", "ReviewPortal");
    if (Directory.Exists(sub))
        return sub;
    var walk = new DirectoryInfo(AppContext.BaseDirectory);
    while (walk is not null)
    {
        if (File.Exists(Path.Combine(walk.FullName, "SharpExplorer.ReviewPortal.csproj")))
            return walk.FullName;
        walk = walk.Parent;
    }
    return Directory.GetCurrentDirectory();
}

async Task EnsureInitialStateAsync()
{
    await stateLock.WaitAsync();
    try
    {
        if (File.Exists(statePath))
        {
            await EnrichStateWithVisualQuestionsUnsafeAsync();
            return;
        }
        var initial = new PortalState
        {
            ProjectName = "SharpExplorer",
            CurrentMilestone = "Milestone 0 — Review Portal",
            CurrentTask = "Launching live Review Portal & preparing Milestone 1 scaffold",
            LastUpdatedUtc = DateTimeOffset.UtcNow,
            Milestones =
            [
                new() { Id = "M0", Title = "Milestone 0 — Interactive Review & Demo Portal", Status = "done", Summary = "Local web dashboard on port 5088 with live progress, interactive sandbox, non-blocking questions, and reviewer comments." },
                new() { Id = "M1", Title = "Milestone 1 — Foundation & Walking Skeleton", Status = "in_progress", Summary = "Solution scaffold, SharpExplorer.Core (Entry/NameArena/NameKeys/Filter/Address/Queue/Rename/Settings), Windows FindFirstFileExW + NetShareEnum, Posix baseline, Avalonia 11 FileCanvas app, NativeAOT check." },
                new() { Id = "M2", Title = "Milestone 2 — File Ops, Serial Queue, Journaling & Smart Rename", Status = "pending", Summary = "Adaptive copy/move engine, verification, blocked-mkdir whole-folder shell fallback, journaling/resume, Status Center + pending list overlays, Undo/Redo, Folder Rename Merge, Address Bar file/cmd runner." },
                new() { Id = "M3", Title = "Milestone 3 — Dual Pane, Fast Delete/Recycle, STA Shell & Grid/Thumbs", Status = "pending", Summary = "Dual-pane split (F5/F6), NTFS $R/$I fast-recycle + parallel delete, 5 STA lanes (menus/right-drag/clipboard), In Use dialog, incremental watcher, Grid/Columns/thumbnails/12 GroupBy modes." },
                new() { Id = "M4", Title = "Milestone 4 — Archives, Bulk Rename, Quick Preview & Tags", Status = "pending", Summary = "Browsable archive VFS, two-phase Bulk Rename & inline multi-rename, Spacebar Quick Preview + preview pane, Tags/Pins/@alias, Windows 11 Mica/Acrylic." },
                new() { Id = "M5", Title = "Milestone 5 — Utilities, Posix Parity, Benchmarks & NativeAOT Release", Status = "pending", Summary = "Priority utilities, Posix parity, BenchmarkDotNet suite vs Explorer, final NativeAOT package." },
            ],
            Health = new HealthChecks
            {
                Build = new CheckStatus { Status = "pending", Detail = "Awaiting Milestone 1 scaffold" },
                Tests = new CheckStatus { Status = "pending", Detail = "Awaiting Milestone 1 tests" },
                AllocBudget = new CheckStatus { Status = "pending", Detail = "GC allocation assertions pending" },
                UiCapture = new CheckStatus { Status = "pending", Detail = "Awaiting Avalonia app capture" },
                NativeAot = new CheckStatus { Status = "pending", Detail = "Awaiting Milestone 1 AOT publish" },
            },
            Questions = BuildDefaultQuestions(),
            Activity =
            [
                new() { Utc = DateTimeOffset.UtcNow, Kind = "agent", Message = "Review Portal initialized on http://localhost:5088 with visual decision context." }
            ]
        };
        await WriteStateUnsafeAsync(initial);
    }
    finally
    {
        stateLock.Release();
    }
}

async Task EnrichStateWithVisualQuestionsUnsafeAsync()
{
    var state = await ReadStateUnsafeAsync();
    var defaults = BuildDefaultQuestions();
    bool changed = false;

    foreach (var def in defaults)
    {
        var existing = state.Questions.FirstOrDefault(q => string.Equals(q.Id, def.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            state.Questions.Add(def);
            changed = true;
            continue;
        }

        if (string.IsNullOrWhiteSpace(existing.ScreenshotUrl) && !string.IsNullOrWhiteSpace(def.ScreenshotUrl))
        {
            existing.ScreenshotUrl = def.ScreenshotUrl;
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(existing.ScreenshotCaption) && !string.IsNullOrWhiteSpace(def.ScreenshotCaption))
        {
            existing.ScreenshotCaption = def.ScreenshotCaption;
            changed = true;
        }
        if ((existing.ReferenceCaptures is null || existing.ReferenceCaptures.Count == 0) && def.ReferenceCaptures is { Count: > 0 })
        {
            existing.ReferenceCaptures = def.ReferenceCaptures;
            changed = true;
        }
        if ((existing.VisualOptions is null || existing.VisualOptions.Count == 0) && def.VisualOptions is { Count: > 0 })
        {
            existing.VisualOptions = def.VisualOptions;
            existing.Options = def.Options;
            changed = true;
        }
        if (def.AllowMultiple && !existing.AllowMultiple)
        {
            existing.AllowMultiple = true;
            existing.Context = def.Context;
            changed = true;
        }
    }

    if (changed)
    {
        state.LastUpdatedUtc = DateTimeOffset.UtcNow;
        await WriteStateUnsafeAsync(state);
    }
}

static List<QuestionItem> BuildDefaultQuestions()
{
    var now = DateTimeOffset.UtcNow;
    return
    [
        new()
        {
            Id = "q-theme-accent",
            Title = "Default Accent Color & Visual Density",
            Context = "SharpExplorer uses its own original Avalonia visual identity (not rustyfiles' styling). Compare the real desktop screenshots below to pick your preferred default accent color and Details row density.",
            ActiveDefault = "Steel Blue accent (#2563EB / #60A5FA) + Compact 28px Details rows",
            ScreenshotUrl = "/captures/q-accent-steel-28.png",
            ScreenshotCaption = "Current default: Steel Blue accent (#60A5FA) with compact 28px Details rows.",
            ReferenceCaptures =
            [
                new() { Label = "Current Dark Theme · 28px", Url = "/captures/m1-details-dark.png", Caption = "Full desktop view in Dark theme with Steel Blue accent and 28px compact rows." },
                new() { Label = "Current Light Theme · 28px", Url = "/captures/m1-details-light.png", Caption = "Full desktop view in Light theme with Steel Blue accent and 28px compact rows." }
            ],
            Options =
            [
                "Steel Blue accent + Compact 28px rows (Active Default)",
                "Follow Windows OS accent color + Compact 28px rows",
                "Follow Windows OS accent color + Comfortable 34px rows",
                "Neutral Monochrome accent + Compact 28px rows"
            ],
            VisualOptions =
            [
                new()
                {
                    Value = "Steel Blue accent + Compact 28px rows (Active Default)",
                    Title = "Steel Blue + Compact 28px",
                    Subtitle = "Crisp slate/steel-blue identity with high row density.",
                    Badge = "Active Default",
                    ImageUrl = "/captures/q-accent-steel-28.png",
                    Swatches = ["#2563EB", "#60A5FA", "#1D3557"],
                    RowHeightPx = 28,
                    Tradeoff = "High density (~22 rows visible), crisp steel-blue identity"
                },
                new()
                {
                    Value = "Follow Windows OS accent color + Compact 28px rows",
                    Title = "Windows OS Accent + Compact 28px",
                    Subtitle = "Sample shown with Teal OS accent; respects system theme.",
                    Badge = "OS Native",
                    ImageUrl = "/captures/q-accent-os-28.png",
                    Swatches = ["#0D9488", "#14B8A6", "#133A3B"],
                    RowHeightPx = 28,
                    Tradeoff = "Matches Windows personalization automatically; compact density"
                },
                new()
                {
                    Value = "Follow Windows OS accent color + Comfortable 34px rows",
                    Title = "Windows OS Accent + Comfortable 34px",
                    Subtitle = "Taller rows for extra breathing room and easier clicking.",
                    Badge = "Airy Spacing",
                    ImageUrl = "/captures/q-accent-os-34.png",
                    Swatches = ["#0D9488", "#14B8A6", "#133A3B"],
                    RowHeightPx = 34,
                    Tradeoff = "More breathing room & touch-friendly rows (~18 rows visible)"
                },
                new()
                {
                    Value = "Neutral Monochrome accent + Compact 28px rows",
                    Title = "Neutral Monochrome + Compact 28px",
                    Subtitle = "Low-saturation slate chrome for distraction-free browsing.",
                    Badge = "Minimalist",
                    ImageUrl = "/captures/q-accent-mono-28.png",
                    Swatches = ["#475569", "#94A3B8", "#27303D"],
                    RowHeightPx = 28,
                    Tradeoff = "Ultra-quiet chrome that lets file thumbnails and content pop"
                }
            ],
            Status = "open",
            CreatedAtUtc = now
        },
        new()
        {
            Id = "q-pending-overlays",
            Title = "Pending Queue Row Style in File List",
            Context = "When file operations wait in the serial FIFO queue, SharpExplorer marks affected items right inside the file list. Choose how strongly queued deletes and queued arrivals should stand out visually.",
            ActiveDefault = "Full-row red tint + clock for queued delete & grey ghost row + clock for queued arrival",
            ScreenshotUrl = "/captures/m2-status-center.png",
            ScreenshotCaption = "Current implementation showing full-row red tint for queued delete, blue tint for active arrival, and grey ghost row for queued arrival.",
            ReferenceCaptures =
            [
                new() { Label = "Details View + Status Center", Url = "/captures/m2-status-center.png", Caption = "Pending overlays alongside the Status Center flyout." },
                new() { Label = "Grid Tiles View Overlays", Url = "/captures/m3-grid-tiles.png", Caption = "How queued delete/arrival overlays currently look in Grid Tiles mode." }
            ],
            Options =
            [
                "Full-row red tint + clock for queued delete & grey ghost row + clock for queued arrival",
                "Subtle left color stripe + right status pill only",
                "Status Center flyout only, minimal clock icon in file list"
            ],
            VisualOptions =
            [
                new()
                {
                    Value = "Full-row red tint + clock for queued delete & grey ghost row + clock for queued arrival",
                    Title = "Full-Row Tint + Clock Icons",
                    Subtitle = "Red tint on queued deletes, faded ghost row on arrivals.",
                    Badge = "Active Default",
                    MockupKind = "queue-tint-clock",
                    Tradeoff = "Impossible to miss queued deletes before they run"
                },
                new()
                {
                    Value = "Subtle left color stripe + right status pill only",
                    Title = "Left Stripe + Status Pill",
                    Subtitle = "Clean neutral row background with sharp edge indicator.",
                    Badge = "Subtle",
                    MockupKind = "queue-stripe-pill",
                    Tradeoff = "Cleaner row background while keeping clear status badges"
                },
                new()
                {
                    Value = "Status Center flyout only, minimal clock icon in file list",
                    Title = "Minimal Clock Icon Only",
                    Subtitle = "Rely on the Status Center panel for full transfer details.",
                    Badge = "Minimal",
                    MockupKind = "queue-minimal-icon",
                    Tradeoff = "Zero row-background noise in busy folders"
                }
            ],
            Status = "open",
            CreatedAtUtc = now
        },
        new()
        {
            Id = "q-dual-pane-default",
            Title = "Dual-Pane & Keyboard Ergonomics",
            Context = "Dual-pane split view is already wired with F3 toggle and F5/F6 copy/move between panes. Decide the default startup layout and keyboard behavior.",
            ActiveDefault = "Single-pane start + F3 toggle + F5/F6 active when split",
            ScreenshotUrl = "/captures/m3-dual-pane.png",
            ScreenshotCaption = "Current Dual-Pane split view showing primary and secondary Skia FileCanvas panels side by side.",
            ReferenceCaptures =
            [
                new() { Label = "Current Dual-Pane Split View", Url = "/captures/m3-dual-pane.png", Caption = "F3 toggles split view; F5 copies and F6 moves between panes." }
            ],
            Options =
            [
                "Single-pane start + F3 toggle + F5/F6 active when split",
                "Total Commander ergonomics (TcKeys enabled: Tab switches panes, F5/F6 confirm dialogs)",
                "Auto-open Dual Pane on wide monitors (>= 1600px)"
            ],
            VisualOptions =
            [
                new()
                {
                    Value = "Single-pane start + F3 toggle + F5/F6 active when split",
                    Title = "Single-Pane + F3 Toggle",
                    Subtitle = "Starts clean and focused; split on demand with F3.",
                    Badge = "Active Default",
                    MockupKind = "layout-single-f3",
                    Tradeoff = "Familiar Explorer startup with instant dual-pane on demand"
                },
                new()
                {
                    Value = "Total Commander ergonomics (TcKeys enabled: Tab switches panes, F5/F6 confirm dialogs)",
                    Title = "Total Commander Mode",
                    Subtitle = "Dual pane focus with Tab switching & F5/F6 confirm prompts.",
                    Badge = "Power User",
                    MockupKind = "layout-tc-mode",
                    Tradeoff = "Optimized for two-handed keyboard file management"
                },
                new()
                {
                    Value = "Auto-open Dual Pane on wide monitors (>= 1600px)",
                    Title = "Auto-Split on Wide Screens",
                    Subtitle = "Automatically opens second pane at 1600px+ window width.",
                    Badge = "Ultrawide",
                    MockupKind = "layout-auto-wide",
                    Tradeoff = "Uses horizontal space automatically without pressing F3"
                }
            ],
            Status = "open",
            CreatedAtUtc = now
        },
        new()
        {
            Id = "q-m5-utilities",
            Title = "Milestone 5 Optional Utilities Priority",
            Context = "Milestone 5 lists optional utilities (FTP/SFTP, disk usage treemap, duplicate finder, file compare, checksum hashing, shelf/drop-stack, ACL editor, Git status badges). Select any combination of utilities you want prioritized:",
            AllowMultiple = true,
            ActiveDefault = "Checksum hashing + File/Folder compare + Git status badges first",
            ScreenshotUrl = "/captures/m4-quick-preview.png",
            ScreenshotCaption = "Current built-in power-tool overlay style (Quick Preview, SHA-256 verification badge).",
            ReferenceCaptures =
            [
                new() { Label = "Built-In Power Tool Overlay", Url = "/captures/m4-quick-preview.png", Caption = "Existing Quick Preview panel showing how integrated utilities appear." }
            ],
            Options =
            [
                "Checksum hashing + Compare + Git badges (Active Default)",
                "Disk usage treemap + Duplicate finder first",
                "FTP/SFTP remote browsing first",
                "Keep Milestone 5 minimal (Benchmarks + Posix + Release only)"
            ],
            VisualOptions =
            [
                new()
                {
                    Value = "Checksum hashing + Compare + Git badges (Active Default)",
                    Title = "Dev Suite: Hash + Compare + Git",
                    Subtitle = "Inline Git badges, SHA-256 verification & diff view.",
                    Badge = "Active Default",
                    MockupKind = "util-dev-suite",
                    Tradeoff = "Best daily workflow for developers & file verification"
                },
                new()
                {
                    Value = "Disk usage treemap + Duplicate finder first",
                    Title = "Storage: Treemap + Duplicates",
                    Subtitle = "Visual space breakdown and duplicate hash grouping.",
                    Badge = "Storage Cleanup",
                    MockupKind = "util-storage",
                    Tradeoff = "Visualizes large folders & reclaims wasted disk space"
                },
                new()
                {
                    Value = "FTP/SFTP remote browsing first",
                    Title = "Remote: FTP / SFTP Tabs",
                    Subtitle = "Browse servers inside tabs and queue transfers via FIFO.",
                    Badge = "Remote Ops",
                    MockupKind = "util-sftp",
                    Tradeoff = "Browse & queue remote transfers inside the same tabs"
                },
                new()
                {
                    Value = "Keep Milestone 5 minimal (Benchmarks + Posix + Release only)",
                    Title = "Minimal: Speed & NativeAOT Only",
                    Subtitle = "Skip extra utilities; maximize startup speed & small binary.",
                    Badge = "Lean Binary",
                    MockupKind = "util-minimal",
                    Tradeoff = "Smallest NativeAOT footprint, focus on raw speed & stability"
                }
            ],
            Status = "open",
            CreatedAtUtc = now
        }
    ];
}

async Task<PortalState> ReadStateUnsafeAsync()
{
    if (!File.Exists(statePath)) return new PortalState();
    var text = await File.ReadAllTextAsync(statePath);
    return JsonSerializer.Deserialize<PortalState>(text, jsonOpts) ?? new PortalState();
}

async Task WriteStateUnsafeAsync(PortalState state)
{
    var tmp = statePath + ".tmp";
    var json = JsonSerializer.Serialize(state, jsonOpts);
    await File.WriteAllTextAsync(tmp, json);
    File.Move(tmp, statePath, overwrite: true);
}

sealed class PortalState
{
    public string ProjectName { get; set; } = "SharpExplorer";
    public string CurrentMilestone { get; set; } = "";
    public string CurrentTask { get; set; } = "";
    public DateTimeOffset LastUpdatedUtc { get; set; }
    public string? CaptureVersion { get; set; }
    public List<MilestoneItem> Milestones { get; set; } = [];
    public HealthChecks Health { get; set; } = new();
    public List<CommitItem> Commits { get; set; } = [];
    public List<CaptureItem> Captures { get; set; } = [];
    public List<BenchmarkRow> Benchmarks { get; set; } = [];
    public string? VerificationLog { get; set; }
    public List<QuestionItem> Questions { get; set; } = [];
    public List<CommentItem> Comments { get; set; } = [];
    public List<ActivityItem> Activity { get; set; } = [];
}

sealed class MilestoneItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string Summary { get; set; } = "";
}

sealed class HealthChecks
{
    public CheckStatus Build { get; set; } = new();
    public CheckStatus Tests { get; set; } = new();
    public CheckStatus AllocBudget { get; set; } = new();
    public CheckStatus UiCapture { get; set; } = new();
    public CheckStatus NativeAot { get; set; } = new();
}

sealed class CheckStatus
{
    public string Status { get; set; } = "pending";
    public string Detail { get; set; } = "";
}

sealed class CommitItem
{
    public string Sha { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTimeOffset Utc { get; set; }
}

sealed class BenchmarkRow
{
    public string Metric { get; set; } = "";
    public string Result { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Status { get; set; } = "pass";
}

sealed class CaptureItem
{
    public string Id { get; set; } = "";
    public string File { get; set; } = "";
    public string Title { get; set; } = "";
    public string Caption { get; set; } = "";
    public string Milestone { get; set; } = "";
    public DateTimeOffset CapturedAtUtc { get; set; }
}

sealed class QuestionItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Context { get; set; } = "";
    public string ActiveDefault { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public string? ScreenshotUrl { get; set; }
    public string? ScreenshotCaption { get; set; }
    public List<QuestionVisualRef>? ReferenceCaptures { get; set; }
    public List<QuestionVisualOption>? VisualOptions { get; set; }
    public bool AllowMultiple { get; set; }
    public string Status { get; set; } = "open";
    public string? UserAnswer { get; set; }
    public List<string>? UserAnswers { get; set; }
    public string? AgentNote { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? AnsweredAtUtc { get; set; }
}

sealed class QuestionVisualRef
{
    public string Label { get; set; } = "";
    public string Url { get; set; } = "";
    public string Caption { get; set; } = "";
}

sealed class QuestionVisualOption
{
    public string Value { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string? Badge { get; set; }
    public string? ImageUrl { get; set; }
    public List<string>? Swatches { get; set; }
    public int? RowHeightPx { get; set; }
    public string? MockupKind { get; set; }
    public string? Tradeoff { get; set; }
}

sealed class CommentItem
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Scope { get; set; } = "general";
    public string? Target { get; set; }
    public string Status { get; set; } = "new";
    public string? AgentReply { get; set; }
    public string? CommitSha { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

sealed class ActivityItem
{
    public DateTimeOffset Utc { get; set; }
    public string Kind { get; set; } = "agent";
    public string Message { get; set; } = "";
}

sealed record AnswerRequest(string? Answer, List<string>? SelectedOptions = null);
sealed record CommentRequest(string Text, string? Scope, string? Target);
sealed record ExplorerDemoRequest(string? Filter, string? SortBy, bool Descending);
sealed record AddressDemoRequest(string? Input);
sealed record QueueDemoRequest(string? Action, int? Id, string? Kind, string? Name);
sealed record BulkRenameDemoRequest(string? Pattern, string? Find, string? Replace, bool UseRegex, string? Prefix, string? Suffix, string? CaseMode, bool IncludeExtension, int StartIndex);
sealed record DemoFileRow(string Name, bool IsDir, long Size, string Type, string Modified, string Marker, int? OpId);
sealed record DemoDriveCard(string Letter, string Label, string FileSystem, string Kind, double UsedPct, string SpaceText);
sealed record DemoOp(int Id, string Kind, string Name, string Source, string Dest, string Phase, int Percent, bool Paused, DateTimeOffset StartedUtc);

sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();
    public int Compare(string? a, string? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return -1;
        if (b is null) return 1;
        int ia = 0, ib = 0;
        while (ia < a.Length && ib < b.Length)
        {
            if (char.IsDigit(a[ia]) && char.IsDigit(b[ib]))
            {
                long na = 0, nb = 0;
                while (ia < a.Length && char.IsDigit(a[ia])) na = na * 10 + (a[ia++] - '0');
                while (ib < b.Length && char.IsDigit(b[ib])) nb = nb * 10 + (b[ib++] - '0');
                int cmp = na.CompareTo(nb);
                if (cmp != 0) return cmp;
            }
            else
            {
                int cmp = char.ToLowerInvariant(a[ia++]).CompareTo(char.ToLowerInvariant(b[ib++]));
                if (cmp != 0) return cmp;
            }
        }
        return a.Length.CompareTo(b.Length);
    }
}
