# AGENTS.md — Lab.Creds.Manager

本專案採 **.NET 10** + **PostgreSQL** + **Redis**，實作同時支援 **HMAC-SHA256** 與 **非對稱簽章（ECDSA P-256 / ED25519）** 的 API Endpoint 保護與後台管理系統。

## 文件與工作單索引
- **系統規格**：[spec.md](spec.md)
- **工作單（Local Markdown）**：[tickets/README.md](tickets/README.md)（存放於 `tickets/<NN>-<slug>.md`，不使用外部 issue tracker）
- **架構與流程圖**：
  - [系統架構與快取協作](docs/flows/architecture.md)
  - [金鑰狀態機與頒發流程](docs/flows/key-lifecycle.md)
  - [受保護端點驗證與授權流程](docs/flows/protected-endpoint-verification.md)

## 專案結構
- `src/Lab.Creds.Core`：共用實體、`CredsDbContext`、加解密、簽章驗章、Redis 快取與防重放
- `src/Lab.Creds.Admin`：後台 REST API（`/api/admin/**`）與同源託管 `wwwroot` 單頁管理介面
- `src/Lab.Creds.WebApi`：受保護前台 API（`SignatureAuthenticationHandler` + `ScopePolicyProvider`），Development 環境提供 OpenAPI（`/openapi/v1.json`）與 Scalar UI（`/scalar/v1`）
- `src/Lab.Creds.Tests`：xUnit + Reqnroll BDD（Testcontainers + `WebApplicationFactory` + Playwright）

## 開發與安全守則
- **演算法與金鑰安全**：驗章演算法一律由 Server 依 `X-Key-Id` 查表決定（不信任 Client 指定）；HMAC 比對須採 `FixedTimeEquals`；明文 Secret／私鑰僅於頒發與重發當次回傳，嚴禁寫入 `AuditLogs`。
- **快取一致性**：任何影響系統、Key 或 Scope 狀態的操作，必須同步清除 Redis 對應 `apikey:{keyId}` 快取。
- **Scope 模型**：`Scope` 歸屬於特定 `SystemId`（唯一索引 `(SystemId, Name)`），Key 僅能指派所屬系統下的 Scope。
- **前端互動**：`Lab.Creds.Admin/wwwroot` 禁止使用原生 `prompt()` / `alert()` / `confirm()`，一律使用頁內 Modal 並保留 `data-testid`。
- **API 文件**：`Lab.Creds.WebApi` 僅於 `Development` 環境掛載 `MapOpenApi()` 與 `MapScalarApiReference()`；調整 Minimal API 端點或認證 Header 時須維持 `AddOpenApi` SecurityScheme 定義同步。

## BDD 測試規範
- **BDD 先行、無 Mock Object**：先寫 Reqnroll `.feature` 再實作；相依設施一律使用 `Testcontainers.PostgreSql` 與 `Testcontainers.Redis`（時間控制除外，透過 `MutableTimeProvider`）。
- **API 與 UI 案例不重複**：密碼學、防重放與邊界條件放 `Features/Api/*.feature`（`WebApplicationFactory`）；瀏覽器操作放 `Features/Ui/*.feature`（Kestrel + `Playwright`）。
- **循序執行**：共用容器測試維持 `DisableTestParallelization = true`，每個 Scenario 前由 `ResetStateAsync()` 清空資料表與 Redis。

## 常用指令（於 `Lab.Creds.Manager/` 執行）
```bash
docker compose up -d --wait
dotnet ef database update --project src/Lab.Creds.Core
dotnet build Lab.Creds.Manager.slnx
dotnet test Lab.Creds.Manager.slnx
dotnet run --project src/Lab.Creds.Admin --urls http://localhost:5100 --environment Development
dotnet run --project src/Lab.Creds.WebApi --urls http://localhost:5200 --environment Development
```
