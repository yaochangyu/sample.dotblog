# 系統架構圖

```mermaid
flowchart LR
    AdminUser["管理員瀏覽器"] -->|Same-Origin HTTP + Cookie| AdminWeb["Lab.Creds.Admin\n(REST API + wwwroot)"]
    ClientApp["外部呼叫端 / Client App"] -->|"HTTPS + X-Key-Id / X-Timestamp /\nX-Nonce / X-Signature"| WebApi["Lab.Creds.WebApi\n(SignatureAuth + ScopePolicy)"]

    subgraph Core["Lab.Creds.Core (共用核心)"]
        Verifier["SignatureVerifier\n(HMAC-SHA256 / ECDSA-P256 / ED25519)"]
        Protector["AesGcmSecretProtector\n(AES-256-GCM)"]
        Cache["RedisApiKeyCache"]
        Replay["RedisReplayProtector\n(±300s + Nonce NX)"]
        DbCtx["CredsDbContext (EF Core)"]
    end

    AdminWeb --> Core
    WebApi --> Core

    DbCtx -->|讀寫 Systems / ApiKeys / Scopes / AuditLogs| PG[("PostgreSQL")]
    Cache <-->|"apikey:{keyId} 快取讀寫 / 主動失效"| Redis[("Redis")]
    Replay <-->|"nonce:{keyId}:{nonce} 去重"| Redis
```

## 前後台資料與快取協作
- `Lab.Creds.Admin` 與 `Lab.Creds.WebApi` 共用同一個 PostgreSQL 資料庫、Redis 與 `Lab.Creds.Core`。
- **讀取（WebApi）**：優先讀 Redis `apikey:{keyId}` 快取（TTL 5 分鐘），未命中才查 PostgreSQL 並回寫。
- **寫入（Admin）**：停用系統、重發/註銷 Key、變更 Key Scope 或停用 Scope 時，同步呼叫 `IApiKeyCache.InvalidateAsync` / `InvalidateManyAsync` 清除快取，確保前台秒級生效。
