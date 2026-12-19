# [.NET] 為什麼 API 授權除了 API Key，還需要加上請求簽章 (Request Signing)？

過去對外開放 API 時，最常見的做法就是發一組靜態的 API Key 放在 HTTP Header 裡。這個做法簡單，但是只要 Key 在傳輸紀錄、設定檔或日誌裡不小心外洩，任何人都能拿著這組字串直接呼叫端點，而且伺服器也無法確認請求內容在中途有沒有被改過。為了解決這個問題，實務上會在 API Key 之外再加上請求簽章 (Request Signing)，讓每一次請求都必須附上「用秘密金鑰算出來的簽章」，同時保護身分驗證、請求完整性 (Integrity) 與防重放 (Anti-Replay)。

## 開發環境

- OS：Linux (Ubuntu)
- .NET SDK：10.0
- 資料庫：PostgreSQL 16
- 快取：Redis 7
- 套件：`Npgsql.EntityFrameworkCore.PostgreSQL`、`StackExchange.Redis`、`NSec.Cryptography`

---

## 1. 為什麼只靠 API Key 不夠？

靜態 API Key 本質上就像一把不會過期的萬能鑰匙，單獨使用時會有三個明顯的缺口：

1. **憑證在網路上反覆傳送**：每次請求都把同一組 Secret 放進 Header，只要有某個代理伺服器或記錄檔意外留存 Header，憑證就等於直接暴露。
2. **無法驗證請求有沒有被竄改**：API Key 只代表「你是誰」，不代表「你送出來的內容沒被改過」。如果請求中的金額、查詢條件或 HTTP Method 被動過手腳，伺服器無從察覺。
3. **缺少防重放機制**：攔截到一次合法請求後，攻擊者只要原封不動再重送一次，就能重複建立訂單或觸發扣款。

NOTE：走 HTTPS / TLS 是基本前提，這裡討論的簽章是在 TLS 之上再多一層應用層的防線，就算請求經過多個內部 Gateway 或 Reverse Proxy 解密轉發，簽章依然能驗證資料沒有被改動。

---

## 2. 請求簽章的核心設計

這裡我把「所有呼叫端都要遵守的簽章要素」收斂成四個 HTTP Header 與一段固定格式的字串，稱為 Canonical String。

![API 請求簽章與驗章流程](assets/signature-verification-flow.svg)

必要的 HTTP Headers 如下：
- `X-Key-Id`：對外公開的 Key 識別碼，讓伺服器知道要用哪一組金鑰與演算法來驗章。
- `X-Timestamp`：Unix Epoch 秒數（UTC）。
- `X-Nonce`：每次請求都不同的隨機字串，用來防止重複送出。
- `X-Signature`：把 Canonical String 簽章後的 Base64 字串。

接下來要定義 Canonical String 的組裝順序，這裡用 `\n` 串接六個欄位，把 Method、Path、排序後的 Query String、時間戳記、Nonce 與 Body 的 SHA-256 雜湊全部鎖在一起：

```csharp
// 將請求的關鍵要素組裝成固定順序的 Canonical String，確保任何欄位被竄改都會影響簽章結果
public static string _01_組裝CanonicalString(
    string method,
    string path,
    string? queryString,
    string timestamp,
    string nonce,
    ReadOnlySpan<byte> bodyBytes)
{
    var normalizedMethod = method.Trim().ToUpperInvariant();
    var normalizedPath = string.IsNullOrEmpty(path) ? "/" : (path.StartsWith('/') ? path : "/" + path);
    var sortedQuery = NormalizeAndSortQuery(queryString);
    var bodyHash = Convert.ToBase64String(SHA256.HashData(bodyBytes));

    return $"{normalizedMethod}\n{normalizedPath}\n{sortedQuery}\n{timestamp}\n{nonce}\n{bodyHash}";
}
```

以這個格式來說，HTTP `GET` 沒有 Body 時，`bodyBytes` 就是空陣列（雜湊結果固定）；而 `POST`、`PUT`、`PATCH` 有 JSON Body 時，伺服器必須先啟用 `Request.EnableBuffering()` 讀出原始位元組算雜湊，讀完再把 `Request.Body.Position` 設回 `0`，後面的端點才讀得到資料。至於 `DELETE` 通常沒有 Body，但因為 `METHOD` 與 `PATH` 都在第一、二行，所以攻擊者也無法把攔截到的 `GET /api/orders/1` 簽章直接換成 `DELETE /api/orders/1` 重送。

在防重放的部分，收到請求時會做兩層檢查：
1. 檢查 `X-Timestamp` 與伺服器當下時間差距必須在 ±300 秒（5 分鐘）之內，超過就直接回傳 `401`。
2. 透過 Redis 的 `SET nonce:{keyId}:{nonce} 1 EX 300 NX` 原子寫入，如果回傳 `false`，代表這組 Nonce 在 5 分鐘內已經用過了，直接判定為重放攻擊。

NOTE：這裡對 Redis 異常採用 Fail-Closed 原則，也就是萬一 Redis 連不上時寧願拒絕請求，也不要讓防重放檢查被繞過。

---

## 3. 對稱式 HMAC-SHA256 與非對稱簽章怎麼選？

實務上常見的簽章金鑰有兩種路線，這裡把兩者做成「依 `KeyId` 各自決定演算法」的架構：

| 比較項目 | HMAC-SHA256（對稱式） | ECDSA P-256 / ED25519（非對稱式） |
|---|---|---|
| 金鑰保管 | 雙方共享同一把 Secret | 呼叫端留私鑰，伺服器只存公鑰 |
| 運算效能 | 極快 | 略慢於 HMAC，但日常 API 完全足夠 |
| 伺服器資料外洩風險 | 若 Secret 外洩，攻擊者可偽造簽章 | 伺服器只有公鑰，外洩也無法偽造簽章 |
| 不可否認性 | 無（雙方都能簽出一樣的章） | 有（只有持有私鑰的一方簽得出來） |

以 HMAC-SHA256 來說，伺服器端必須拿得到原始 Secret 才能算出預期雜湊值做比對，所以資料庫不能只存單向 Hash，而是要用 AES-256-GCM 加密儲存。驗章時解密出來計算後，必須使用固定時間比對 `CryptographicOperations.FixedTimeEquals` 避免計時攻擊 (Timing Attack)。

下面是驗證請求簽章的統一入口，演算法一律由伺服器依 `X-Key-Id` 查表決定，不信任呼叫端傳進來的任何演算法參數：

```csharp
// 依資料庫記錄的演算法分派驗章，避免呼叫端指定降級演算法
public bool _02_驗證請求簽章(
    string algorithm,
    string? encryptedSecret,
    string? publicKeyPem,
    string canonicalRequest,
    string signatureBase64)
{
    var signatureBytes = Convert.FromBase64String(signatureBase64);
    var data = Encoding.UTF8.GetBytes(canonicalRequest);

    return algorithm switch
    {
        "HMAC-SHA256" => VerifyHmac(encryptedSecret, data, signatureBytes),
        "ECDSA-P256" => VerifyEcdsaP256(publicKeyPem, data, signatureBytes),
        "ED25519" => VerifyEd25519(publicKeyPem, data, signatureBytes),
        _ => false
    };
}
```

至於非對稱金鑰的頒發方式，可以支援兩種模式：一種是呼叫端自己用 OpenSSL 產出金鑰對，只把公鑰 PEM 貼進管理後台（伺服器完全不碰私鑰）；另一種是由後台代產金鑰對，只將公鑰存進資料庫，私鑰只在頒發當下顯示一次讓對方下載，關閉視窗就再也取不回來。

---

## 4. 金鑰生命週期、Scope 授權與稽核

簽章機制上線後，後續維運常會遇到三個問題：金鑰要輪替怎麼辦、權限要怎麼切分、以及怎麼追蹤失敗請求。

1. **重發寬限期 (Rotation Grace Period)**：直接把舊 Key 停用會讓線上呼叫端瞬間噴錯，所以重發 Key 時可以設定寬限期（例如 24 小時），讓新舊兩把 Key 在過渡期間都能通過驗章，到期後舊 Key 自動失效。
2. **動態 Scope 授權**：把 Scope（如 `orders:read`、`orders:write`、`orders:delete`）綁在每一把 Key 上，而且調整 Scope 時只需要更新關聯表並清除 Redis 快取，不用重新頒發整把 Key。
3. **註銷即時失效與稽核紀錄**：前台雖然會把 Key 資訊快取在 Redis，但只要後台執行註銷、停用系統或修改 Scope，就同步刪除對應的 `apikey:{keyId}` 快取，確保前台秒級生效。除此之外，當合法的 `KeyId` 發生驗章失敗 (`401`) 或權限不足 (`403`) 時，也會寫入稽核紀錄方便事後追查；至於找不到 `KeyId` 的匿名掃描請求則直接擋掉不寫資料庫，避免稽核表被惡意請求撐爆。

---

## 5. 受保護的 Demo API 實作 (`Lab.Creds.WebApi`)

光看驗章流程比較抽象，這裡我另外準備了一支受保護的前台示範服務 `Lab.Creds.WebApi`，用來模擬實際業務 API 如何串接前面提到的簽章驗證與 Scope 授權。

整個 Demo API 拆成公開與受保護兩類端點，這裡用一張表整理各個 HTTP Method 對應的保護策略：

| 端點 | 所需 Scope | 保護重點 |
|---|---|---|
| `GET /health` | 無 | 公開健康檢查，不需簽章 |
| `GET /api/orders`、`GET /api/orders/{orderId}` | `orders:read` | 簽章鎖定 Method、Path 與排序後的 Query String，搭配唯讀權限 |
| `POST /api/orders` | `orders:write` | 驗證 Raw Body SHA-256 並檢查 Nonce 防重放，避免重複建單 |
| `PUT /api/orders/{orderId}` | `orders:write` | 驗證 Raw Body SHA-256，並檢查訂單的 `OwnerSystemId` 是否屬於該系統 |
| `PATCH /api/orders/{orderId}` | `orders:write` | 僅允許白名單欄位（`amount`、`note`）部分更新，同時檢查資源歸屬 |
| `DELETE /api/orders/{orderId}` | `orders:delete` | 獨立出高風險刪除 Scope，並靠簽章中的 `METHOD` 防止把 `GET` 請求改造成 `DELETE` 重送 |

在 ASP.NET Core 端點註冊時，只要透過 `.RequireAuthorization("Scope:...")` 就能把簽章驗證與細粒度 Scope 檢查套上去；底下示範 `PATCH` 與 `DELETE` 的寫法，重點在於驗完簽章後，業務層還是要自己守住「資源歸屬」與「欄位白名單」：

```csharp
// Demo API 端點註冊：簽章與 Scope 交給中介層驗證，端點內再檢查資源歸屬與欄位白名單
app.MapPatch("/api/orders/{orderId}", (string orderId, JsonElement patchBody, HttpContext ctx) =>
{
    if (!orders.TryGetValue(orderId, out var existing))
        return Results.NotFound();

    var systemId = ctx.User.FindFirst("system_id")?.Value;
    if (existing.OwnerSystemId is not null && existing.OwnerSystemId != systemId)
        return Results.Forbid();

    var amount = patchBody.TryGetProperty("amount", out var a) ? a.GetDecimal() : existing.Amount;
    var note = patchBody.TryGetProperty("note", out var n) ? (n.GetString() ?? existing.Note) : existing.Note;
    orders[orderId] = existing with { Amount = amount, Note = note };
    return Results.Ok(new { patched = true, order = orders[orderId] });
}).RequireAuthorization("Scope:orders:write");

app.MapDelete("/api/orders/{orderId}", (string orderId, HttpContext ctx) =>
{
    if (!orders.TryGetValue(orderId, out var existing))
        return Results.NotFound();

    var systemId = ctx.User.FindFirst("system_id")?.Value;
    if (existing.OwnerSystemId is not null && existing.OwnerSystemId != systemId)
        return Results.Forbid();

    orders.TryRemove(orderId, out _);
    return Results.Ok(new { deleted = true, orderId });
}).RequireAuthorization("Scope:orders:delete");
```

NOTE：簽章加上 Scope 只能證明「這把 Key 有權呼叫這類端點」，針對特定 ID 的 `PUT`、`PATCH`、`DELETE` 依然要在業務邏輯檢查 `OwnerSystemId`，這樣才能真正防範越權存取 (IDOR)。

---

## 心得

把請求簽章加上去之後，API 授權就不再只是「認一組固定字串」，而是能同時確保身分、資料完整性與時間有效性：

- **一般 B2B 串接或內部微服務**：優先用 `HMAC-SHA256`，實作簡單、效能最好。
- **高敏感金融、醫療或不想在伺服器端保管對稱密鑰的場景**：改用 `ECDSA P-256` 或 `ED25519`，讓呼叫端自行保管私鑰，伺服器只留公鑰驗章。
- **維運配套不可少**：一開始就把 Key 輪替寬限期、Redis 快取主動清除與細粒度 Scope 考慮進去，日後換鑰匙才不會讓整合方一起停擺。
