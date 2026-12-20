---
title: '[.NET] API Key 不夠用？用請求簽章 (Request Signing) 守住完整性與防重放'
abstract: <p>過去對外開放 API 時，最常見的做法是發一組靜態的 API Key 放在 HTTP Header 裡。這個做法簡單，但只要 Key 在傳輸紀錄、設定檔或記錄檔裡不小心外洩，任何人都能拿著這組字串直接呼叫端點，伺服器也無法確認請求內容在中途有沒有被改過。為了解決這個問題，實務上會在 API Key 之外再加上請求簽章 (Request Signing)：每一次請求都必須附上「用秘密金鑰算出來的簽章」，同時顧到身分驗證、請求完整性 (Integrity) 與防重放 (Anti-Replay)。</p>
keywords: ASP.NET Core Web API,Security
categories: Security
weblogName: 余小章 @ 大內殿堂
postId: 95297418-80ac-4c62-a01a-d027d9baf6f6
postDate: 2026-12-20T14:01:37.0000000
postStatus: 
dontInferFeaturedImage: false
stripH1Header: true
---
# [.NET] API Key 不夠用？用請求簽章 (Request Signing) 守住完整性與防重放

## 開發環境

- OS：Linux (Ubuntu)
- .NET SDK：10.0
- 資料庫：PostgreSQL 16
- 快取：Redis 7
- 套件：`Npgsql.EntityFrameworkCore.PostgreSQL`、`StackExchange.Redis`、`NSec.Cryptography`

---

## 1. 為什麼只靠 API Key 不夠？

靜態 API Key 本質上就是一把不會過期的萬能鑰匙，單獨使用時有三個缺口：

1. **憑證在網路上反覆傳送**：每次請求都把同一組 Secret 放進 Header，只要某個代理伺服器或記錄檔意外留存 Header，憑證就等於直接暴露。
2. **無法驗證請求有沒有被竄改**：API Key 只代表「你是誰」，不代表「你送出來的內容沒被改過」。請求中的金額、查詢條件或 HTTP Method 被改掉，伺服器無從察覺。
3. **缺少防重放機制**：攔截到一次合法請求後，攻擊者只要原封不動再送一次，就能重複建立訂單或觸發扣款。

NOTE：走 HTTPS / TLS 是基本前提，這裡討論的簽章是在 TLS 之上多加一層應用層的防線。就算請求經過多個內部 Gateway 或 Reverse Proxy 解密轉發，簽章依然能驗證資料沒有被改動。

---

## 2. 請求簽章的核心設計

這裡我把「所有呼叫端都要遵守的簽章要素」收斂成四個 HTTP Header 與一段固定格式的字串，這段字串稱為 Canonical String。

API 請求簽章與驗章流程，如下圖：

![API 請求簽章與驗章流程](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797775406.png.png)

必要的 HTTP Headers 如下：  
- `X-Key-Id`：對外公開的 Key 識別碼，讓伺服器知道要用哪一組金鑰與演算法來驗章。  
- `X-Timestamp`：Unix Epoch 秒數（UTC）。  
- `X-Nonce`：每次請求都不同的隨機字串，用來防止重複送出。  
- `X-Signature`：把 Canonical String 簽章後的 Base64 字串。

接下來定義 Canonical String 的組裝順序，這裡用 `\n` 串接六個欄位，把 Method、Path、排序後的 Query String、時間戳記、Nonce 與 Body 的 SHA-256 雜湊鎖在同一個簽章裡：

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

以這個格式來說，`GET` 沒有 Body 時，`bodyBytes` 是空陣列，雜湊結果固定；`POST`、`PUT`、`PATCH` 帶 JSON Body 時，伺服器必須先啟用 `Request.EnableBuffering()` 讀出原始位元組算雜湊，讀完再把 `Request.Body.Position` 設回 `0`，後面的端點才讀得到資料。至於 `DELETE` 通常沒有 Body，但 Method 與 Path 都在第一、二行，所以攻擊者無法把攔截到的 `GET /api/orders/1` 簽章直接換成 `DELETE /api/orders/1` 重送。

### 防重放檢查

簽章只能保證內容沒被改過，同一份合法請求被重送，簽章一樣會通過，所以需要再加兩層檢查：  
1. 檢查 `X-Timestamp` 與伺服器當下時間的差距必須在 ±300 秒（5 分鐘）之內，超過就直接回傳 `401`。  
2. 透過 Redis 的 `SET nonce:{keyId}:{nonce} 1 EX 300 NX` 原子寫入，如果回傳 `false`，代表這組 Nonce 在 5 分鐘內已經用過，直接判定為重放攻擊。

NOTE：這裡對 Redis 異常採用 Fail-Closed 原則，也就是 Redis 連不上時寧願拒絕請求，也不讓防重放檢查被繞過。

---

## 3. 對稱式 HMAC-SHA256 與非對稱簽章怎麼選？

伺服器是依 `KeyId` 各自決定驗章演算法（下一章會看到完整的驗章流程），所以同一個系統可以同時存在兩種路線的金鑰：

| 比較項目 | HMAC-SHA256（對稱式） | ECDSA P-256 / ED25519（非對稱式） |
| --- | --- | --- |
| 金鑰保管 | 雙方共享同一把 Secret | 呼叫端留私鑰，伺服器只存公鑰 |
| 運算效能 | 最快 | 略慢於 HMAC，一般 API 用起來差異不大 |
| 伺服器資料外洩風險 | 若 Secret 外洩，攻擊者可偽造簽章 | 伺服器只有公鑰，外洩也無法偽造簽章 |
| 不可否認性 | 無（雙方都能簽出一樣的章） | 有（只有持有私鑰的一方簽得出來） |

以 HMAC-SHA256 來說，伺服器必須拿得到原始 Secret 才能算出預期雜湊值做比對，所以資料庫不能只存單向 Hash，而是要用 AES-256-GCM 加密儲存，驗章時再解密。

### 非對稱金鑰的頒發方式

非對稱金鑰可以支援兩種頒發模式：

1. **呼叫端自備公鑰**：呼叫端自己用 OpenSSL 產出金鑰對，只把公鑰 PEM 貼進管理後台，伺服器完全不碰私鑰。
2. **後台代產金鑰對**：只將公鑰存進資料庫，私鑰只在頒發當下顯示一次讓對方下載，關閉視窗就取不回來。

第一種模式因為公鑰來自呼叫端，後台頒發或重發時會先經過 `ValidatePublicKeyPem`，驗證 SPKI PEM 格式是否符合 `ECDSA-P256` 或 `ED25519`，避免把無效的公鑰寫進資料庫。

---

## 4. 伺服器怎麼驗章？

前兩章講的是呼叫端要送什麼、金鑰種類怎麼選，這一章換成伺服器的視角，看收到請求後依序做哪些事。

API 端金鑰狀態檢查與演算法分派流程，如下圖：

![API 端金鑰狀態檢查與演算法分派流程](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797775842.png.png)

整個流程可以拆成四個步驟：

1. **取得 Key 資料**：從 `X-Key-Id` 透過 `IApiKeyCache` 優先讀取 Redis 快取（`apikey:{keyId}`），Cache Miss 時再回查 PostgreSQL `ApiKeys` 資料表，取得 `Algorithm`、`EncryptedSecret`、`PublicKeyPem`、`Status` 與 `EnabledScopes`。
2. **檢查 Key 狀態**：進入密碼學運算之前，先確認這把 Key 本身合法有效，任一條件不符就回傳 `401`。
3. **防重放檢查**：通過狀態檢查後，才執行第 2 章的時間窗口與 Nonce 檢查。
4. **依演算法驗章**：組出 Canonical String，再交給對應的演算法驗證 `X-Signature`。

### Key 狀態檢查

`SignatureAuthenticationHandler` 會依序判斷下列條件，對應的錯誤代碼如下：

1. **Key 是否存在**：查無此 `X-Key-Id` → `invalid_key`。
2. **所屬系統是否啟用**：系統總開關關閉（`!SystemIsEnabled`）→ `system_disabled`。
3. **Key 是否已註銷**：狀態為 `Revoked` → `key_revoked`。
4. **Key 是否已過期**：`ExpiresAt <= now`（包含 Rotate 寬限期到期）→ `key_expired`。

### 依演算法分派

呼叫端**不需要**（也不應該）在 Header 指定演算法，伺服器直接以資料庫記錄的 `apiKey.Algorithm` 分派驗章，而不是信任請求帶來的參數，避免攻擊者發動演算法混淆／降級攻擊：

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

三種演算法在驗證時的做法各自如下：

- **HMAC-SHA256**：用 `ISecretProtector.Unprotect` 解密出明文 Secret，重算 `HMACSHA256.HashData`，再用 `CryptographicOperations.FixedTimeEquals` 做固定時間比對，避免計時攻擊 (Timing Attack)。
- **ECDSA-P256**：透過 .NET 內建 `ECDsa.Create()` + `ImportFromPem` 載入公鑰，以 SHA-256 與 IEEE P1363 格式（`DSASignatureFormat.IeeeP1363FixedFieldConcatenation`）執行 `VerifyData`。
- **ED25519**：透過 `NSec.Cryptography` 匯入 SPKI PEM 公鑰（`KeyBlobFormat.PkixPublicKeyText`），再呼叫 `SignatureAlgorithm.Ed25519.Verify` 驗章。

---

## 5. 受保護的 Demo API 實作 (`Lab.Creds.WebApi`)

光看驗章流程比較抽象，這裡我另外準備了一支受保護的前台示範服務 `Lab.Creds.WebApi`，用來模擬實際業務 API 如何串接前面提到的簽章驗證與 Scope 授權。

Demo API 拆成公開與受保護兩類端點，這裡用一張表整理各個端點的保護策略：

| 端點 | 所需 Scope | 保護重點 |
| --- | --- | --- |
| `GET /health` | 無 | 公開健康檢查，不需簽章 |
| `GET /api/orders`、`GET /api/orders/{orderId}` | `orders:read` | 簽章鎖定 Method、Path 與排序後的 Query String，搭配唯讀權限 |
| `POST /api/orders` | `orders:write` | 驗證 Raw Body SHA-256；Nonce 讓同一筆請求無法重送，避免重複建單 |
| `PUT /api/orders/{orderId}` | `orders:write` | 驗證 Raw Body SHA-256，並檢查訂單的 `OwnerSystemId` 是否屬於該系統 |
| `PATCH /api/orders/{orderId}` | `orders:write` | 僅允許白名單欄位（`amount`、`note`）部分更新，同時檢查資源歸屬 |
| `DELETE /api/orders/{orderId}` | `orders:delete` | 獨立出高風險刪除 Scope，並靠簽章中的 Method 防止把 `GET` 請求改造成 `DELETE` 重送 |

在 ASP.NET Core 端點註冊時，透過 `.RequireAuthorization("Scope:...")` 就能同時套上簽章驗證與細粒度的 Scope 檢查。底下示範 `PATCH` 與 `DELETE` 的寫法，重點在於驗完簽章後，業務層還是要自己守住「資源歸屬」與「欄位白名單」：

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

NOTE：簽章加上 Scope 只能證明「這把 Key 有權呼叫這類端點」，針對特定 ID 的 `PUT`、`PATCH`、`DELETE` 仍要在業務邏輯檢查 `OwnerSystemId`，才能真正防範越權存取 (IDOR)。

### 不用逐一 `AddPolicy` 的動態 Scope 授權

動態 Scope 授權與資源歸屬（IDOR）檢查流程，如下圖：

![動態 Scope 授權與資源歸屬（IDOR）檢查流程](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797775993.png.png)

在 ASP.NET Core 中，端點寫了 `.RequireAuthorization("Scope:orders:write")`，授權機制會去找「事先註冊好」的同名 Policy；沒註冊的話，執行到該端點就會拋出 `InvalidOperationException`（找不到 Policy）。如果每個 Scope 都要在 `Program.cs` 手動寫一次 `options.AddPolicy(...)`，後台每新增一個 Scope，前台就得跟著改程式，很容易漏掉。

這裡透過自訂的 `ScopePolicyProvider` 與 `ScopeAuthorizationHandler` 在執行期動態解析：Policy 名稱以 `Scope:` 開頭時，現場組出 `AuthorizationPolicy`，拆出後面的 Scope 名稱，再由 `ScopeAuthorizationHandler` 比對 `ClaimsPrincipal` 裡的 `scope` Claim。其他名稱的 Policy 仍交回 `base.GetPolicyAsync` 處理；若是 MVC Controller，也可以直接掛 `[RequireScope("orders:write")]`。

底下是 `ScopePolicyProvider` 的實作：

```csharp
// 攔截 "Scope:xxx" 動態建立 Policy，免去在 Program.cs 逐一註冊
public sealed class ScopePolicyProvider(IOptions<AuthorizationOptions> options)
    : DefaultAuthorizationPolicyProvider(options)
{
    public const string PolicyPrefix = "Scope:";

    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(PolicyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var scope = policyName[PolicyPrefix.Length..];
            var policy = new AuthorizationPolicyBuilder(SignatureAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser()
                .AddRequirements(new ScopeRequirement(scope))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        return base.GetPolicyAsync(policyName);
    }
}
```

---

## 6. 金鑰生命週期、Scope 授權與稽核

簽章機制上線後，後續維運常會遇到四個問題：金鑰要輪替怎麼辦、權限怎麼切分、註銷後怎麼立刻失效，以及失敗的請求怎麼追蹤。

1. **重發寬限期 (Rotation Grace Period)**：直接把舊 Key 停用，線上呼叫端會瞬間失敗，所以重發 Key 時可以設定寬限期（例如 24 小時），讓新舊兩把 Key 在過渡期間都能通過驗章，到期後舊 Key 自動失效。
2. **動態 Scope 授權**：把 Scope（如 `orders:read`、`orders:write`、`orders:delete`）綁在每一把 Key 上，調整 Scope 時只需要更新關聯表並清除 Redis 快取，不用重新頒發整把 Key。
3. **註銷即時失效**：前台會把 Key 資訊快取在 Redis，所以後台執行註銷、停用系統或修改 Scope 時，必須同步刪除對應的 `apikey:{keyId}` 快取，前台才能做到秒級生效。
4. **失敗稽核**：當合法的 `KeyId` 發生驗章失敗 (`401`) 或權限不足 (`403`) 時，會寫入稽核紀錄方便事後追查；找不到 `KeyId` 的匿名掃描請求則直接擋掉、不寫資料庫，避免稽核表被惡意請求塞滿。

---

## 7. 管理後台實作 (`Lab.Creds.Admin`)

前面談到的金鑰頒發、輪替、Scope 控管與稽核追蹤，全部整合在同源託管的 `Lab.Creds.Admin` 管理後台。後台使用 HttpOnly Cookie 驗證，並把系統／Key／Scope 操作與帳號權限分開控管。

### 1. 登入與帳號管理 (`/login`、`/accounts`)

後台的帳號存放在資料庫，分成三種角色：

- `SuperAdmin`：含帳號管理。
- `Admin`：系統與金鑰管理。
- `Viewer`：唯讀檢視。

密碼採用 180 天效期政策，到期前 14 天開始提示；首次登入或被重設密碼後，會強制要求變更密碼。停用帳號或重設密碼時，則透過 `SecurityStamp` 讓舊的登入階段立即失效。

後台管理員登入畫面，如下圖：

![後台管理員登入畫面](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797776055.png.png)

帳號清單與角色、密碼到期狀態，如下圖：

![帳號清單與角色、密碼到期狀態](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797776088.png.png)

### 2. 系統、API Key 與 Scope 管理 (`/systems`)

左側列出所有呼叫端系統，選定系統後，右側透過 `API Keys` 與 `Scopes` 子分頁切換：  
- **API Keys 子分頁**：標示每把 Key 的演算法（`HMAC-SHA256` / `ECDSA-P256` / `ED25519`）、憑證提示、使用對象（`Owner`）、聯繫方式（`Contact`）與已授權的 Scopes；點選「編輯」可以在單一視窗調整使用對象、聯繫方式與 Scopes，變更後會立即清除 Redis 快取，不必重發 Key。  
- **Scopes 子分頁**：集中維護該系統的 Scope 目錄（新增、編輯、啟停與刪除）。

系統管理與 API Keys 子分頁，如下圖：

![系統管理與 API Keys 子分頁](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797776114.png.png)

系統管理與 Scopes 子分頁，如下圖：

![系統管理與 Scopes 子分頁](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797776136.png.png)

### 3. 稽核紀錄 (`/audit`)

下列事件都會寫入 `AuditLogs`：  
- 後台管理異動：建系統、發 Key、重發、註銷、編輯資訊與 Scopes、帳號變更、登入失敗。  
- 前台識別到合法 `KeyId` 的授權失敗：`AuthFailed`、`ScopeDenied`。

稽核頁支援依操作類型篩選，並使用雙向 Keyset Cursor 分頁。

稽核紀錄與雙向游標分頁，如下圖：

![稽核紀錄與雙向游標分頁](https://dotblogsfile.blob.core.windows.net/user/余小章/95297418-80ac-4c62-a01a-d027d9baf6f6/1797776166.png.png)

---

## 心得

加上請求簽章之後，API 授權不再只是「認一組固定字串」，而是能同時確保身分、資料完整性與時間有效性。至於演算法怎麼選：

- **一般 B2B 串接或內部微服務**：優先用 `HMAC-SHA256`，實作簡單、效能最好。
- **高敏感的金融、醫療，或不想在伺服器端保管對稱金鑰的場景**：改用 `ECDSA P-256` 或 `ED25519`，由呼叫端自行保管私鑰，伺服器只留公鑰驗章。
- **維運配套不可少**：一開始就把 Key 輪替寬限期、Redis 快取主動清除與細粒度 Scope 考慮進去，日後換金鑰才不會讓整合方跟著停擺。

完整代碼位置: https://github.com/yaochangyu/sample.dotblog/tree/master/Security/Lab.Creds.Manager
