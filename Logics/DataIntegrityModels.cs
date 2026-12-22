namespace CargoHUB.Logics;

public enum DataIntegrityCategory
{
    Repairable,
    Unrepairable,
    Warning,
}

public enum DataIntegrityAction
{
    Detected,
    Repaired,
    FlaggedForArchiving,
    Skipped,
}

public sealed record DataIntegrityFinding(
    string RuleCode,
    string Entity,
    string RecordKey,
    DataIntegrityCategory Category,
    DataIntegrityAction Action,
    string Reason,
    string Outcome,
    string? PreservedRelations = null);

public sealed record DataIntegrityRepairOptions
{
    public bool DryRun { get; init; } = true;
    public bool RepairDuplicateOrderReferences { get; init; } = true;
    public bool NormalizeZipCodes { get; init; } = true;
    public bool IncludeWarnings { get; init; } = true;
}

public sealed record DataIntegrityReport(
    DateTime ExecutedAtUtc,
    bool DryRun,
    IReadOnlyList<DataIntegrityFinding> Findings)
{
    public int TotalDetected => Findings.Count;

    public int RepairedCount => Findings.Count(finding => finding.Action == DataIntegrityAction.Repaired);

    public int FlaggedCount => Findings.Count(finding => finding.Action == DataIntegrityAction.FlaggedForArchiving);

    public int SkippedCount => Findings.Count(finding => finding.Action == DataIntegrityAction.Skipped);

    public int WarningCount => Findings.Count(finding => finding.Category == DataIntegrityCategory.Warning);

    public bool HasChanges => RepairedCount > 0;

    // Ready-to-consume list of unrepairable records for follow-up archiving (#85).
    public IReadOnlyList<DataIntegrityFinding> GetArchiveCandidates() =>
        Findings.Where(finding => finding.Action == DataIntegrityAction.FlaggedForArchiving).ToList();
}
