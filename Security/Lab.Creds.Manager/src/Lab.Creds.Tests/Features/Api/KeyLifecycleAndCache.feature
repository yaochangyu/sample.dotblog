Feature: Key 生命週期（重發寬限期、註銷與系統停用）與 Redis 快取即時失效

  Background:
    Given 管理員已登入系統
    And 已建立啟用中的系統 "lifecycle-service"
    And 已建立 Scope "orders:read"
    And 為系統頒發一把 "HMAC-SHA256" Key 並授予 Scope "orders:read"

  Scenario: 重發 Key 並設定寬限期時新舊 Key 在寬限期內皆可用，過期後舊 Key 失效
    When 管理員重發該 Key 並設定寬限期為 60 秒
    And 呼叫端使用舊 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 200
    When 呼叫端使用新 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 200
    When 系統時間推進 65 秒
    And 呼叫端使用舊 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "key_expired"

  Scenario: 重發 Key 且寬限期為 0 秒時舊 Key 立即失效
    Given 呼叫端已使用該 Key 成功呼叫 GET "/api/orders" 寫入快取
    When 管理員重發該 Key 並設定寬限期為 0 秒
    And 呼叫端使用舊 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "key_revoked"

  Scenario: 註銷 Key 後即使先前已快取仍應立即失效，恢復啟用後可再次呼叫
    Given 呼叫端已使用該 Key 成功呼叫 GET "/api/orders" 寫入快取
    When 管理員註銷該 Key 原因為 "compromised"
    And 呼叫端使用該 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "key_revoked"
    When 管理員恢復啟用該 Key
    And 呼叫端使用該 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 200

  Scenario: 停用系統後旗下已快取的 Key 應立即失效
    Given 呼叫端已使用該 Key 成功呼叫 GET "/api/orders" 寫入快取
    When 管理員停用系統
    And 呼叫端使用該 Key 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "system_disabled"
