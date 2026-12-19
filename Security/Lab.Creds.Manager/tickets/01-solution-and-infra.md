# 01 - 建立 Solution 骨架與本地基礎設施

Status: done
Blocked by: None
Spec: [spec.md §2](../spec.md#2-系統架構與專案結構)

## 任務範圍
建立 `Lab.Creds.Manager` 的 .NET 10 Solution、四個專案骨架與本地 Docker 開發環境（PostgreSQL + Redis）。

## 實作要點
- 建立 `Lab.Creds.Manager/Lab.Creds.Manager.sln`。
- 建立以下專案（`net10.0`，`Nullable` 與 `ImplicitUsings` 啟用）：
  - `src/Lab.Creds.Core/Lab.Creds.Core.csproj`（Class Library）
  - `src/Lab.Creds.Admin/Lab.Creds.Admin.csproj`（Web API，參考 `Core`）
  - `src/Lab.Creds.WebApi/Lab.Creds.WebApi.csproj`（Web API，參考 `Core`）
  - `src/Lab.Creds.Tests/Lab.Creds.Tests.csproj`（xUnit + Reqnroll BDD 測試專案，參考 `Core`、`Admin`、`WebApi`）
- 安裝必要 NuGet 套件：
  - Core / Web：`Npgsql.EntityFrameworkCore.PostgreSQL`、`Microsoft.EntityFrameworkCore.Design`、`StackExchange.Redis`、`NSec.Cryptography`（若使用於 Ed25519）。
  - Tests：`Reqnroll`、`Reqnroll.xUnit`、`Microsoft.AspNetCore.Mvc.Testing`、`Testcontainers.PostgreSql`、`Testcontainers.Redis`、`Microsoft.Playwright`。
- 建立 `docker-compose.yml`（PostgreSQL + Redis，含健康檢查與固定開發埠/連線設定）。
- 設定 `Admin` 與 `WebApi` 的 `appsettings.Development.json` 連線字串與 Redis 設定。

## 驗收條件
- [x] `dotnet build Lab.Creds.Manager/Lab.Creds.Manager.sln` 成功無錯誤
- [x] `docker compose up -d` 可成功啟動 PostgreSQL 與 Redis 並通過 healthcheck
