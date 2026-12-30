using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using SharpExplorer.Core.Operations;
using SharpExplorer.Platform.Windows;

namespace SharpExplorer.App.Services;

/// <summary>
/// Headless elevated worker host started via `SharpExplorer.exe --elevated-worker ...` (`Verb = "runas"`).
/// Listens on a user-scoped named pipe secured with a 256-bit one-time token and executes structured
/// Copy/Move/Delete operations with Administrator privileges.
/// </summary>
public static class AdminWorkerHost
{
    public const string ArgFlag = "--elevated-worker";

    private sealed class ActiveJob
    {
        public CancellationTokenSource Cts { get; } = new();
        public volatile bool Paused;
        public ReadOnlyPolicy ReadOnlyMode = ReadOnlyPolicy.RemoveAttribute;
        public TaskCompletionSource<(bool Proceed, ConflictResolutionPolicy? Policy)>? ConflictTcs;
    }

    public static bool HasWorkerFlag(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], ArgFlag, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static async Task<int> RunAsync(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            return 1;

        string? pipeName = GetArg(args, "--pipe");
        string? token = GetArg(args, "--token");
        string? clientSid = GetArg(args, "--client-sid");
        string? parentPidStr = GetArg(args, "--parent-pid");

        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token) || !int.TryParse(parentPidStr, out int parentPid) || parentPid <= 0)
            return 2;

        using var shutdownCts = new CancellationTokenSource();
        var parentMonitor = MonitorParentExitAsync(parentPid, shutdownCts);

        try
        {
            using var pipe = CreateSecuredPipe(pipeName, clientSid);
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token))
            {
                connectCts.CancelAfter(TimeSpan.FromSeconds(30));
                await pipe.WaitForConnectionAsync(connectCts.Token).ConfigureAwait(false);
            }

            using var reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), bufferSize: 8192, leaveOpen: true) { AutoFlush = true };
            using var writeLock = new SemaphoreSlim(1, 1);

            async Task SendAsync(AdminWorkerEvent ev)
            {
                if (!pipe.IsConnected) return;
                string line = AdminWorkerSerializer.SerializeEvent(ev);
                await writeLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (pipe.IsConnected)
                        await writer.WriteLineAsync(line).ConfigureAwait(false);
                }
                catch
                {
                    // Pipe disconnected
                }
                finally
                {
                    writeLock.Release();
                }
            }

            // Authenticate first message with constant-time comparison
            string? helloLine;
            using (var helloCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token))
            {
                helloCts.CancelAfter(TimeSpan.FromSeconds(15));
                helloLine = await reader.ReadLineAsync(helloCts.Token).ConfigureAwait(false);
            }

            var hello = helloLine is null ? null : AdminWorkerSerializer.DeserializeCommand(helloLine);
            if (hello is null || !string.Equals(hello.Type, AdminWorkerCommand.TypeHello, StringComparison.Ordinal) || !TokensEqual(hello.Token, token))
            {
                await SendAsync(new AdminWorkerEvent { Type = AdminWorkerEvent.TypeRejected, Message = "Invalid token." }).ConfigureAwait(false);
                return 3;
            }

            await SendAsync(new AdminWorkerEvent { Type = AdminWorkerEvent.TypeReady, WorkerPid = Environment.ProcessId }).ConfigureAwait(false);

            var activeJobs = new ConcurrentDictionary<ulong, ActiveJob>();
            var runningTasks = new ConcurrentDictionary<ulong, Task>();
            var copyEngine = new FastCopyEngine();

            while (!shutdownCts.IsCancellationRequested && pipe.IsConnected)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(shutdownCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                if (line is null)
                    break;

                AdminWorkerCommand? cmd;
                try
                {
                    cmd = AdminWorkerSerializer.DeserializeCommand(line);
                }
                catch
                {
                    continue;
                }
                if (cmd is null)
                    continue;

                switch (cmd.Type)
                {
                    case AdminWorkerCommand.TypeCopyOrMove:
                    {
                        var job = new ActiveJob { ReadOnlyMode = cmd.ReadOnlyMode };
                        activeJobs[cmd.OpId] = job;
                        var task = Task.Run(async () =>
                        {
                            try
                            {
                                await ExecuteTransferAsync(copyEngine, cmd, job, SendAsync).ConfigureAwait(false);
                            }
                            finally
                            {
                                activeJobs.TryRemove(cmd.OpId, out _);
                                runningTasks.TryRemove(cmd.OpId, out _);
                                job.Cts.Dispose();
                            }
                        });
                        runningTasks[cmd.OpId] = task;
                        break;
                    }
                    case AdminWorkerCommand.TypeDeletePermanent:
                    {
                        var job = new ActiveJob();
                        activeJobs[cmd.OpId] = job;
                        var task = Task.Run(async () =>
                        {
                            try
                            {
                                await ExecuteDeleteAsync(cmd, job, SendAsync).ConfigureAwait(false);
                            }
                            finally
                            {
                                activeJobs.TryRemove(cmd.OpId, out _);
                                runningTasks.TryRemove(cmd.OpId, out _);
                                job.Cts.Dispose();
                            }
                        });
                        runningTasks[cmd.OpId] = task;
                        break;
                    }
                    case AdminWorkerCommand.TypeResolveConflicts:
                        if (activeJobs.TryGetValue(cmd.OpId, out var rj) && rj.ConflictTcs is { } ctcs)
                        {
                            var policy = cmd.ConflictRule.HasValue
                                ? new ConflictResolutionPolicy(cmd.ConflictRule.Value, cmd.VerifyConflictsWithSha256)
                                : null;
                            ctcs.TrySetResult((cmd.ProceedConflicts, policy));
                        }
                        break;
                    case AdminWorkerCommand.TypeSetPaused:
                        if (activeJobs.TryGetValue(cmd.OpId, out var pj))
                            pj.Paused = cmd.Paused;
                        break;
                    case AdminWorkerCommand.TypeCancel:
                        if (activeJobs.TryGetValue(cmd.OpId, out var cj))
                        {
                            cj.Cts.Cancel();
                            cj.ConflictTcs?.TrySetCanceled();
                        }
                        break;
                    case AdminWorkerCommand.TypeShutdown:
                        if (!cmd.WaitForCurrent)
                        {
                            foreach (var j in activeJobs.Values)
                            {
                                j.Cts.Cancel();
                                j.ConflictTcs?.TrySetCanceled();
                            }
                        }
                        shutdownCts.Cancel();
                        break;
                }
            }

            if (runningTasks.Count > 0)
            {
                try
                {
                    await Task.WhenAll(runningTasks.Values).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort drain
                }
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch
        {
            return 4;
        }
        finally
        {
            shutdownCts.Cancel();
            try { await parentMonitor.ConfigureAwait(false); } catch { }
        }
    }

    private static async Task ExecuteTransferAsync(
        FastCopyEngine engine,
        AdminWorkerCommand cmd,
        ActiveJob job,
        Func<AdminWorkerEvent, Task> send)
    {
        if (string.IsNullOrWhiteSpace(cmd.DestinationDirectory))
        {
            await send(new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeCompleted,
                OpId = cmd.OpId,
                Succeeded = false,
                ErrorMessage = "Destination directory is missing."
            }).ConfigureAwait(false);
            return;
        }

        await send(new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeLog,
            OpId = cmd.OpId,
            Message = "Admin worker: scanning files…"
        }).ConfigureAwait(false);

        TransferPlan plan;
        string? fatal;
        List<string> blockedRead;
        try
        {
            plan = engine.BuildPlan(cmd.Kind, cmd.Sources, cmd.DestinationDirectory, out fatal, out blockedRead);
        }
        catch (Exception ex)
        {
            await send(new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeCompleted,
                OpId = cmd.OpId,
                Succeeded = false,
                FailedItems = [ex.Message],
                ErrorMessage = ex.Message
            }).ConfigureAwait(false);
            return;
        }

        if (fatal is not null)
        {
            await send(new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeCompleted,
                OpId = cmd.OpId,
                Succeeded = false,
                FailedItems = [fatal],
                ErrorMessage = fatal
            }).ConfigureAwait(false);
            return;
        }

        await send(new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeStats,
            OpId = cmd.OpId,
            BytesTotal = plan.TotalBytes,
            FilesTotal = plan.Jobs.Count,
            CurrentItem = plan.Jobs.Count > 0 ? Path.GetFileName(plan.Jobs[0].SourcePath) : ""
        }).ConfigureAwait(false);

        ConflictResolutionPolicy? conflictPolicy = cmd.ConflictRule.HasValue
            ? new ConflictResolutionPolicy(cmd.ConflictRule.Value, cmd.VerifyConflictsWithSha256)
            : null;
        if (conflictPolicy is null && plan.Conflicts.Count > 0)
        {
            var summary = TransferPlanner.SummarizeConflicts(plan.Conflicts);
            var tcs = new TaskCompletionSource<(bool Proceed, ConflictResolutionPolicy? Policy)>(TaskCreationOptions.RunContinuationsAsynchronously);
            job.ConflictTcs = tcs;
            await send(new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeNeedsConflicts,
                OpId = cmd.OpId,
                ConflictSummary = new AdminConflictSummaryDto(
                    summary.TotalCount,
                    summary.IdenticalCount,
                    summary.SourceNewerCount,
                    summary.SourceOlderCount,
                    summary.DifferentSizeCount,
                    summary.SingleFileName,
                    summary.SingleSourceSize,
                    summary.SingleDestinationSize,
                    summary.SingleSourceModifiedUtc?.UtcTicks,
                    summary.SingleDestinationModifiedUtc?.UtcTicks)
            }).ConfigureAwait(false);

            bool proceed;
            try
            {
                using var reg = job.Cts.Token.Register(() => tcs.TrySetCanceled());
                (proceed, conflictPolicy) = await tcs.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                proceed = false;
            }
            finally
            {
                job.ConflictTcs = null;
            }

            if (!proceed || job.Cts.IsCancellationRequested)
            {
                await send(new AdminWorkerEvent
                {
                    Type = AdminWorkerEvent.TypeCompleted,
                    OpId = cmd.OpId,
                    Succeeded = false,
                    Cancelled = true
                }).ConfigureAwait(false);
                return;
            }
        }

        long lastSentTick = 0;
        CopyExecutionResult res;
        try
        {
            res = engine.Execute(
                plan,
                new CopyExecutionOptions(
                    cmd.Kind,
                    cmd.Verify,
                    cmd.TargetDisk,
                    StripWslZoneIdentifier: cmd.StripWslZoneIdentifier,
                    JournalDirectory: cmd.JournalDirectory,
                    ReadOnlyMode: () => job.ReadOnlyMode),
                null,
                null,
                () => job.Paused,
                prog =>
                {
                    long now = Environment.TickCount64;
                    long prev = Interlocked.Read(ref lastSentTick);
                    bool done = prog.FilesDone >= prog.FilesTotal;
                    if (!done && (now - prev < 50 || Interlocked.CompareExchange(ref lastSentTick, now, prev) != prev))
                        return;

                    _ = send(new AdminWorkerEvent
                    {
                        Type = AdminWorkerEvent.TypeProgress,
                        OpId = cmd.OpId,
                        BytesDone = prog.BytesDone,
                        BytesTotal = prog.BytesTotal,
                        FilesDone = prog.FilesDone,
                        FilesTotal = prog.FilesTotal,
                        CurrentItem = prog.CurrentItem,
                        CurrentFileBytesDone = prog.CurrentFileBytesDone,
                        CurrentFileBytesTotal = prog.CurrentFileBytesTotal,
                        CurrentFileElapsedMs = prog.CurrentFileElapsedMs
                    });
                },
                job.Cts.Token,
                msg => _ = send(new AdminWorkerEvent { Type = AdminWorkerEvent.TypeLog, OpId = cmd.OpId, Message = $"[ADMIN] {msg}" }),
                conflictPolicy);

            if (res.Succeeded && cmd.RemoveEmptySourceAfter is not null && Directory.Exists(cmd.RemoveEmptySourceAfter) && !Directory.EnumerateFileSystemEntries(cmd.RemoveEmptySourceAfter).Any())
            {
                try { Directory.Delete(cmd.RemoveEmptySourceAfter); } catch { }
            }
        }
        catch (OperationCanceledException)
        {
            res = new CopyExecutionResult(false, true, 0, [], [], []);
        }
        catch (Exception ex)
        {
            res = new CopyExecutionResult(false, false, 0, [ex.Message], [], [], ex.Message);
        }

        var failedItems = new List<string>(res.FailedItems);
        foreach (var b in blockedRead)
            failedItems.Add($"{b}: Access denied even with Admin privileges.");

        bool succeeded = res.Succeeded && blockedRead.Count == 0;
        await send(new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeCompleted,
            OpId = cmd.OpId,
            Succeeded = succeeded,
            Cancelled = res.Cancelled,
            FilesCompleted = res.FilesCompleted,
            FailedItems = failedItems,
            CompletedPairs = res.CompletedPairs.Select(p => new AdminPairDto(p.From, p.To)).ToList(),
            ErrorMessage = succeeded ? null : (res.ErrorMessage ?? $"{failedItems.Count} item(s) failed.")
        }).ConfigureAwait(false);
    }

    private static async Task ExecuteDeleteAsync(
        AdminWorkerCommand cmd,
        ActiveJob job,
        Func<AdminWorkerEvent, Task> send)
    {
        await send(new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeLog,
            OpId = cmd.OpId,
            Message = $"Admin worker: deleting {cmd.Sources.Count} item(s)…"
        }).ConfigureAwait(false);

        DeleteExecutionResult res;
        try
        {
            res = FastDeleteEngine.DeletePermanentlyParallel(cmd.Sources, cancellationToken: job.Cts.Token);
        }
        catch (OperationCanceledException)
        {
            await send(new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeCompleted,
                OpId = cmd.OpId,
                Succeeded = false,
                Cancelled = true
            }).ConfigureAwait(false);
            return;
        }
        catch (Exception ex)
        {
            await send(new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeCompleted,
                OpId = cmd.OpId,
                Succeeded = false,
                FailedItems = [ex.Message],
                ErrorMessage = ex.Message
            }).ConfigureAwait(false);
            return;
        }

        var failed = new List<string>(res.FailedItems);
        foreach (var p in res.FallbackForShell)
            failed.Add($"{p}: Access denied even with Admin privileges.");

        bool ok = res.Succeeded && res.FallbackForShell.Count == 0;
        await send(new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeCompleted,
            OpId = cmd.OpId,
            Succeeded = ok,
            FilesCompleted = res.DeletedCount,
            FailedItems = failed,
            ErrorMessage = ok ? null : $"{failed.Count} item(s) failed."
        }).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows")]
    private static NamedPipeServerStream CreateSecuredPipe(string pipeName, string? clientSid)
    {
        var security = new PipeSecurity();
        var currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            security.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.FullControl, AccessControlType.Allow));
        }

        if (!string.IsNullOrWhiteSpace(clientSid))
        {
            try
            {
                var callerSid = new SecurityIdentifier(clientSid);
                if (currentUser is null || !callerSid.Equals(currentUser))
                    security.AddAccessRule(new PipeAccessRule(callerSid, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            }
            catch
            {
                // Ignore malformed SID
            }
        }

        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 8192,
            outBufferSize: 8192,
            security);
    }

    private static async Task MonitorParentExitAsync(int parentPid, CancellationTokenSource shutdownCts)
    {
        try
        {
            using var parent = Process.GetProcessById(parentPid);
            await parent.WaitForExitAsync(shutdownCts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Parent already exited or cancelled
        }
        finally
        {
            if (!shutdownCts.IsCancellationRequested)
                shutdownCts.Cancel();
        }
    }

    private static bool TokensEqual(string? provided, string expected)
    {
        if (string.IsNullOrEmpty(provided))
            return false;
        byte[] a = Encoding.UTF8.GetBytes(provided);
        byte[] b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string? GetArg(string[] args, string key)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
