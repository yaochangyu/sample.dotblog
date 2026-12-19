# 02 - Core 資料模型、DbContext 與 Secret 加解密

Status: done
Blocked by: 01
Spec: [spec.md §3](../spec.md#3-資料模型postgresql)

## 任務範圍
在 `Lab.Creds.Core` 中實作所有資料庫 Entity、EF Core `DbContext`、初始 Migration，以及 HMAC Secret 專用的 AES-256-GCM 加解密服務。

## 實作要點
- 建立 Entity 類別：`SystemClient`（對應 `Systems`）、`ApiKey`、`Scope`、`ApiKeyScope`、`AuditLog`。
- 建立 `CredsDbContext` 與 EntityTypeConfiguration（Unique Index：`Systems.Code`、`ApiKeys.KeyId`、`Scopes.Name`；複合主鍵 `ApiKeyScopes(ApiKeyId, ScopeId)`）。
- 產出初始 EF Core Migration，支援啟動時自動或 CLI 套用。
- 實作 `ISecretProtector`（AES-256-GCM）：從組態讀取 Master Key，將明文 Secret 加密為 `nonce + ciphertext + tag`（Base64）並能解密還原；若密文遭竄改須拋出例外。

## 驗收條件
- [x] Migration 可成功套用至 PostgreSQL 並建立 5 張資料表與索引
- [x] `ISecretProtector` 可正確加解密且密文竄改時驗證失敗
- [x] 專案編譯通過
