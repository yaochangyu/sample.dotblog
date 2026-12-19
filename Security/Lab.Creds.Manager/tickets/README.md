# Lab.Creds.Manager 開發工作單（Tickets）

對應規格書：[spec.md](../spec.md)

> 採用 **BDD 先行（Red → Green）** 流程：Ticket 04 先撰寫所有 API 與 UI 的 `.feature` 案例（不使用 Mock Object，使用 Testcontainers + WebApplicationFactory / Playwright），後續 Tickets 05～08 逐一實作並讓對應案例轉為綠燈。

| 編號 | 標題 | 狀態 | 相依前置 | 檔案 |
|---|---|---|---|---|
| 01 | 建立 Solution 骨架與本地基礎設施 | `done` | — | [01-solution-and-infra.md](01-solution-and-infra.md) |
| 02 | Core 資料模型、DbContext 與 Secret 加解密 | `done` | 01 | [02-core-domain-and-dbcontext.md](02-core-domain-and-dbcontext.md) |
| 03 | Core 簽章驗章引擎與 Redis 防重放/快取 | `done` | 02 | [03-core-signing-and-replay.md](03-core-signing-and-replay.md) |
| 04 | BDD 測試案例設計與容器化 Fixture（Red Phase） | `done` | 01 | [04-bdd-test-cases-and-fixtures.md](04-bdd-test-cases-and-fixtures.md) |
| 05 | Admin 管理員認證與 System / Scope Catalog API | `done` | 02, 04 | [05-admin-auth-and-system-scope-api.md](05-admin-auth-and-system-scope-api.md) |
| 06 | Admin Key 生命週期 API（頒發、重發、註銷、Scope 指派） | `done` | 03, 04, 05 | [06-admin-key-lifecycle-api.md](06-admin-key-lifecycle-api.md) |
| 07 | WebApi 簽章驗證與 Scope 授權 | `done` | 03, 04 | [07-webapi-signature-auth-and-scope.md](07-webapi-signature-auth-and-scope.md) |
| 08 | Admin 輕量管理介面（wwwroot 同源託管） | `done` | 04, 05, 06 | [08-admin-web-ui.md](08-admin-web-ui.md) |
