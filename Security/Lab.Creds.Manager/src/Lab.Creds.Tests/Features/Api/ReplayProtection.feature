Feature: 防重放攻擊（Timestamp 視窗與 Redis Nonce）

  Background:
    Given 管理員已登入系統
    And 已建立啟用中的系統 "replay-service"
    And 已建立 Scope "orders:read"
    And 為系統頒發一把 "HMAC-SHA256" Key 並授予 Scope "orders:read"

  Scenario: 重複使用相同 Nonce 發送請求應被拒絕
    When 呼叫端使用固定 Nonce "nonce-dup-001" 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 200
    When 呼叫端再次使用相同 Nonce "nonce-dup-001" 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "replay_detected"

  Scenario: Timestamp 超出正負 300 秒誤差視窗應被拒絕
    When 呼叫端使用 360 秒前的 Timestamp 簽章發送 GET "/api/orders"
    Then 回應狀態碼應為 401
    And 錯誤代碼應為 "timestamp_expired"
