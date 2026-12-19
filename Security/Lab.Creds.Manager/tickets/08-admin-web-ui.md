# 08 - Admin 輕量管理介面（wwwroot 同源託管）

Status: done
Blocked by: 04, 05, 06
Spec: [spec.md §6.3](../spec.md#63-輕量管理頁面wwwroot)

## 任務範圍
在 `Lab.Creds.Admin/wwwroot` 建立輕量單頁管理介面（HTML + CSS + Vanilla JS），採同源託管並透過 `fetch('/api/admin/...')` 與後端互動，讓 Ticket 04 的 Playwright UI BDD 案例全數轉綠燈。

## 實作要點
- 登入介面與登出控制（處理 401 自動導回登入畫面）。
- 系統管理區塊：系統列表、新增系統、一鍵啟用/停用切換。
- Key 管理面板：
  - 顯示 KeyId、演算法、狀態（Active / Rotating / Revoked）、到期時間、已綁定 Scopes。
  - **頒發表單**：選擇演算法；非對稱演算法可切換「貼上公鑰 PEM」或「後台代產」；勾選 Scopes。
  - **一次性憑證視窗**：顯示頒發/重發後回傳的明文 Secret 或 Private Key PEM，提供「複製」與「下載 `.pem`」按鈕及警告提示。
  - **重發 / 註銷 / 編輯 Scopes** 操作流程與確認對話框。
- Scope Catalog 管理分頁：新增與啟停 Scope。
- 稽核紀錄檢視分頁：依操作類型或目標篩選。

## 驗收條件
- [x] Ticket 04 的 `AdminPortal.feature` Playwright UI BDD 案例全部通過（綠燈）
- [x] 一次性 Secret / Private Key 可複製與下載，關閉後無法再次檢視
