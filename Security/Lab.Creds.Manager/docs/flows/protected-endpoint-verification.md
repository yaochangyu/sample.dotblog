# 受保護端點驗證與授權流程

```mermaid
sequenceDiagram
    actor Client as 呼叫端 (Client App)
    participant WebApi as Lab.Creds.WebApi
    participant Cache as Redis (apikey / nonce)
    participant DB as PostgreSQL
    participant Verifier as SignatureVerifier

    Client->>Client: 組出 Canonical String 並以 Secret 或私鑰簽章
    Client->>WebApi: HTTP Request + X-Key-Id, X-Timestamp, X-Nonce, X-Signature
    WebApi->>Cache: 查詢 apikey:{keyId}
    alt 快取未命中
        Cache-->>WebApi: null
        WebApi->>DB: 查詢 ApiKey + System + EnabledScopes
        DB-->>WebApi: Key 資料
        WebApi->>Cache: 寫入 apikey:{keyId} (TTL 5 分鐘)
    end
    WebApi->>WebApi: 檢查 SystemIsEnabled、Status != Revoked、未超過 ExpiresAt
    WebApi->>Cache: 檢查 ±300s 視窗並執行 SET nonce:{keyId}:{nonce} 1 EX 300 NX
    alt Nonce 已存在或時間超時
        Cache-->>WebApi: false / error
        WebApi->>DB: 寫入 AuditLog (AuthFailed, 僅限合法 KeyId)
        WebApi-->>Client: 401 Unauthorized (replay_detected / timestamp_expired)
    else 防重放通過
        WebApi->>Verifier: 依 DB 中的 Algorithm 驗章 (FixedTimeEquals / 公鑰驗章)
        alt 簽章無效
            Verifier-->>WebApi: false
            WebApi->>DB: 寫入 AuditLog (AuthFailed, 僅限合法 KeyId)
            WebApi-->>Client: 401 Unauthorized (invalid_signature)
        else 驗章通過
            WebApi->>WebApi: ScopeAuthorizationHandler 檢查端點所需 Scope
            alt 缺少 Scope
                WebApi->>DB: 寫入 AuditLog (ScopeDenied)
                WebApi-->>Client: 403 Forbidden (insufficient_scope)
            else 授權通過
                WebApi->>WebApi: 針對 PUT / PATCH / DELETE 檢查資源歸屬 (OwnerSystemId == system_id)
                alt 非資源擁有者
                    WebApi-->>Client: 403 Forbidden
                else 驗證通過
                    WebApi-->>Client: 200 OK (執行 GET / POST / PUT / PATCH / DELETE)
                end
            end
        end
    end
```
