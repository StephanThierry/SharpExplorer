namespace SharpExplorer.Core.Rename;

public sealed record BulkRenameExecutionResult(bool Succeeded, int RenamedCount, string? ErrorMessage = null);

/// <summary>
/// Two-phase bulk rename executor with automatic rollback:
/// Phase 1 renames every item to a unique temp path (enabling cyclic swaps like `a -> b, b -> a`).
/// Phase 2 renames every temp path to its final destination without replacing existing unrelated files.
/// On any failure, rolls back completed moves cleanly.
/// </summary>
public static class BulkRenameExecutor
{
    public static BulkRenameExecutionResult Execute(BulkRenamePlan plan)
    {
        if (plan.HasErrors)
            return new BulkRenameExecutionResult(false, 0, "Rename plan has validation errors.");

        var phase1Done = new List<BulkRenameStep>(plan.Steps.Count);
        var phase2Done = new List<BulkRenameStep>(plan.Steps.Count);

        try
        {
            // Phase 1: source -> temp
            foreach (var step in plan.Steps)
            {
                if (string.Equals(step.SourcePath, step.FinalPath, StringComparison.Ordinal))
                    continue;
                MoveAny(step.SourcePath, step.TempPath);
                phase1Done.Add(step);
            }

            // Phase 2: temp -> final
            foreach (var step in phase1Done)
            {
                MoveAny(step.TempPath, step.FinalPath);
                phase2Done.Add(step);
            }

            return new BulkRenameExecutionResult(true, phase2Done.Count);
        }
        catch (Exception ex)
        {
            // Rollback phase 2 in reverse
            for (int i = phase2Done.Count - 1; i >= 0; i--)
            {
                try { MoveAny(phase2Done[i].FinalPath, phase2Done[i].TempPath); } catch { }
            }
            // Rollback phase 1 in reverse
            for (int i = phase1Done.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (Path.Exists(phase1Done[i].TempPath))
                        MoveAny(phase1Done[i].TempPath, phase1Done[i].SourcePath);
                }
                catch { }
            }
            return new BulkRenameExecutionResult(false, 0, ex.Message);
        }
    }

    private static void MoveAny(string from, string to)
    {
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to, overwrite: false);
    }
}
