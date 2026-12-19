namespace Lab.Creds.Tests.Support;

/// <summary>
/// 測試用可調控時間提供者，用於驗證 Timestamp ±300 秒視窗與寬限期到期，避免等待真實時間。
/// </summary>
public sealed class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void ResetToNow() => _utcNow = DateTimeOffset.UtcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}
