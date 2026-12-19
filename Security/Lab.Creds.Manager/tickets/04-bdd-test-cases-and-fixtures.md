# 04 - BDD 測試案例設計與容器化 Fixture（Red Phase）

Status: done
Blocked by: 01
Spec: [spec.md §8](../spec.md#8-bdd-測試策略與案例分工labcredstests)

## 任務範圍
在實作 Admin 與 WebApi 功能前，先於 `Lab.Creds.Tests` 建立 **Reqnroll `.feature` 案例**、Step Definitions 骨架與 **Testcontainers 測試基礎設施**（盡量不使用 Mock Object，且 API 與 UI 案例不重複）。

## 實作要點
- **共用容器 Fixture（不 Mock DB/Redis）**：
  - 使用 `Testcontainers.PostgreSql` 與 `Testcontainers.Redis` 啟動真實 PostgreSQL 與 Redis 容器。
  - API 測試用 `WebApplicationFactory`（同時掛載 `Lab.Creds.Admin` 與 `Lab.Creds.WebApi`），注入真實容器連線字串與可調控的 `TimeProvider`。
  - UI 測試用真實 Kestrel Server 啟動 `Lab.Creds.Admin`（連線至 Testcontainers），搭配 `Microsoft.Playwright` 驅動無頭瀏覽器。
- **API 層 BDD（`.feature`，測驗章、安全性邊界與資料聯動）**：
  - `ApiSignatureVerification.feature`：HMAC-SHA256、ECDSA-P256（上傳公鑰/代產）、ED25519（上傳公鑰/代產）頒發與呼叫成功；竄改 Method/Path/Query/Body/Signature 回傳 `401`。
  - `ReplayProtection.feature`：重複 `X-Nonce` 回傳 `401`；`X-Timestamp` 超出 ±300 秒回傳 `401`。
  - `KeyLifecycleAndCache.feature`：重發設寬限期內新舊 Key 皆可用、過期後舊 Key 失效；設 `0` 秒立即失效；註銷或停用系統後 Redis 快取即時清除回傳 `401`。
  - `ScopeAuthorization.feature`：無必要 Scope 回傳 `403`，動態補上 Scope 後立即回傳 `200`。
- **UI 層 BDD（`.feature`，專注 Playwright 瀏覽器互動，不重複 API 邊界）**：
  - `AdminPortal.feature`：管理員登入與未登入導向、建立系統與 Scope Catalog、頒發 Key 後顯示一次性 Secret/私鑰下載視窗（關閉後僅見遮罩）、執行重發/註銷/編輯 Scope 後畫面狀態與稽核紀錄更新。

## 驗收條件
- [x] 所有 `.feature` 案例與 Step Definitions 編譯通過，案例設計無 API/UI 重複
- [x] 執行 `dotnet test` 可正確啟動 Testcontainers，呈現預期紅燈（待 05～08 實作轉綠）
