# 07 - WebApi 簽章驗證與 Scope 授權

Status: done
Blocked by: 03, 04
Spec: [spec.md §7](../spec.md#7-前台驗證與授權規格labcredswebapi)

## 任務範圍
在 `Lab.Creds.WebApi` 實作請求簽章驗證機制（`AuthenticationHandler` / Middleware）、宣告式 Scope 授權，以及示範受保護端點，讓 Ticket 04 的 API BDD 案例全數轉綠燈。

## 實作要點
- 實作簽章驗證流程：
  - 解析 `X-Key-Id`、`X-Timestamp`、`X-Nonce`、`X-Signature`。
  - 驗證 Timestamp 視窗與 Redis Nonce 防重放。
  - 從 `IApiKeyCache` / DB 取得 Key 與 System，確認系統啟用且 Key 為 `Active` 或未過期的 `Rotating`。
  - 啟用 `Request.EnableBuffering()` 讀取 Body 並重置 Position，組出 Canonical String 後依 DB 中的 `Algorithm` 驗章。
  - 失敗時回傳標準 `ProblemDetails`（`401 Unauthorized`）與明確 `errorCode`。
- 實作 Scope 授權：
  - 建立 `[RequireScope("...")]` 或 ASP.NET Core Policy 機制，驗證 `ClaimsPrincipal` 是否擁有對應且啟用中的 `scope`。
  - 權限不足時回傳 `403 Forbidden`（`insufficient_scope`）。
- 建立示範受保護端點（例如 `GET /api/orders` 需 `orders:read`、`POST /api/orders` 需 `orders:write`）與公開健康檢查 `/health`。

## 驗收條件
- [x] Ticket 04 所有 API 層 BDD 案例（`ApiSignatureVerification`、`ReplayProtection`、`KeyLifecycleAndCache`、`ScopeAuthorization`）全部通過（綠燈）
