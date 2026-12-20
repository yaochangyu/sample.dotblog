Feature: 後台帳號管理與角色權限（Admin / Viewer）

  Background:
    Given 管理員已登入系統

  Scenario: 新增 Viewer 帳號會產生一次性臨時密碼，首次登入強制變更後僅具唯讀權限
    When 管理員建立帳號 "viewer01" 顯示名稱 "唯讀檢視者" 角色 "Viewer"
    Then 回應狀態碼應為 201
    And 回應應包含一次性臨時密碼且資料庫中僅存雜湊
    When 登出後以帳號 "viewer01" 與其臨時密碼登入
    Then 回應狀態碼應為 200
    And 回應的 mustChangePassword 應為 true 且角色應為 "Viewer"
    When 呼叫後台查詢系統列表
    Then 回應狀態碼應為 403
    And 回應內容應包含 "PASSWORD_CHANGE_REQUIRED"
    When 以臨時密碼將密碼變更為 "ViewerNew#1234"
    Then 回應狀態碼應為 200
    When 呼叫後台查詢系統列表
    Then 回應狀態碼應為 200
    When 呼叫後台建立系統代碼 "viewer-deny-sys" 名稱 "不應成功"
    Then 回應狀態碼應為 403
    When 呼叫後台查詢帳號列表
    Then 回應狀態碼應為 403

  Scenario: 建立重複帳號名稱應回傳 409
    When 管理員建立帳號 "dupuser" 顯示名稱 "重複測試" 角色 "Viewer"
    Then 回應狀態碼應為 201
    When 管理員建立帳號 "dupuser" 顯示名稱 "重複測試二" 角色 "Viewer"
    Then 回應狀態碼應為 409

  Scenario: 停用帳號後無法再登入
    Given 管理員已建立並啟用帳號 "tempuser" 顯示名稱 "臨時帳號" 密碼 "TempPass#123" 角色 "Viewer"
    When 管理員將帳號 "tempuser" 設為停用
    Then 回應狀態碼應為 200
    When 登出後以帳號 "tempuser" 密碼 "TempPass#123" 登入
    Then 回應狀態碼應為 401

  Scenario: 不可停用自己或將自己從 SuperAdmin 降級
    When 管理員嘗試停用帳號 "admin"
    Then 回應狀態碼應為 400
    When 管理員嘗試將帳號 "admin" 角色改為 "Admin"
    Then 回應狀態碼應為 400

  Scenario: 一般 Admin 可管理系統但不可存取帳號管理 API
    Given 管理員已建立並啟用帳號 "normal-admin" 顯示名稱 "一般管理員" 密碼 "AdminPass#123" 角色 "Admin"
    When 登出後以帳號 "normal-admin" 密碼 "AdminPass#123" 登入
    Then 回應狀態碼應為 200
    When 呼叫後台建立系統代碼 "admin-allowed-sys" 名稱 "允許建立"
    Then 回應狀態碼應為 201
    When 呼叫後台查詢帳號列表
    Then 回應狀態碼應為 403

  Scenario: 管理員重設密碼會產生臨時密碼、踢出既有授權並強制下次變更
    Given 管理員已建立並啟用帳號 "kickuser" 顯示名稱 "踢出測試" 密碼 "KickOld#1234" 角色 "Viewer"
    And 另一個用戶端已用帳號 "kickuser" 密碼 "KickOld#1234" 登入
    When 管理員重設帳號 "kickuser" 的密碼
    Then 回應狀態碼應為 200
    And 回應應包含一次性臨時密碼且資料庫稽核紀錄包含 "AccountPasswordReset" 且不含該密碼
    When 另一個用戶端呼叫後台查詢系統列表
    Then 回應狀態碼應為 401
    When 登出後以帳號 "kickuser" 密碼 "KickOld#1234" 登入
    Then 回應狀態碼應為 401
    When 以帳號 "kickuser" 與其臨時密碼登入
    Then 回應狀態碼應為 200
    And 回應的 mustChangePassword 應為 true 且角色應為 "Viewer"

  Scenario: 密碼到期前 14 天內登入應回傳提醒旗標
    Given 管理員已建立並啟用帳號 "warnuser" 顯示名稱 "提醒測試" 密碼 "WarnPass#1234" 角色 "Viewer"
    When 系統時間快轉 170 天
    And 登出後以帳號 "warnuser" 密碼 "WarnPass#1234" 登入
    Then 回應狀態碼應為 200
    And 回應的 passwordExpiryWarning 應為 true 且 daysUntilPasswordExpiry 應為 10

  Scenario: 密碼超過 180 天強制變更且未變更前無法存取其他 API
    Given 管理員已建立並啟用帳號 "expireduser" 顯示名稱 "過期測試" 密碼 "Expired#1234" 角色 "Viewer"
    When 系統時間快轉 180 天
    And 登出後以帳號 "expireduser" 密碼 "Expired#1234" 登入
    Then 回應狀態碼應為 200
    And 回應的 passwordExpired 應為 true
    When 呼叫後台查詢系統列表
    Then 回應狀態碼應為 403
    And 回應內容應包含 "PASSWORD_EXPIRED"
    When 以舊密碼 "Expired#1234" 將密碼變更為 "FreshPass#5678"
    Then 回應狀態碼應為 200
    And 資料庫稽核紀錄應包含 "AccountPasswordChanged" 與 "AccountPasswordChanged" 且不含 "FreshPass#5678"
    When 呼叫後台查詢系統列表
    Then 回應狀態碼應為 200

  Scenario: 登入失敗應寫入稽核紀錄且不含明文密碼
    When 登出後以帳號 "admin" 密碼 "WrongSecret#999" 登入
    Then 回應狀態碼應為 401
    And 資料庫稽核紀錄應包含 "LoginFailed" 與 "LoginFailed" 且不含 "WrongSecret#999"
