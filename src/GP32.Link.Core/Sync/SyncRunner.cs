namespace GP32.Link.Core.Sync;

/// <summary>Carries out a <see cref="SyncPlan"/> against the two stores, one step at a time.</summary>
public sealed class SyncRunner(ISyncStore pc, ISyncStore smc)
{
    /// <summary>
    /// Steps run in plan order. A failure on one file is recorded and the job goes on; a fatal link error
    /// (<see cref="SyncAbortException"/>) or a failing conflict prompt ends it with a partial report. Cancellation
    /// is checked between steps, never inside a transfer.
    /// </summary>
    public async Task<SyncReport> RunAsync(
        SyncPlan plan,
        IConflictResolver resolver,
        IProgress<SyncProgress>? progress,
        Action<SyncEvent> onEvent,
        CancellationToken ct)
    {
        var report = new SyncReport();
        var steps = plan.Steps;
        var failedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remainingConflicts = steps.OfType<ConflictStep>().Count();
        ConflictChoice? remembered = null;

        void Record(SyncEvent e)
        {
            onEvent(e);
            if (e.Kind == SyncEventKind.Failed)
                report.Failures.Add(e);
            else if (e.Kind == SyncEventKind.Lost)
                report.Lost.Add(e);
        }

        for (var i = 0; i < steps.Count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                report.Cancelled = true;
                break;
            }

            var step = steps[i];
            progress?.Report(new SyncProgress(i, steps.Count, step.Path, 0, 0));
            var index = i;
            var fileProgress = new FileProgress(progress, index, steps.Count, step.Path);

            try
            {
                if (SyncPaths.HasAncestorIn(step.Path, failedDirectories))
                {
                    Record(new SyncEvent(SyncEventKind.Failed, step.Path, "parent folder could not be created",
                        Failure: FailureReason.ParentFolderFailed));
                    continue;
                }

                switch (step)
                {
                    case MakeDirectoryStep make:
                        await StoreOf(make.On).MakeDirectoryAsync(make.Path);
                        report.MadeDirectories++;
                        Record(new SyncEvent(SyncEventKind.MadeDirectory, make.Path, Side: make.On));
                        break;

                    case DeleteStep delete:
                        await DeleteAsync(delete, report, Record);
                        break;

                    case CopyStep copy:
                        await CopyAsync(copy, replacedSize: -1, report, Record, fileProgress);
                        break;

                    case ConflictStep conflict:
                        remainingConflicts--;
                        var choice = remembered;
                        if (choice is null)
                        {
                            ConflictAnswer answer;
                            try
                            {
                                answer = await resolver.ResolveAsync(new ConflictInfo(conflict, remainingConflicts), ct);
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception ex)
                            {
                                throw new SyncAbortException(ex.Message, ex);
                            }

                            ct.ThrowIfCancellationRequested();
                            choice = answer.Choice;
                            if (answer.ApplyToRest && choice != ConflictChoice.Cancel)
                                remembered = choice;
                        }

                        if (choice == ConflictChoice.Cancel)
                        {
                            report.Cancelled = true;
                            break;
                        }

                        await ResolveConflictAsync(conflict, choice.Value, report, Record, fileProgress);
                        break;

                    case SkipStep skip:
                        report.Skipped++;
                        Record(new SyncEvent(SyncEventKind.Skipped, skip.Path, Skip: skip.Reason));
                        break;

                    case IgnoreStep ignore:
                        report.Ignored++;
                        Record(new SyncEvent(SyncEventKind.Ignored, ignore.Path, Ignore: ignore.Reason));
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                report.Cancelled = true;
            }
            catch (SyncAbortException ex)
            {
                report.Aborted = ex.Message;
            }
            catch (Exception ex)
            {
                if (step is MakeDirectoryStep)
                    failedDirectories.Add(step.Path);
                var failure = ex is TargetProtectedException ? FailureReason.TargetProtected : (FailureReason?)null;
                Record(new SyncEvent(SyncEventKind.Failed, step.Path, ex.Message, Failure: failure));
            }

            if (!report.Completed)
                break;
        }

        progress?.Report(new SyncProgress(steps.Count, steps.Count, "", 0, 0));
        return report;
    }

    private ISyncStore StoreOf(Side side) => side == Side.Pc ? pc : smc;

    private async Task DeleteAsync(DeleteStep step, SyncReport report, Action<SyncEvent> record)
    {
        var store = StoreOf(step.On);
        if (step.IsDirectory)
        {
            await store.DeleteDirectoryAsync(step.Path, step.Recursive);
            report.DeletedDirectories += step.Directories;
            report.DeletedFiles += step.Files;
            record(new SyncEvent(SyncEventKind.DeletedDirectory, step.Path, Side: step.On));
        }
        else
        {
            await store.DeleteFileAsync(step.Path);
            report.DeletedFiles++;
            record(new SyncEvent(SyncEventKind.Deleted, step.Path, Side: step.On));
        }
    }

    private async Task ResolveConflictAsync(
        ConflictStep conflict, ConflictChoice choice, SyncReport report, Action<SyncEvent> record,
        IProgress<(long Done, long Total)> progress)
    {
        var winner = choice switch
        {
            ConflictChoice.UsePc => SyncDirection.PcToSmc,
            ConflictChoice.UseSmc => SyncDirection.SmcToPc,
            _ => (SyncDirection?)null,
        };

        // A mirror only ever overwrites toward its target: a choice against the plan is not carried out.
        if (winner is null || (conflict.Direction is { } allowed && allowed != winner))
        {
            report.Skipped++;
            record(new SyncEvent(SyncEventKind.Skipped, conflict.Path, Skip: SkipReason.Kept));
            return;
        }

        var toSmc = winner == SyncDirection.PcToSmc;
        var copy = new CopyStep(
            conflict.Path,
            toSmc ? conflict.PcPath : conflict.SmcPath,
            toSmc ? Side.Pc : Side.Smc,
            toSmc ? conflict.PcSize : conflict.SmcSize);
        await CopyAsync(copy, replacedSize: toSmc ? conflict.SmcSize : conflict.PcSize, report, record, progress);
    }

    // On the SMC an existing file is removed before the new one is put. The source is read in full first and the
    // free space is checked before the removal, so what can fail without loss fails before the old file goes.
    private async Task CopyAsync(
        CopyStep step, long replacedSize, SyncReport report, Action<SyncEvent> record,
        IProgress<(long Done, long Total)> progress)
    {
        var source = StoreOf(step.From);
        var target = StoreOf(step.From.Opposite());
        var replacing = replacedSize >= 0;

        var bytes = new InlineProgress<long>(b => progress.Report((b, step.Size)));
        var data = await source.ReadAsync(step.SourcePath, bytes);

        if (replacing && !target.WriteReplacesExisting)
        {
            var free = await target.GetFreeSpaceAsync();
            if (free is { } available && available + replacedSize < data.Length)
            {
                record(new SyncEvent(SyncEventKind.Failed, step.Path, "not enough free space; the existing file was kept",
                    Failure: FailureReason.NotEnoughSpace));
                return;
            }

            try
            {
                await target.DeleteFileAsync(step.Path);
            }
            catch (SyncAbortException ex)
            {
                // The link went down around the removal: the file may be gone, and the job stops here.
                record(new SyncEvent(SyncEventKind.Lost, step.Path, ex.Message));
                throw;
            }

            try
            {
                await target.WriteAsync(step.Path, data, bytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                record(new SyncEvent(SyncEventKind.Lost, step.Path, ex.Message));
                if (ex is SyncAbortException)
                    throw;
                return;
            }
        }
        else
        {
            await target.WriteAsync(step.Path, data, bytes);
        }

        report.BytesCopied += data.Length;
        if (replacing)
            report.Overwritten++;
        else
            report.Copied++;
        record(new SyncEvent(replacing ? SyncEventKind.Overwritten : SyncEventKind.Copied, step.Path, null, data.Length, step.From.Opposite()));
    }

    private sealed class FileProgress(
        IProgress<SyncProgress>? progress, int index, int stepCount, string path) : IProgress<(long Done, long Total)>
    {
        private long _lastDone;

        public void Report((long Done, long Total) value)
        {
            if (value.Done < _lastDone)
                return;

            var interval = Math.Max(value.Total / 100, 64 * 1024L);
            if (value.Done != value.Total && value.Done - _lastDone < interval)
                return;

            _lastDone = value.Done;
            progress?.Report(new SyncProgress(index, stepCount, path, value.Done, value.Total));
        }
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
