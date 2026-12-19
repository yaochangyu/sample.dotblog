namespace Lab.Creds.Core.Security;

public sealed record ReplayCheckResult(bool IsValid, string? ErrorCode, string? Reason)
{
    public static ReplayCheckResult Success() => new(true, null, null);
    public static ReplayCheckResult Fail(string errorCode, string reason) => new(false, errorCode, reason);
}

public interface IReplayProtector
{
    Task<ReplayCheckResult> ValidateAndConsumeAsync(
        string keyId,
        string timestampHeader,
        string nonceHeader,
        CancellationToken ct = default);
}
