using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using SharpExplorer.Core.Operations;

namespace SharpExplorer.App.Services;

public sealed record AdminJobCallbacks(
    Action<string>? OnLog,
    Action<long, int, string>? OnStats,
    Action<AdminWorkerEvent>? OnProgress,
    Action<AdminWorkerEvent>? OnCompleted,
    Func<AdminConflictSummaryDto, Task<(bool Proceed, ConflictResolutionPolicy Policy)>>? OnNeedsConflicts = null);

/// <summary>
/// Manages the lifecycle of the optional elevated Admin worker process (`--elevated-worker`)
/// and routes Copy/Move/Delete operations over a secured named pipe.
/// </summary>
public sealed class AdminWorkerClient : IDisposable
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<ulong, AdminJobCallbacks> _callbacks = new();
    private readonly ConcurrentDictionary<ulong, TaskCompletionSource<AdminWorkerEvent>> _waiters = new();

    private Process? _process;
    private NamedPipeClientStream? _pipe;
    private StreamWriter? _writer;
    private StreamReader? _reader;
    private CancellationTokenSource? _readCts;
    private Task? _readLoop;

    public AdminWorkerState State { get; private set; } = AdminWorkerState.Disabled;
    public int? WorkerPid { get; private set; }
    public string? LastError { get; private set; }
    public bool IsRunning => State == AdminWorkerState.Running && _pipe is { IsConnected: true };

    public event Action<AdminWorkerState>? StateChanged;

    public async Task<bool> EnableAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        lock (_stateLock)
        {
            if (State == AdminWorkerState.Running && _pipe is { IsConnected: true })
                return true;
            if (State == AdminWorkerState.Starting)
                return false;
            SetStateUnsafe(AdminWorkerState.Starting, null);
        }

        string pipeName = $"SharpExplorer.Admin.{Environment.ProcessId}.{Guid.NewGuid():N}";
        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            SetState(AdminWorkerState.Error, "Cannot determine executable path for Admin worker.");
            return false;
        }

        string clientSid = "";
        try
        {
            clientSid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        }
        catch
        {
            // Optional fallback
        }

        Process? proc = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"{AdminWorkerHost.ArgFlag} --parent-pid {Environment.ProcessId} --pipe {pipeName} --token {token} --client-sid {clientSid}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            proc = Process.Start(psi);
            if (proc is null)
            {
                SetState(AdminWorkerState.Error, "Failed to start Admin worker process.");
                return false;
            }

            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connectCts.CancelAfter(TimeSpan.FromSeconds(15));
                await pipe.ConnectAsync(connectCts.Token).ConfigureAwait(false);
            }

            var reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);
            var writer = new StreamWriter(pipe, new UTF8Encoding(false), bufferSize: 8192, leaveOpen: true) { AutoFlush = true };

            string helloJson = AdminWorkerSerializer.SerializeCommand(new AdminWorkerCommand
            {
                Type = AdminWorkerCommand.TypeHello,
                Token = token,
            });
            await writer.WriteLineAsync(helloJson).ConfigureAwait(false);

            string? readyLine;
            using (var readyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                readyCts.CancelAfter(TimeSpan.FromSeconds(10));
                readyLine = await reader.ReadLineAsync(readyCts.Token).ConfigureAwait(false);
            }

            var ready = readyLine is null ? null : AdminWorkerSerializer.DeserializeEvent(readyLine);
            if (ready is null || !string.Equals(ready.Type, AdminWorkerEvent.TypeReady, StringComparison.Ordinal))
            {
                pipe.Dispose();
                TryKillProcess(proc);
                SetState(AdminWorkerState.Error, ready?.Message ?? "Admin worker handshake failed.");
                return false;
            }

            var readCts = new CancellationTokenSource();
            lock (_stateLock)
            {
                _process = proc;
                _pipe = pipe;
                _reader = reader;
                _writer = writer;
                _readCts = readCts;
                WorkerPid = ready.WorkerPid > 0 ? ready.WorkerPid : proc.Id;
                _readLoop = Task.Run(() => ReadLoopAsync(reader, readCts.Token));
                SetStateUnsafe(AdminWorkerState.Running, null);
            }
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled UAC prompt
            TryKillProcess(proc);
            SetState(AdminWorkerState.Disabled, "UAC prompt cancelled.");
            return false;
        }
        catch (Exception ex)
        {
            TryKillProcess(proc);
            SetState(AdminWorkerState.Error, ex.Message);
            return false;
        }
    }

    public async Task DisableAsync(bool waitForCurrent = false)
    {
        Process? proc;
        NamedPipeClientStream? pipe;
        CancellationTokenSource? readCts;

        lock (_stateLock)
        {
            if (State is AdminWorkerState.Disabled or AdminWorkerState.Stopping)
                return;
            SetStateUnsafe(AdminWorkerState.Stopping, null);
            proc = _process;
            pipe = _pipe;
            readCts = _readCts;
            _process = null;
            _pipe = null;
            _reader = null;
            _writer = null;
            _readCts = null;
            WorkerPid = null;
        }

        try
        {
            if (pipe is { IsConnected: true })
            {
                await SendCommandInternalAsync(pipe, new AdminWorkerCommand
                {
                    Type = AdminWorkerCommand.TypeShutdown,
                    WaitForCurrent = waitForCurrent,
                }).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore shutdown send failure
        }

        try { readCts?.Cancel(); } catch { }
        FailAllWaiters("Admin worker stopped.");

        if (proc is not null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch
            {
                TryKillProcess(proc);
            }
            finally
            {
                proc.Dispose();
            }
        }

        try { pipe?.Dispose(); } catch { }
        try { readCts?.Dispose(); } catch { }
        SetState(AdminWorkerState.Disabled, null);
    }

    public async Task<AdminWorkerEvent> RunJobAsync(AdminWorkerCommand cmd, AdminJobCallbacks callbacks, CancellationToken cancellationToken)
    {
        if (!IsRunning)
        {
            return new AdminWorkerEvent
            {
                Type = AdminWorkerEvent.TypeCompleted,
                OpId = cmd.OpId,
                Succeeded = false,
                ErrorMessage = "Admin worker is not running."
            };
        }

        var tcs = new TaskCompletionSource<AdminWorkerEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        _callbacks[cmd.OpId] = callbacks;
        _waiters[cmd.OpId] = tcs;

        using var reg = cancellationToken.Register(() =>
        {
            _ = CancelJobAsync(cmd.OpId);
        });

        try
        {
            bool sent = await SendCommandAsync(cmd).ConfigureAwait(false);
            if (!sent)
            {
                return new AdminWorkerEvent
                {
                    Type = AdminWorkerEvent.TypeCompleted,
                    OpId = cmd.OpId,
                    Succeeded = false,
                    ErrorMessage = "Failed to send job to Admin worker."
                };
            }

            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _callbacks.TryRemove(cmd.OpId, out _);
            _waiters.TryRemove(cmd.OpId, out _);
        }
    }

    public Task<bool> SetPausedAsync(ulong opId, bool paused)
        => SendCommandAsync(new AdminWorkerCommand { Type = AdminWorkerCommand.TypeSetPaused, OpId = opId, Paused = paused });

    public Task<bool> CancelJobAsync(ulong opId)
        => SendCommandAsync(new AdminWorkerCommand { Type = AdminWorkerCommand.TypeCancel, OpId = opId });

    private async Task<bool> SendCommandAsync(AdminWorkerCommand cmd)
    {
        StreamWriter? writer;
        lock (_stateLock)
            writer = _writer;
        if (writer is null)
            return false;

        string json = AdminWorkerSerializer.SerializeCommand(cmd);
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_pipe is not { IsConnected: true })
                return false;
            await writer.WriteLineAsync(json).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static async Task SendCommandInternalAsync(NamedPipeClientStream pipe, AdminWorkerCommand cmd)
    {
        string json = AdminWorkerSerializer.SerializeCommand(cmd) + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await pipe.WriteAsync(bytes).ConfigureAwait(false);
        await pipe.FlushAsync().ConfigureAwait(false);
    }

    private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;

                AdminWorkerEvent? ev;
                try
                {
                    ev = AdminWorkerSerializer.DeserializeEvent(line);
                }
                catch
                {
                    continue;
                }
                if (ev is null)
                    continue;

                _callbacks.TryGetValue(ev.OpId, out var cb);
                switch (ev.Type)
                {
                    case AdminWorkerEvent.TypeLog:
                        if (!string.IsNullOrEmpty(ev.Message))
                            cb?.OnLog?.Invoke(ev.Message);
                        break;
                    case AdminWorkerEvent.TypeStats:
                        cb?.OnStats?.Invoke(ev.BytesTotal, ev.FilesTotal, ev.CurrentItem ?? "");
                        break;
                    case AdminWorkerEvent.TypeProgress:
                        cb?.OnProgress?.Invoke(ev);
                        break;
                    case AdminWorkerEvent.TypeNeedsConflicts:
                        if (cb?.OnNeedsConflicts is { } conflictHandler && ev.ConflictSummary is { } summaryDto)
                        {
                            ulong conflictOpId = ev.OpId;
                            _ = Task.Run(async () =>
                            {
                                bool proceed = false;
                                ConflictResolutionPolicy policy = new();
                                try
                                {
                                    (proceed, policy) = await conflictHandler(summaryDto).ConfigureAwait(false);
                                }
                                catch
                                {
                                    proceed = false;
                                }
                                await SendCommandAsync(new AdminWorkerCommand
                                {
                                    Type = AdminWorkerCommand.TypeResolveConflicts,
                                    OpId = conflictOpId,
                                    ProceedConflicts = proceed,
                                    ConflictRule = policy.Rule,
                                    VerifyConflictsWithSha256 = policy.VerifyWithSha256,
                                }).ConfigureAwait(false);
                            });
                        }
                        else
                        {
                            _ = SendCommandAsync(new AdminWorkerCommand
                            {
                                Type = AdminWorkerCommand.TypeResolveConflicts,
                                OpId = ev.OpId,
                                ProceedConflicts = false,
                            });
                        }
                        break;
                    case AdminWorkerEvent.TypeCompleted:
                        cb?.OnCompleted?.Invoke(ev);
                        if (_waiters.TryRemove(ev.OpId, out var tcs))
                            tcs.TrySetResult(ev);
                        break;
                }
            }
        }
        catch
        {
            // Pipe closed or cancelled
        }
        finally
        {
            FailAllWaiters("Admin worker disconnected.");
            lock (_stateLock)
            {
                if (State == AdminWorkerState.Running)
                {
                    WorkerPid = null;
                    SetStateUnsafe(AdminWorkerState.Disabled, "Admin worker disconnected.");
                }
            }
        }
    }

    private void FailAllWaiters(string message)
    {
        foreach (var kv in _waiters)
        {
            if (_waiters.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetResult(new AdminWorkerEvent
                {
                    Type = AdminWorkerEvent.TypeCompleted,
                    OpId = kv.Key,
                    Succeeded = false,
                    ErrorMessage = message
                });
            }
        }
    }

    private void SetState(AdminWorkerState state, string? error)
    {
        lock (_stateLock)
            SetStateUnsafe(state, error);
    }

    private void SetStateUnsafe(AdminWorkerState state, string? error)
    {
        State = state;
        LastError = error;
        StateChanged?.Invoke(state);
    }

    private static void TryKillProcess(Process? proc)
    {
        if (proc is null) return;
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best effort
        }
    }

    public void Dispose()
    {
        _ = DisableAsync(waitForCurrent: false);
    }
}
