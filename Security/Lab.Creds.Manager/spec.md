# Lab.Creds.Manager 系統規格書（Specification）

> 本文件定義 `Lab.Creds.Manager` 的系統架構、資料模型、請求簽章與驗章規範、Key 生命週期、Scope 授權模型，以及前後台（`Lab.Creds.Admin` / `Lab.Creds.WebApi`）的功能與測試規格。

---

## 1. 目標與範疇

### 1.1 目標
建立一套同時支援 **HMAC-SHA256（對稱式）** 與 **非對稱式數位簽章（ECDSA P-256 / Ed25519）** 的 API Endpoint 保護機制，並提供後台管理介面進行系統、金鑰生命週期與 Scope 權限控管。

### 1.2 技術棧
- **Runtime / Framework**：.NET 10 (`net10.0`)、ASP.NET Core Web API
- **Database**：PostgreSQL（EF Core + `Npgsql.EntityFrameworkCore.PostgreSQL`）
- **Cache / Replay Store**：Redis（`StackExchange.Redis`）
- **BDD & Testing**：Reqnroll (`Reqnroll.xUnit`)、xUnit、ASP.NET Core `WebApplicationFactory`、`Testcontainers.PostgreSql`、`Testcontainers.Redis`、`Microsoft.Playwright`（盡量不使用 Mock Object，直接對真實容器與實際 HTTP/瀏覽器互動）

### 1.3 非目標（Non-Goals）
- 不實作完整企業級 IAM / OIDC IdP；後台管理員登入採用輕量認證機制。
- 不實作請求內容加密（假設傳輸層強制走 HTTPS / TLS）。

---

## 2. 系統架構與專案結構

```text
Lab.Creds.Manager/
├── Lab.Creds.Manager.sln
├── docker-compose.yml              # PostgreSQL + Redis
├── spec.md                         # 本規格書
└── src/
    ├── Lab.Creds.Core/             # 共用領域模型、DbContext、加解密、簽章/驗章、Redis 快取與 Nonce
    ├── Lab.Creds.Admin/            # 後台管理 REST API + wwwroot 輕量管理頁面
    ├── Lab.Creds.WebApi/           # 受保護的前台 API（驗章 Middleware + Scope 授權）
    └── Lab.Creds.Tests/            # 單元測試與整合測試
```

### 2.1 前後台資料與快取協作
- `Lab.Creds.Admin` 與 `Lab.Creds.WebApi` 共用同一個 PostgreSQL 資料庫、Redis 執行個體與 `Lab.Creds.Core`。
- **讀取路徑（WebApi）**：依 `X-Key-Id` 優先讀取 Redis 快取（`apikey:{keyId}`）；快取未命中則查詢 PostgreSQL 並寫回 Redis（TTL 預設 5 分鐘）。
- **寫入/異動路徑（Admin）**：頒發、重發、註銷 Key 或變更 Key 的 Scope 後，寫入 PostgreSQL 並**立即刪除或更新 Redis 對應快取**，確保前台秒級生效。

---

## 3. 資料模型（PostgreSQL）

### 3.1 ER 關聯摘要
- `Systems` (1) ──< (N) `ApiKeys`
- `ApiKeys` (M) ──< `ApiKeyScopes` >── (N) `Scopes`
- `AuditLogs` 記錄所有後台管理操作（頒發、重發、註銷、Scope 變更）。

### 3.2 資料表定義

#### `Systems`（呼叫端系統 / 應用程式）
| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `uuid` (PK) | 系統唯一識別碼 |
| `Code` | `varchar(64)` (Unique) | 系統代碼（如 `billing-service`） |
| `Name` | `varchar(128)` | 系統顯示名稱 |
| `Description` | `varchar(512)` | 備註說明 |
| `IsEnabled` | `boolean` | 系統總開關（停用時旗下所有 Key 皆拒絕存取） |
| `CreatedAt` | `timestamptz` | 建立時間 |
| `UpdatedAt` | `timestamptz` | 更新時間 |

#### `ApiKeys`（金鑰主表）
| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `uuid` (PK) | 內部主鍵 |
| `SystemId` | `uuid` (FK → `Systems.Id`) | 所屬系統 |
| `KeyId` | `varchar(64)` (Unique) | 對外公開的 Key 識別碼（如 `ak_live_...`），對應 `X-Key-Id` |
| `Algorithm` | `varchar(32)` | `HMAC-SHA256` \| `ECDSA-P256` \| `ED25519` |
| `EncryptedSecret` | `text` (Nullable) | AES-256-GCM 加密後的 HMAC Secret（僅 `HMAC-SHA256` 有值） |
| `SecretHint` | `varchar(16)` (Nullable) | 遮罩提示（例如 `****a1b2`），供後台列表顯示 |
| `PublicKeyPem` | `text` (Nullable) | SPKI PEM 格式公鑰（僅非對稱演算法有值） |
| `Status` | `varchar(24)` | `Active` \| `Rotating`（寬限期中） \| `Revoked` |
| `Owner` | `varchar(128)` (Nullable) | 使用對象／團隊名稱（給誰用） |
| `Contact` | `varchar(256)` (Nullable) | 聯繫方式（Email / Slack / 分機等） |
| `ExpiresAt` | `timestamptz` (Nullable) | 過期時間（重發時舊 Key 可設定寬限期到期時間） |
| `ReplacedByKeyId` | `varchar(64)` (Nullable) | 重發時指向新 Key 的 `KeyId` |
| `RevokedAt` | `timestamptz` (Nullable) | 註銷時間 |
| `RevokeReason` | `varchar(256)` (Nullable) | 註銷原因 |
| `CreatedAt` | `timestamptz` | 建立時間 |

#### `Scopes`（Scope Catalog）
| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `uuid` (PK) | 主鍵 |
| `Name` | `varchar(100)` (Unique) | Scope 名稱（如 `orders:read`、`orders:write`） |
| `Description` | `varchar(256)` | Scope 說明 |
| `IsEnabled` | `boolean` | 是否啟用 |
| `CreatedAt` | `timestamptz` | 建立時間 |

#### `ApiKeyScopes`（Key 與 Scope 多對多關聯）
| 欄位 | 型別 | 說明 |
|---|---|---|
| `ApiKeyId` | `uuid` (PK, FK → `ApiKeys.Id`) | 金鑰 ID |
| `ScopeId` | `uuid` (PK, FK → `Scopes.Id`) | Scope ID |
| `GrantedAt` | `timestamptz` | 授權時間 |

#### `AuditLogs`（稽核紀錄）
| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `uuid` (PK) | 主鍵 |
| `Action` | `varchar(64)` | 操作類型（`KeyIssued`、`KeyRotated`、`KeyRevoked`、`KeyActivated`、`KeySecretRevealed`、`KeyMetadataUpdated`、`KeyScopesUpdated`、`KeyDeleted`、`AccountCreated`、`AccountUpdated`、`AccountPasswordReset`、`AccountPasswordChanged`、`LoginFailed` 等） |
| `TargetType` | `varchar(32)` | `System` \| `ApiKey` \| `Scope` \| `AdminUser` |
| `TargetId` | `varchar(64)` | 目標識別碼 |
| `Actor` | `varchar(64)` | 操作管理員識別 |
| `DetailJson` | `jsonb` | 變更前後摘要（**嚴禁記錄明文 Secret、私鑰或密碼**） |
| `CreatedAt` | `timestamptz` | 發生時間 |

#### `AdminUsers`（後台管理員帳號）
| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `uuid` (PK) | 主鍵 |
| `Username` | `varchar(64)` (Unique) | 登入帳號 |
| `DisplayName` | `varchar(128)` | 顯示名稱 |
| `PasswordHash` | `varchar(512)` | PBKDF2 密碼雜湊（`PasswordHasher<AdminUser>`） |
| `SecurityStamp` | `varchar(64)` | 每次重設密碼或停用時輪替，Cookie 驗證即時踢出舊階段 |
| `Role` | `varchar(24)` | `SuperAdmin` \| `Admin` \| `Viewer` |
| `IsEnabled` | `boolean` | 帳號是否啟用 |
| `MustChangePassword` | `boolean` | 首次登入或重設密碼後強制於 `/change-password` 改密碼 |
| `PasswordChangedAt` | `timestamptz` | 最後密碼變更時間（效期 180 天，前 14 天顯示提醒） |
| `CreatedAt` | `timestamptz` | 建立時間 |

---

## 4. 密碼學與請求簽章規範

### 4.1 必要 HTTP Headers
呼叫端發送受保護的 API 請求時，必須附帶以下 Headers：

| Header | 必填 | 格式與說明 |
|---|---|---|
| `X-Key-Id` | 是 | 頒發的 `KeyId`（如 `ak_live_9f8a7b...`） |
| `X-Timestamp` | 是 | Unix Epoch 秒數（UTC，整數字串，如 `1766132508`） |
| `X-Nonce` | 是 | 呼叫端產生的隨機字串（建議 UUID v4 或至少 16 bytes Base64Url），單次有效 |
| `X-Signature` | 是 | 對 Canonical String 簽章後的 **Base64** 字串 |

> **演算法決定權**：請求**不需也不得**由 Client 指定演算法；Server 一律依 `X-Key-Id` 查表取得 `Algorithm`，防範演算法混淆攻擊。

### 4.2 Canonical String 格式
雙方共用同一套 Canonical String 建構規則，以 `\n`（LF，0x0A）串接以下 6 個元件：

```text
{METHOD}\n{PATH}\n{SORTED_QUERY}\n{TIMESTAMP}\n{NONCE}\n{BODY_SHA256_BASE64}
```

1. `METHOD`：大寫 HTTP Method（如 `GET`、`POST`）。
2. `PATH`：URL Path（不含 scheme/host/query，保留開頭 `/`；空路徑視為 `/`）。
3. `SORTED_QUERY`：將 Query String 參數依 Key 字典序（Ordinal）升冪排序（若 Key 相同則依 Value 排序），以 `key=value` 並用 `&` 串接（均採標準 URL 編碼）；若無 Query 參數則為空字串 `""`。
4. `TIMESTAMP`：與 `X-Timestamp` Header 完全一致的字串。
5. `NONCE`：與 `X-Nonce` Header 完全一致的字串。
6. `BODY_SHA256_BASE64`：原始 Request Body 位元組的 `SHA-256` 雜湊值轉為 Base64（若無 Body / 空 Body，即空 byte array `[]` 的 SHA-256 Base64：`47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=`）。

### 4.3 演算法實作細節

| 演算法代碼 | 類型 | 金鑰產製與儲存 | 簽章 / 驗章運算 |
|---|---|---|---|
| `HMAC-SHA256` | 對稱式 | 後台隨機產生 32 bytes Secret（`sk_live_...`）；以 **AES-256-GCM**（Master Key 來自設定檔/環境變數）加密存於 `EncryptedSecret`，僅頒發時顯示一次明文 | 對 Canonical String（UTF-8）計算 `HMACSHA256`，以 `CryptographicOperations.FixedTimeEquals` 做常數時間比對 |
| `ECDSA-P256` | 非對稱 | 支援兩種模式：<br>1. 呼叫端上傳 SPKI 公鑰 PEM<br>2. 後台代產金鑰對，私鑰 PEM 僅於回應中提供一次下載，Server 僅存公鑰 PEM | 使用 `ECDsa`（NIST P-256 / `secp256r1`）搭配 `SHA256` 與 IEEE P1363 格式簽章/驗章 |
| `ED25519` | 非對稱 | 同上（上傳公鑰 PEM 或後台代產一次下載私鑰，Server 僅存公鑰 PEM） | 使用 Ed25519 演算法（透過 `NSec.Cryptography` 或 .NET 原生支援）對 Canonical String（UTF-8）直接簽章/驗章 |

### 4.4 防重放攻擊（Replay Protection）
1. **Timestamp 視窗檢查**：`Math.Abs(nowUnixSeconds - requestTimestamp) <= 300`（容許 ±5 分鐘時鐘誤差），超出則回傳 `401 Unauthorized`。
2. **Nonce 去重**：使用 Redis 原子寫入 `SET nonce:{keyId}:{nonce} 1 EX 300 NX`：
   - 若回傳 `false`（Key 已存在），判定為重放攻擊，回傳 `401 Unauthorized`。
   - Redis 不可用時採取 Fail-Closed 原則（拒絕請求並記錄錯誤，避免安全機制旁路）。

---

## 5. Key 生命週期與狀態機

```text
[頒發 Issue] ──▶ Active
                   │
                   ├──[重發 Rotate (設寬限期 > 0)]──▶ Rotating (舊 Key) + Active (新 Key)
                   │                                     │
                   │                                     └──[超過 ExpiresAt]──▶ 視為過期失效
                   │
                   ├──[重發 Rotate (寬限期 = 0)]────▶ Revoked (舊 Key) + Active (新 Key)
                   │
                   └──[註銷 Revoke]────────────────▶ Revoked (立即永久失效)
```

### 5.1 規則說明
- **多重 Active Key**：一個 `System` 可同時擁有多把 `Active` 或 `Rotating` 狀態的 Key。
- **重發（Rotate / Reissue）**：
  - 建立一把新 Key（沿用原 Key 的 `SystemId` 與 `Scopes`，或於重發時覆寫；若為 `HMAC-SHA256` 則產生新 Secret，若為非對稱則依指定新公鑰或代產新金鑰對）。
  - 舊 Key 依指定寬限期處理：
    - `gracePeriodSeconds > 0`：舊 Key 狀態轉為 `Rotating`，設定 `ExpiresAt = now + gracePeriodSeconds`、`ReplacedByKeyId = newKeyId`。寬限期內仍可通過驗章。
    - `gracePeriodSeconds == 0`：舊 Key 立即轉為 `Revoked`。
- **註銷（Revoke）**：將狀態改為 `Revoked`、記錄 `RevokedAt` 與 `RevokeReason`，並立即清除 Redis 快取；後續請求一律拒絕。

---

## 6. 後台管理規格（`Lab.Creds.Admin`）

### 6.1 管理員認證
- 採用輕量管理員認證（設定檔設定管理員帳號/密碼或 Admin API Token，登入後核發 HttpOnly Cookie 或 Bearer Token），所有 `/api/admin/**` 端點均須通過認證；`/login` 與靜態登入頁除外。

### 6.2 REST API 端點

#### 系統管理 (`/api/admin/systems`)
- `GET /api/admin/systems`：查詢系統列表（含旗下 Key 數量）。
- `POST /api/admin/systems`：建立新系統（`code`, `name`, `description`）。
- `PATCH /api/admin/systems/{systemId}`：更新系統資訊或啟用/停用（`isEnabled`）。

#### Key 管理 (`/api/admin/keys`)
- `GET /api/admin/systems/{systemId}/keys`：查詢特定系統的所有 Key（含狀態、演算法、`SecretHint` / 公鑰指紋、Scopes、過期時間）。
- `POST /api/admin/systems/{systemId}/keys`：頒發新 Key。
  - Request：`algorithm`（`HMAC-SHA256` | `ECDSA-P256` | `ED25519`）、`scopeIds`、`publicKeyPem`（非對稱選填；若留空則由後台代產）、`expiresAt`（選填）、`owner`（選填）、`contact`（選填）。
  - Response：回傳 `keyId`、`owner`、`contact`；若為 `HMAC-SHA256` 則**僅此次**回傳明文 `secret`；若為後台代產非對稱金鑰則**僅此次**回傳 `privateKeyPem`。
- `PATCH /api/admin/keys/{keyId}`：更新 Key 資訊與 Scopes（`owner`、`contact`、`scopeIds` 選填），若有傳 `scopeIds` 則同步更新 `ApiKeyScopes` 並清除 Redis 快取。
- `POST /api/admin/keys/{keyId}/rotate`：重發 Key。
  - Request：`gracePeriodSeconds`（預設 `86400`，`0` 代表立即失效）、`publicKeyPem`（非對稱選填）、`scopeIds`（選填）、`owner` / `contact`（選填，未傳則沿用舊 Key）。
  - Response：新 Key 資訊（含一次性明文 `secret` 或 `privateKeyPem`）與舊 Key 寬限期到期時間。
- `POST /api/admin/keys/{keyId}/revoke`：註銷 Key（`reason` 選填）。
- `POST /api/admin/keys/{keyId}/activate`：恢復啟用已註銷的 Key；若為 HMAC Key 會解密回傳 `secret` 並寫入 `KeySecretRevealed` 稽核紀錄，若為非對稱則回傳 `publicKeyPem`。
- `PUT /api/admin/keys/{keyId}/scopes`：單獨更新該 Key 的 Scope 清單（`scopeIds`）。
- `DELETE /api/admin/keys/{keyId}`：永久刪除 Key 並清除快取。

#### Scope Catalog 管理 (`/api/admin/scopes`)
- `GET /api/admin/scopes`：查詢所有 Scope 定義。
- `POST /api/admin/scopes`：新增 Scope（`name`, `description`）。
- `PATCH /api/admin/scopes/{scopeId}`：更新說明或啟用/停用（`isEnabled`）。

#### 稽核紀錄 (`/api/admin/audit-logs`)
- `GET /api/admin/audit-logs`：分頁查詢操作紀錄（支援依 `targetId`、`action` 篩選）。

### 6.3 輕量管理頁面（`wwwroot`）
由 `Lab.Creds.Admin` **同源託管**（Same-Origin）提供單頁式（純 HTML + CSS + Vanilla JS）管理介面，前端僅透過 `fetch('/api/admin/...')` 與後端 REST API 互動（不直接連接資料庫，無 CORS 問題且自動攜帶 HttpOnly Cookie）：
1. **登入頁（`/login`）**：輸入管理員憑證取得操作權限。
2. **系統管理頁（`/systems`）**：
   - 左側為系統列表，支援新增／編輯／啟停／刪除系統。
   - 右側為選定系統的詳情面板，透過 **`API Keys (N)`**（預設）與 **`Scopes (M)`** 兩個子分頁切換：
     - **API Keys 子分頁**：列表顯示 KeyId、演算法、憑證提示、使用對象（`Owner`）、聯繫方式（`Contact`）、狀態標籤（Active / Rotating / Revoked）、唯讀已綁定 Scopes 標籤、到期時間；提供頒發（填入使用對象／聯繫方式、選擇演算法、非對稱切換「貼上公鑰」或「後台代產」、勾選 Scopes，送出後跳出一次性憑證複製／下載提示框）、**編輯**（單一 Modal 同時修改使用對象、聯繫方式與 Scopes）、重發、註銷、恢復啟用（顯示 KeyId 與 Secret／公鑰供複製）、刪除。
     - **Scopes 子分頁**：顯示並管理該系統底下的 Scope（新增、編輯、啟停、刪除）；新增時固定綁定目前選定的系統（已移除獨立 `/scopes` 路由）。
3. **稽核紀錄頁（`/audit`）**：分頁查詢操作紀錄與授權／登入失敗事件。
4. **帳號管理頁（`/accounts`）**：僅 `SuperAdmin` 可存取。

---

## 7. 前台驗證與授權規格（`Lab.Creds.WebApi`）

### 7.1 驗章流程（AuthenticationHandler / Middleware）
針對標記需要簽章驗證的端點，依序執行：
1. 檢查必要 Headers（`X-Key-Id`、`X-Timestamp`、`X-Nonce`、`X-Signature`）是否齊備。
2. 驗證 `X-Timestamp` 格式與 ±300 秒視窗。
3. 讀取 Redis / DB 取得 `Key` 與所屬 `System`：
   - 確認 `System.IsEnabled == true`。
   - 確認 `Key.Status` 為 `Active` 或 `Rotating`，且 `ExpiresAt` 未過期。
4. 檢查 Redis Nonce 是否未使用（`SET NX EX 300`）。
5. 讀取 Request Body（啟用 `Request.EnableBuffering()` 後讀取並重置 Position 為 0），組出 Canonical String。
6. 依資料庫紀錄的 `Key.Algorithm` 執行驗章（HMAC-SHA256 解密 `EncryptedSecret` 後計算比對；ECDSA-P256 / Ed25519 用 `PublicKeyPem` 驗章）。
7. 驗章成功後，建立 `ClaimsPrincipal`（包含 `system_id`、`key_id` 與所有有效啟用的 `scope` Claims）。

### 7.2 Scope 授權機制
- 提供宣告式授權標記（例如 `[RequireScope("orders:read")]` 或 ASP.NET Core Policy `"Scope:orders:read"`）。
- 檢查 `ClaimsPrincipal` 中是否包含對應的 `scope` Claim（且該 Scope 在 Catalog 中為啟用狀態）。

### 7.3 錯誤回應規範（ProblemDetails）
| 情境 | HTTP Status | Error Code |
|---|---|---|
| 缺少簽章 Header、Timestamp 格式錯或超時、Nonce 重複、Key 不存在/已註銷/已過期、系統停用、簽章不符 | `401 Unauthorized` | `invalid_signature` / `key_revoked` / `replay_detected` 等 |
| 驗章通過，但該 Key 缺乏端點所需的 Scope | `403 Forbidden` | `insufficient_scope` |

---

## 8. BDD 測試策略與案例分工（`Lab.Creds.Tests`）

### 8.1 核心原則
- **BDD 先行（Red → Green）**：先撰寫 Reqnroll `.feature` 案例與 Step Definitions，再進行功能實作。
- **盡量不使用 Mock Object**：一律使用 `Testcontainers.PostgreSql` 與 `Testcontainers.Redis` 啟動真實相依服務；時間相關測試（如寬限期、Timestamp 視窗）僅透過可注入的 `TimeProvider` 控制。
- **API 與 UI 案例不重複**：後端驗證邏輯與邊界條件由 API BDD 覆蓋；UI BDD 專注於使用者透過瀏覽器操作的端對端流程與畫面回饋。

### 8.2 API 層 BDD（`WebApplicationFactory` + Testcontainers）
涵蓋核心演算法、安全性邊界與前後台資料聯動：
1. **三種演算法頒發與驗章**：
   - `HMAC-SHA256` 頒發 → 正確簽章呼叫 `WebApi` → `200 OK`。
   - `ECDSA-P256`（上傳公鑰 / 後台代產）→ 正確簽章呼叫 `WebApi` → `200 OK`。
   - `ED25519`（上傳公鑰 / 後台代產）→ 正確簽章呼叫 `WebApi` → `200 OK`。
   - 竄改 Method / Path / Query / Body / Signature → `401 Unauthorized`。
2. **防重放攻擊**：
   - 同一個 `X-Nonce` 重複送出第二次 → `401 Unauthorized`。
   - `X-Timestamp` 超過 ±300 秒視窗 → `401 Unauthorized`。
3. **Key 重發與寬限期**：
   - 重發設定寬限期 → 寬限期內新舊 Key 皆可 `200 OK`，超過寬限期後舊 Key `401 Unauthorized`。
   - 重發設為立即失效（`0` 秒）→ 舊 Key 立即 `401 Unauthorized`。
4. **註銷與系統停用即時生效**：
   - Key 呼叫成功寫入 Redis 快取後 → Admin 註銷 Key（或停用 System）→ 立即再呼叫 → `401 Unauthorized`。
5. **Scope 動態控管**：
   - Key 僅有 `orders:read` → 呼叫需 `orders:write` 端點 → `403 Forbidden`。
   - Admin 為該 Key 補上 `orders:write` → 立即再呼叫 → `200 OK`。

### 8.3 UI 層 BDD（`Playwright` + Testcontainers）
啟動真實 `Lab.Creds.Admin` Kestrel Server 與 Testcontainers，專注驗證瀏覽器互動（不重複測上述密碼學邊界）：
1. **管理員登入與權限保護**：未登入導向登入畫面；登入成功後顯示系統總覽。
2. **系統與 Scope Catalog 操作**：透過 UI 建立系統、新增 Scope、切換啟停狀態並於重新整理後確認持久化。
3. **Key 頒發與一次性憑證視窗**：在 UI 選擇演算法與勾選 Scopes 頒發 Key → 跳出一次性憑證視窗（顯示 Secret 或 Private Key PEM 下載）→ 關閉視窗後列表中僅見遮罩提示，無法再次檢視明文。
4. **Key 重發、註銷與 Scope 編輯 UI 流程**：透過確認視窗執行重發/註銷與修改 Scope，驗證畫面狀態標籤即時更新與稽核紀錄顯示。
