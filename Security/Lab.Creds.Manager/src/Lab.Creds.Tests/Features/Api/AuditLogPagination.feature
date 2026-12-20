Feature: 稽核紀錄雙向游標分頁（Bidirectional Keyset Cursor）

  Background:
    Given 管理員已登入系統
    And 已建立啟用中的系統 "audit-page-sys"

  Scenario: 透過後端雙向游標往後與往前翻頁應維持一致順序
    Given 已連續建立 5 個 Scope 產生稽核紀錄
    When 管理員查詢稽核紀錄每頁 2 筆取得第 1 頁
    Then 回應狀態碼應為 200
    And 該頁應有 2 筆紀錄且 hasPrev 為 false 且 hasNext 為 true
    When 管理員使用 nextCursor 往後翻至第 2 頁
    Then 回應狀態碼應為 200
    And 該頁應有 2 筆紀錄且 hasPrev 為 true 且與第 1 頁無重複
    When 管理員使用 prevCursor 往前翻回第 1 頁
    Then 回應狀態碼應為 200
    And 該頁應與第 1 頁的 ID 順序完全一致且 hasPrev 為 false

  Scenario: 傳入不支援的 direction 參數應回傳 400
    When 管理員以 direction "sideways" 查詢稽核紀錄
    Then 回應狀態碼應為 400
