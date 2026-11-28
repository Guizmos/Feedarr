using Microsoft.AspNetCore.Http;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Security;
using System.Diagnostics;

namespace Feedarr.Api.Services.Backup;

public sealed class BackupExecutionCoordinator
{
    private static readonly TimeSpan SyncDrainTimeout = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _stateLock = new();
    private readonly BadgeSignal? _badgeSignal;

    private bool _syncBlocked;
    private int _activeSyncActivities;
    private BackupOperationStateDto _state = new();

    public BackupExecutionCoordinator(BadgeSignal? badgeSignal = null)
    {
        _badgeSignal = badgeSignal;
    }

    public BackupOperationStateDto GetState()
    {
        lock (_stateLock)
        {
            return new BackupOperationStateDto
            {
                IsBusy = _state.IsBusy,
                Operation = _state.Operation,
                Phase = _state.Phase,
                BackupName = _state.BackupName,
                StartedAtTs = _state.StartedAtTs,
                LastCompletedAtTs = _state.LastCompletedAtTs,
                LastSuccess = _state.LastSuccess,
                LastError = _state.LastError,
                ActiveSyncActivities = _activeSyncActivities,
                SyncBlocked = _syncBlocked
            };
        }
    }

    public IDisposable? TryEnterSyncActivity(string activityName)
    {
        lock (_stateLock)
        {
            if (_syncBlocked)
                return null;

            _activeSyncActivities++;
            _badgeSignal?.Notify("system");
            return new SyncLease(this, activityName);
        }
    }

    /// <summary>
    /// Async version: acquires the gate and drains sync activities without blocking threads.
    /// The action lambda itself may be synchronous (file I/O).
    /// </summary>
    public async Task<T> RunExclusiveAsync<T>(
        string operation,
        string? backupName,
        Func<CancellationToken, Task<T>> action,
        CancellationToken ct = default, bool blockSync = true)
    {
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        return await RunExclusiveCoreAsync(operation, backupName, action, ct, blockSync).ConfigureAwait(false);
    }

    // Maintenance skips a busy backup/restore instead of queueing behind it.
    internal async Task<(bool Entered, T? Result)> TryRunExclusiveAsync<T>(
        string operation, Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_operationGate.Wait(0)) return (false, default);
        return (true, await RunExclusiveCoreAsync(operation, null, action, ct, blockSync: false).ConfigureAwait(false));
    }

    private async Task<T> RunExclusiveCoreAsync<T>(string operation, string? backupName,
        Func<CancellationToken, Task<T>> action, CancellationToken ct, bool blockSync)
    {
        var startedAt = DateTimeOffset.UtcNow;

        try
        {
            lock (_stateLock)
            {
                _syncBlocked = blockSync;
                _state.IsBusy = true;
                _state.Operation = operation;
                _state.Phase = "waiting-sync";
                _state.BackupName = backupName;
                _state.StartedAtTs = startedAt.ToUnixTimeSeconds();
                _state.LastError = null;
            }
            _badgeSignal?.Notify("system");

            if (blockSync) await WaitForSyncDrainAsync(ct).ConfigureAwait(false);

            lock (_stateLock)
            {
                _state.Phase = "running";
            }
            _badgeSignal?.Notify("system");

            var result = await action(ct).ConfigureAwait(false);

            lock (_stateLock)
            {
                _state.IsBusy = false;
                _state.Operation = "idle";
                _state.Phase = "idle";
                _state.BackupName = null;
                _state.StartedAtTs = null;
                _state.LastCompletedAtTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                _state.LastSuccess = true;
                _state.LastError = null;
                _syncBlocked = false;
            }
            _badgeSignal?.Notify("system");

            return result;
        }
        catch (BackupOperationException ex)
        {
            MarkFailed(ex, "backup operation failed");
            throw;
        }
        catch (Exception ex)
        {
            MarkFailed(ex, "backup operation failed");
            throw;
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task WaitForSyncDrainAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            int active;
            lock (_stateLock)
            {
                active = _activeSyncActivities;
            }

            if (active <= 0)
                return;

            if (sw.Elapsed >= SyncDrainTimeout)
                throw new BackupOperationException(
                    "sync activities still running, retry in a moment",
                    StatusCodes.Status409Conflict);

            await Task.Delay(100, ct).ConfigureAwait(false);
        }
    }

    private void MarkFailed(Exception ex, string fallback)
    {
        var safeError = ErrorMessageSanitizer.ToOperationalMessage(ex, fallback);
        MarkFailed(safeError);
    }

    private void MarkFailed(string error)
    {
        var safeError = ErrorMessageSanitizer.Sanitize(error, "operation failed");
        lock (_stateLock)
        {
            _state.IsBusy = false;
            _state.Operation = "idle";
            _state.Phase = "idle";
            _state.BackupName = null;
            _state.StartedAtTs = null;
            _state.LastCompletedAtTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _state.LastSuccess = false;
            _state.LastError = safeError;
            _syncBlocked = false;
        }
        _badgeSignal?.Notify("system");
    }

    private void ExitSyncActivity()
    {
        lock (_stateLock)
        {
            if (_activeSyncActivities > 0)
                _activeSyncActivities--;
        }
        _badgeSignal?.Notify("system");
    }

    private sealed class SyncLease : IDisposable
    {
        private readonly BackupExecutionCoordinator _owner;
        private int _disposed;

        public SyncLease(BackupExecutionCoordinator owner, string _)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
                return;

            _owner.ExitSyncActivity();
        }
    }
}
