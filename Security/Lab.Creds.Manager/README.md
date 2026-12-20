# Lab.Creds.Manager

一套基於 **.NET 10 + PostgreSQL + Redis** 的 API 請求簽章（Request Signing）與憑證管理範例專案，同時支援 **對稱式 HMAC-SHA256** 與 **非對稱式數位簽章（ECDSA P-256 / ED25519）**，並內建同源託管的後台管理介面與受保護的前台 Demo API。

---

## 核心特色

- **雙模式簽章驗證**：依 `X-Key-Id` 自動分派 `HMAC-SHA256`、`ECDSA-P256` 或 `ED25519` 驗章（演算法由 Server 查表決定，不信任呼叫端指定）。
- **防重放攻擊（Anti-Replay）**：Timestamp ±300 秒誤差視窗 + Redis `SET NX` 單次 Nonce 檢查（Fail-Closed）。
- **完整 Key 生命週期**：
  - 頒發（HMAC Secret 使用 AES-256-GCM 加密儲存；非對稱支援「本系統代產一次性私鑰」或「自行貼上公鑰 PEM」），並可記錄使用對象（`Owner`）與聯繫方式（`Contact`）。
  - 編輯（透過 `PATCH /api/admin/keys/{keyId}` 一次更新使用對象、聯繫方式與 Scopes，免重發 Key）。
  - 重發（Rotate，支援設定舊 Key 寬限期或立即失效）。
  - 註銷（Revoke）、恢復啟用（Activate，HMAC Key 可解密取回 Secret 並寫入 `KeySecretRevealed` 稽核）與刪除（Delete），立即清除 Redis 快取秒級生效。
- **系統級 Scope 控管**：在 `/systems` 頁面透過 `API Keys` / `Scopes` 子分頁統一管理各系統的 Scope 與 Key 權限。
- **帳號管理與密碼政策**：
  - 資料庫管理員帳號（`AdminUsers`）支援三種角色：`SuperAdmin`（含 `/accounts` 帳號管理）、`Admin`（系統／金鑰／Scope 管理）與 `Viewer`（唯讀檢視）。
  - 首次啟動自動建立預設 `SuperAdmin` 並要求首次登入強制變更密碼；密碼效期 180 天（到期前 14 天顯示提醒），重設密碼或停用帳號透過 `SecurityStamp` 即時踢出既有登入階段。
- **稽核紀錄（AuditLogs）**：記錄後台所有操作異動（含登入失敗、密碼變更、Key Secret 取回），並記錄識別到合法 `KeyId` 的前台授權失敗（`AuthFailed` / `ScopeDenied`），支援雙向游標分頁與操作篩選。

---

## 專案結構

| 專案 / 路徑 | 說明 |
|---|---|
| `src/Lab.Creds.Core` | 共用實體、`CredsDbContext`、AES-256-GCM 加解密、Canonical Request、簽章驗章引擎、Redis 快取與防重放 |
| `src/Lab.Creds.Admin` | 管理後台 REST API（`/api/admin/**`）與同源託管輕量管理介面（`wwwroot`） |
| `src/Lab.Creds.WebApi` | 受簽章保護的前台 Demo API（`GET/POST/PUT/PATCH/DELETE /api/orders`） |
| `src/Lab.Creds.Tests` | Reqnroll BDD 測試套件（`Testcontainers` + `WebApplicationFactory` + `Playwright`） |
| `docs/flows/` | 系統架構圖、金鑰狀態機與驗證循序圖 |
| `docs/blog/` | 技術原理與實作介紹文章 |

---

## 快速開始（Quick Start）

### 先決條件
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Docker & Docker Compose

### 1. 啟動 PostgreSQL 與 Redis
```bash
cd Lab.Creds.Manager
docker compose up -d --wait
```

### 2. 套用資料庫 Migration
```bash
dotnet tool restore
dotnet ef database update --project src/Lab.Creds.Core
```

### 3. 啟動後台與前台服務
開啟兩個終端機分別執行：
```bash
# 啟動管理後台（http://localhost:5100）
dotnet run --project src/Lab.Creds.Admin --urls http://localhost:5100 --environment Development

# 啟動受保護 Demo API（http://localhost:5200）
dotnet run --project src/Lab.Creds.WebApi --urls http://localhost:5200 --environment Development
```

- **後台網址**：http://localhost:5100/（首次登入會強制要求變更密碼）
  - 開發環境預設帳號：`admin`（角色：`SuperAdmin`）
  - 開發環境預設密碼：`admin-dev-password`
- **前台健康檢查**：http://localhost:5200/health
- **前台 API 文件（Scalar UI，僅 Development）**：http://localhost:5200/scalar/v1
- **OpenAPI 規格 JSON（僅 Development）**：http://localhost:5200/openapi/v1.json

### 4. 執行測試（BDD + Playwright E2E）
測試使用 Testcontainers 與動態隨機埠，不需額外設定且不會與開發環境的 `5100` / `5200` 衝突：
```bash
dotnet test Lab.Creds.Manager.slnx
```

---

## 請求簽章規範速查

呼叫 `Lab.Creds.WebApi` 受保護端點時，須附帶以下 Headers：
- `X-Key-Id`：頒發的 Key 識別碼（如 `ak_live_...`）
- `X-Timestamp`：Unix Epoch 秒數（UTC，容許 ±300 秒誤差）
- `X-Nonce`：單次有效的隨機字串
- `X-Signature`：對 Canonical String 簽章後的 Base64 字串

**Canonical String 格式**（以 `\n` 串接）：
```text
{METHOD}\n{PATH}\n{SORTED_QUERY}\n{TIMESTAMP}\n{NONCE}\n{BODY_SHA256_BASE64}
```

### Demo 端點與所需 Scope
| Method & Path | 所需 Scope | 說明 |
|---|---|---|
| `GET /health` | — | 公開健康檢查 |
| `GET /scalar/v1` | — | Scalar API 互動式文件介面（僅 Development） |
| `GET /openapi/v1.json` | — | OpenAPI 3.1.1 規格檔（僅 Development） |
| `GET /api/orders` | `orders:read` | 查詢訂單列表 |
| `GET /api/orders/{orderId}` | `orders:read` | 查詢單筆訂單 |
| `POST /api/orders` | `orders:write` | 建立訂單 |
| `PUT /api/orders/{orderId}` | `orders:write` | 全量替換訂單（檢查歸屬） |
| `PATCH /api/orders/{orderId}` | `orders:write` | 部分更新白名單欄位（檢查歸屬） |
| `DELETE /api/orders/{orderId}` | `orders:delete` | 刪除訂單（檢查歸屬） |

---

## 延伸閱讀

- [系統規格書（spec.md）](spec.md)
- [系統架構圖](docs/flows/architecture.md)
- [金鑰生命週期與頒發流程](docs/flows/key-lifecycle.md)
- [受保護端點驗證與授權流程](docs/flows/protected-endpoint-verification.md)
- [為什麼 API 授權除了 API Key，還需要加上請求簽章？](docs/blog/api-signature-auth.md)
