@ui
Feature: 後台帳號管理介面（Playwright E2E）

  Scenario: 管理員透過 /accounts 頁面新增帳號取得臨時密碼，並編輯與停用帳號
    Given 瀏覽器開啟後台首頁應顯示登入表單
    When 管理員在網頁輸入帳號密碼登入
    Then 網頁應顯示後台管理工作區
    When 管理員切換至帳號管理頁籤
    And 管理員透過網頁新增帳號 "ui-viewer" 顯示名稱 "UI 檢視者" 角色 "Viewer"
    Then 網頁應彈出一次性臨時密碼視窗並顯示 "ui-viewer"
    When 管理員關閉一次性臨時密碼視窗
    Then 帳號列表中應顯示 "ui-viewer" 與 "UI 檢視者" 且角色為 "Viewer"
    When 管理員透過網頁編輯帳號 "ui-viewer" 的顯示名稱為 "UI 檢視者（已更新）"
    Then 帳號列表中應顯示 "UI 檢視者（已更新）"
    When 管理員透過網頁將帳號 "ui-viewer" 停用
    Then 帳號 "ui-viewer" 在列表中應顯示為 "停用"

  Scenario: 密碼已過期的使用者登入後停留在變更密碼介面，更新後才能進入後台
    Given 資料庫中已存在密碼過期的帳號 "expired-ui" 密碼 "OldUiPass#123"
    When 瀏覽器開啟後台登入頁以帳號 "expired-ui" 密碼 "OldUiPass#123" 登入
    Then 網頁應停留在 "/change-password" 並顯示到期提示
    When 瀏覽器直接前往 "/systems"
    Then 網頁應停留在 "/change-password" 並顯示到期提示
    When 在變更密碼頁面以舊密碼 "OldUiPass#123" 更新為新密碼 "NewUiPass#456"
    Then 網頁應顯示後台管理工作區
