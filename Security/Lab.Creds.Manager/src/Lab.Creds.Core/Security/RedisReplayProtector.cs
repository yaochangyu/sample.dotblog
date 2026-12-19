using StackExchange.Redis;

namespace Lab.Creds.Core.Security;

/// <summary>
/// 透過 ±300 秒 Timestamp 視窗與 Redis SET NX EX 300 原子寫入防範重放攻擊（Fail-Closed）。
/// </summary>
public sealed class RedisReplayProtector(
    IConnectionMultiplexer redis,
    TimeProvider timeProvider) : IReplayProtector
{
    public const int AllowedClockSkewSeconds = 300;

    public async Task<ReplayCheckResult> ValidateAndConsumeAsync(
        string keyId,
        string timestampHeader,
        string nonceHeader,
        CancellationToken ct = default)
    {
        if (!long.TryParse(timestampHeader, out var requestSeconds))
        {
            return ReplayCheckResult.Fail("invalid_timestamp", "X-Timestamp 必須為 Unix Epoch 秒數。");
        }

        if (string.IsNullOrWhiteSpace(nonceHeader) || nonceHeader.Length > 128)
        {
            return ReplayCheckResult.Fail("invalid_nonce", "X-Nonce 格式不正確。");
        }

        var nowSeconds = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        if (Math.Abs(nowSeconds - requestSeconds) > AllowedClockSkewSeconds)
        {
            return ReplayCheckResult.Fail("timestamp_expired", "請求時間戳記超出容許誤差範圍。");
        }

        try
        {
            var redisKey = $"nonce:{keyId}:{nonceHeader}";
            var acquired = await redis.GetDatabase().StringSetAsync(
                redisKey,
                "1",
                TimeSpan.FromSeconds(AllowedClockSkewSeconds),
                When.NotExists);

            return acquired
                ? ReplayCheckResult.Success()
                : ReplayCheckResult.Fail("replay_detected", "偵測到重複的 Nonce（重放攻擊）。");
        }
        catch (Exception)
        {
            return ReplayCheckResult.Fail("replay_store_unavailable", "防重放服務暫時無法使用。");
        }
    }
}
