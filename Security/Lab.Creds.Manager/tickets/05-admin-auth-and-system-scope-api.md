# 05 - Admin 管理員認證與 System / Scope Catalog API

Status: done
Blocked by: 02, 04
Spec: [spec.md §6.1, §6.2](../spec.md#6-後台管理規格labcredsadmin)

## 任務範圍
建立 `Lab.Creds.Admin` 的管理員認證機制，以及系統（System）與 Scope Catalog 的 CRUD API。

## 實作要點
- 實作輕量管理員登入與認證：
  - `POST /api/admin/auth/login`、`POST /api/admin/auth/logout`、`GET /api/admin/auth/me`
  - 帳號密碼或 Admin Token 從設定檔讀取，核發 HttpOnly Cookie，保護 `/api/admin/**`。
- 實作系統管理端點：
  - `GET /api/admin/systems`
  - `POST /api/admin/systems`
  - `PATCH /api/admin/systems/{systemId}`（停用時一併清除該系統底下所有 Key 的 Redis 快取）
- 實作 Scope Catalog 端點：
  - `GET /api/admin/scopes`
  - `POST /api/admin/scopes`
  - `PATCH /api/admin/scopes/{scopeId}`
- 操作寫入 `AuditLogs`。

## 驗收條件
- [x] 未認證請求存取 `/api/admin/systems` 回傳 `401`
- [x] 可正常建立、查詢與啟停 System 與 Scope，並留下 AuditLog
- [x] 停用 System 時旗下 Key 快取會被清除
