namespace OpenMemeProtocol.Abstractions;

public enum OmpErrorSeverity
{
    PackageFatal = 0,
    EntityRecoverable = 1,
    FieldRecoverable = 2,
    NonconformingButSafe = 3
}

public sealed record OmpDiagnostic(
    OmpErrorSeverity Severity,
    string Code,
    string Message,
    string? Target = null);

public sealed class OmpPackageException : Exception
{
    public string Code { get; }
    public IReadOnlyList<OmpDiagnostic> Diagnostics { get; }

    public OmpPackageException(string code, string message, IReadOnlyList<OmpDiagnostic>? diagnostics = null)
        : base(message)
    {
        Code = code;
        Diagnostics = diagnostics ?? [new OmpDiagnostic(OmpErrorSeverity.PackageFatal, code, message)];
    }
}

public readonly record struct OmpProgress(
    string Stage,
    int ProcessedCount,
    int TotalCount,
    string? CurrentTarget = null);
