# 06 - Admin Key 生命週期 API（頒發、重發、註銷、Scope 指派）

Status: done
Blocked by: 03, 04, 05
Spec: [spec.md §5, §6.2](../spec.md#5-key-生命週期與狀態機)

## 任務範圍
在 `Lab.Creds.Admin` 中實作 ApiKey 的頒發、重發（Rotate）、註銷（Revoke）、Scope 動態指派，以及稽核紀錄查詢 API。

## 實作要點
- `GET /api/admin/systems/{systemId}/keys`：回傳 Key 列表（僅顯示 `SecretHint` 或公鑰指紋，絕不回傳明文 Secret）。
- `POST /api/admin/systems/{systemId}/keys`：
  - `HMAC-SHA256`：產生 `sk_live_...` Secret、AES-256-GCM 加密存 DB，回應僅此一次帶明文 `secret`。
  - `ECDSA-P256` / `ED25519`：支援傳入 `publicKeyPem`，若未傳則代產金鑰對，DB 僅存 `PublicKeyPem`，回應僅此一次帶 `privateKeyPem`。
- `POST /api/admin/keys/{keyId}/rotate`：建立新 Key 並依 `gracePeriodSeconds`（0 或 >0）更新舊 Key 為 `Revoked` 或 `Rotating` + `ExpiresAt`，同步清除 Redis 快取。
- `POST /api/admin/keys/{keyId}/revoke`：將 Key 標記為 `Revoked`、寫入 `RevokedAt`/`RevokeReason`，並立即清除 Redis 快取。
- `PUT /api/admin/keys/{keyId}/scopes`：更新 `ApiKeyScopes`，並立即清除該 Key 的 Redis 快取。
- `GET /api/admin/audit-logs`：分頁與條件查詢稽核紀錄（確保不含任何明文密鑰）。

## 驗收條件
- [x] 三種演算法皆可透過 API 頒發，且敏感憑證僅於當次建立/重發回應出現一次
- [x] 重發支援寬限期（`Rotating`）與立即失效（`Revoked`）
- [x] 註銷與變更 Scope 後 Redis 快取立即清除
- [x] 所有異動皆寫入 `AuditLogs` 且不含明文密鑰
