Feature: API 簽章驗證（HMAC-SHA256、ECDSA-P256、ED25519）

  Background:
    Given 管理員已登入系統
    And 已建立啟用中的系統 "billing-service"
    And 已建立 Scope "orders:read" 與 "orders:write"

  Scenario: 使用 HMAC-SHA256 頒發的 Key 簽章呼叫受保護端點成功
    Given 為系統頒發一把 "HMAC-SHA256" Key 並授予 Scope "orders:read"
    When 呼叫端使用該 Key 簽章發送 GET "/api/orders?status=paid&page=1"
    Then 回應狀態碼應為 200

  Scenario: 使用客戶端上傳公鑰的 ECDSA-P256 Key 簽章呼叫成功
    Given 客戶端自行產生 "ECDSA-P256" 金鑰對並上傳公鑰為系統頒發 Key 授予 Scope "orders:write"
    When 呼叫端使用該 Key 簽章發送 POST "/api/orders" 並帶入 JSON Body '{"orderId":"ORD-001","amount":100}'
    Then 回應狀態碼應為 200

  Scenario: 使用後台代產金鑰的 ED25519 Key 簽章呼叫成功
    Given 為系統頒發一把後台代產的 "ED25519" Key 並授予 Scope "orders:read"
    When 呼叫端使用該 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 200

  Scenario: 請求的簽章遭到竄改時應回傳 401 並記錄 AuthFailed 稽核
    Given 為系統頒發一把 "HMAC-SHA256" Key 並授予 Scope "orders:read"
    When 呼叫端使用竄改後的簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "invalid_signature"
    And 稽核紀錄應包含該 Key 的 "AuthFailed" 事件

  Scenario: 使用不存在的 X-Key-Id 發送請求應回傳 401 且不寫入稽核紀錄
    When 呼叫端使用不存在的 KeyId "ak_live_unknown0000" 發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "invalid_key"
    And 稽核紀錄不應包含 "ak_live_unknown0000" 的 "AuthFailed" 事件

  Scenario: 使用 PUT、PATCH 與 DELETE 簽章呼叫受保護端點皆應成功
    Given 已建立 Scope "orders:delete"
    And 為系統頒發一把 "HMAC-SHA256" Key 並授予多個 Scope "orders:read,orders:write,orders:delete"
    When 呼叫端使用該 Key 簽章發送 PUT "/api/orders/ORD-001" 並帶入 JSON Body '{"amount":500,"note":"replaced"}'
    Then 回應狀態碼應為 200
    When 呼叫端使用該 Key 簽章發送 PATCH "/api/orders/ORD-001" 並帶入 JSON Body '{"amount":650}'
    Then 回應狀態碼應為 200
    When 呼叫端使用該 Key 簽章發送 DELETE "/api/orders/ORD-001"
    Then 回應狀態碼應為 200

  Scenario: 攔截 GET 請求的簽章並竄改 HTTP Method 為 DELETE 發送時應回傳 401
    Given 為系統頒發一把 "HMAC-SHA256" Key 並授予 Scope "orders:read"
    When 呼叫端以 GET 計算 "/api/orders/ORD-001" 的簽章卻改以 DELETE 發送
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "invalid_signature"
