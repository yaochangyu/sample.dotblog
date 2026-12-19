Feature: Key Scope 動態授權控管

  Background:
    Given 管理員已登入系統
    And 已建立啟用中的系統 "scope-service"
    And 已建立 Scope "orders:read" 與 "orders:write"
    And 為系統頒發一把 "HMAC-SHA256" Key 並授予 Scope "orders:read"

  Scenario: 缺乏端點所需 Scope 時應回傳 403，動態補齊 Scope 後立即生效
    Given 呼叫端已使用該 Key 成功呼叫 GET "/api/orders" 寫入快取
    When 呼叫端使用該 Key 簽章發送 POST "/api/orders" 並帶入 JSON Body '{"orderId":"ORD-002","amount":200}'
    Then 回應狀態碼應為 403
    And 錯誤代碼應為 "insufficient_scope"
    And 稽核紀錄應包含該 Key 的 "ScopeDenied" 事件
    When 管理員為該 Key 更新 Scope 為 "orders:read,orders:write"
    And 呼叫端使用該 Key 簽章發送 POST "/api/orders" 並帶入 JSON Body '{"orderId":"ORD-002","amount":200}'
    Then 回應狀態碼應為 200
    When 呼叫端使用該 Key 簽章發送 DELETE "/api/orders/ORD-001"
    Then 回應狀態碼應為 403
    And 錯誤代碼應為 "insufficient_scope"
