# 金鑰生命週期與頒發流程

## 金鑰狀態機圖

```mermaid
stateDiagram-v2
    [*] --> Active : 頒發 Key (Issue)
    Active --> Active : 編輯資訊/Scopes (PATCH /keys/{keyId})
    Active --> Rotating : 重發 Key 且 gracePeriodSeconds > 0
    Active --> Revoked : 重發 Key 且 gracePeriodSeconds = 0
    Active --> Revoked : 註銷 Key (Revoke)
    Revoked --> Active : 恢復啟用 (Activate)
    Rotating --> Rotating : 編輯資訊/Scopes (PATCH /keys/{keyId})
    Rotating --> Revoked : 註銷 Key (Revoke)
    Rotating --> Expired : 超過 ExpiresAt (驗章時判定失效)
    Active --> Deleted : 刪除 Key (Delete)
    Rotating --> Deleted : 刪除 Key (Delete)
    Revoked --> Deleted : 刪除 Key (Delete)
    Expired --> Deleted : 刪除 Key (Delete)
    Deleted --> [*]
```

## 頒發金鑰循序圖

```mermaid
sequenceDiagram
    actor Admin as 管理員
    participant UI as Admin UI / API
    participant Core as AesGcmSecretProtector / KeyGen
    participant DB as PostgreSQL

    Admin->>UI: POST /api/admin/systems/{systemId}/keys (演算法, ScopeIds, 公鑰PEM?)
    alt HMAC-SHA256
        UI->>Core: 產生 sk_live_... 明文 Secret 並以 AES-256-GCM 加密
        Core-->>UI: EncryptedSecret + SecretHint
    else ECDSA-P256 / ED25519
        alt 由本系統代產（未提供公鑰）
            UI->>Core: 代產非對稱金鑰對
            Core-->>UI: PublicKeyPem + 一次性 PrivateKeyPem
        else 自行貼上公鑰 PEM
            UI->>UI: 驗證 SPKI 公鑰 PEM 格式
        end
    end
    UI->>DB: 寫入 ApiKey、ApiKeyScopes 與 AuditLog (KeyIssued)
    DB-->>UI: 儲存成功
    UI-->>Admin: 回傳 KeyId 與一次性明文 Secret 或 PrivateKeyPem
```

## 重發 / 註銷 / 刪除 / 更新 Scopes 與快取失效循序圖

```mermaid
sequenceDiagram
    actor Admin as 管理員
    participant AdminApi as Lab.Creds.Admin
    participant DB as PostgreSQL
    participant Redis as Redis Cache

    alt 編輯資訊與 Scopes (PATCH /api/admin/keys/{keyId})
        Admin->>AdminApi: 送出 Owner / Contact / ScopeIds
        AdminApi->>DB: 更新欄位與 ApiKeyScopes，寫入 KeyMetadataUpdated
    else 更新 Scopes (PUT /api/admin/keys/{keyId}/scopes)
        Admin->>AdminApi: 送出同系統下的新 ScopeIds
        AdminApi->>DB: 置換 ApiKeyScopes 並寫入 AuditLog (KeyScopesUpdated)
    else 重發 Key (POST /api/admin/keys/{keyId}/rotate)
        Admin->>AdminApi: 送出 gracePeriodSeconds
        AdminApi->>DB: 建立新 Key，舊 Key 轉 Rotating 或 Revoked，寫入 AuditLog (KeyRotated)
    else 註銷 Key (POST /api/admin/keys/{keyId}/revoke)
        Admin->>AdminApi: 送出註銷原因
        AdminApi->>DB: 標記 Status = Revoked，寫入 AuditLog (KeyRevoked)
    else 恢復啟用 (POST /api/admin/keys/{keyId}/activate)
        Admin->>AdminApi: 恢復啟用已註銷 Key
        AdminApi->>DB: 標記 Status = Active，HMAC 解密 Secret 並寫入 KeyActivated / KeySecretRevealed
    else 刪除 Key (DELETE /api/admin/keys/{keyId})
        Admin->>AdminApi: 確認刪除
        AdminApi->>DB: 移除 ApiKey (Cascade ApiKeyScopes)，寫入 AuditLog (KeyDeleted)
    end

    AdminApi->>Redis: DEL apikey:{keyId} (立即清除快取)
    Redis-->>AdminApi: OK
    AdminApi-->>Admin: 回傳最新狀態 / 204 NoContent
```
