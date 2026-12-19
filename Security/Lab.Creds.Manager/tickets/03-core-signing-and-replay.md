# 03 - Core 簽章驗章引擎與 Redis 防重放/快取

Status: done
Blocked by: 02
Spec: [spec.md §4](../spec.md#4-密碼學與請求簽章規範)

## 任務範圍
在 `Lab.Creds.Core` 中實作跨演算法共用的 Canonical Request 建構器、三種演算法的簽章/驗章器，以及 Redis Key 快取與 Nonce 防重放服務。

## 實作要點
- 實作 `CanonicalRequestBuilder`：依 `{METHOD}\n{PATH}\n{SORTED_QUERY}\n{TIMESTAMP}\n{NONCE}\n{BODY_SHA256_BASE64}` 規則組裝字串（含 Query 字典序排序與空 Body 處理）。
- 實作統一驗章介面 `ISignatureVerifier` 與三種演算法實作：
  - `HMAC-SHA256`（搭配 `ISecretProtector` 解密後使用 `CryptographicOperations.FixedTimeEquals` 比對）
  - `ECDSA-P256`（`ECDsa` + `SHA256`，SPKI 公鑰 PEM 載入）
  - `ED25519`（SPKI 公鑰 PEM 載入）
- 實作非對稱金鑰對產生器（支援產生 `ECDSA-P256` 與 `ED25519` 的 SPKI 公鑰 PEM 與 PKCS#8 私鑰 PEM）。
- 實作 `IApiKeyCache`（Redis `apikey:{keyId}` 讀寫與主動失效刪除）與 `IReplayProtector`（Timestamp ±300 秒檢查 + Redis `SET nonce:{keyId}:{nonce} 1 EX 300 NX`，Fail-Closed）。

## 驗收條件
- [x] Canonical String 規則在空 Query、多組 Query 排序、空 Body 與 JSON Body 下皆符合規格
- [x] 三種演算法（HMAC-SHA256 / ECDSA-P256 / ED25519）皆可完成簽章與驗章
- [x] Redis Nonce 重複送出會被拒絕，Key 快取清除後可強制回源 DB
