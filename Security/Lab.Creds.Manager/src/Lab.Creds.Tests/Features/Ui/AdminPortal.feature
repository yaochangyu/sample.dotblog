@ui
Feature: 後台管理介面（Playwright E2E）

  Scenario: 管理員透過網頁登入後建立系統、Scope 與頒發 Key，並驗證一次性憑證與狀態變更
    Given 瀏覽器開啟後台首頁應顯示登入表單
    When 管理員在網頁輸入帳號密碼登入
    Then 網頁應顯示後台管理工作區
    When 管理員透過網頁建立系統代碼 "web-ui-sys" 名稱 "Web UI 測試系統"
    And 管理員透過網頁為系統建立 Scope "orders:read" 說明為 "讀取訂單"
    And 管理員在系統 "web-ui-sys" 下透過網頁頒發 "HMAC-SHA256" Key 並勾選 Scope "orders:read"
    Then 網頁應彈出一次性憑證視窗並顯示明文 Secret
    When 管理員關閉一次性憑證視窗並重新整理頁面
    Then 該 Key 在列表中應顯示為 "Active" 且僅見遮罩 Secret 提示
    When 管理員透過網頁註銷該 Key
    Then 該 Key 在列表中應顯示為 "Revoked"
    When 管理員透過網頁刪除該 Key
    Then 該系統下應已無任何 Key
    When 管理員切換至稽核紀錄頁籤
    Then 稽核紀錄應包含 "KeyIssued"、"KeyRevoked" 與 "KeyDeleted"
