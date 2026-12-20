using System.Net.Http.Json;
using System.Text.Json;
using Lab.Creds.Core.Signing;
using Lab.Creds.Tests.Hooks;
using Lab.Creds.Tests.Support;
using Reqnroll;

namespace Lab.Creds.Tests.Steps;

[Binding]
public sealed class ApiSteps(ScenarioState state)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [Given("管理員已登入系統")]
    public async Task GivenAdminLoggedIn()
    {
        var resp = await state.AdminClient.PostAsJsonAsync("/api/admin/auth/login", new
        {
            username = ContainersFixture.AdminUsername,
            password = ContainersFixture.AdminPassword
        });
        resp.EnsureSuccessStatusCode();
    }

    [Given("已建立啟用中的系統 {string}")]
    public async Task GivenSystemCreated(string code)
    {
        var resp = await state.AdminClient.PostAsJsonAsync("/api/admin/systems", new
        {
            code,
            name = code,
            description = "BDD test system"
        });
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        state.SystemId = doc.GetProperty("id").GetGuid();
    }

    [Given("已建立 Scope {string} 與 {string}")]
    public async Task GivenTwoScopesCreated(string scope1, string scope2)
    {
        await CreateScopeAsync(scope1);
        await CreateScopeAsync(scope2);
    }

    [Given("已建立 Scope {string}")]
    public Task GivenSingleScopeCreated(string scope) => CreateScopeAsync(scope);

    [Given("為系統頒發一把 {string} Key 並授予 Scope {string}")]
    public Task GivenIssueKey(string algorithm, string scopeName) =>
        GivenIssueKeyWithScopes(algorithm, scopeName);

    [Given("為系統頒發一把 {string} Key 並授予多個 Scope {string}")]
    public async Task GivenIssueKeyWithScopes(string algorithm, string commaSeparatedScopes)
    {
        var scopeIds = commaSeparatedScopes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => state.Scopes[name])
            .ToArray();

        var resp = await state.AdminClient.PostAsJsonAsync($"/api/admin/systems/{state.SystemId}/keys", new
        {
            algorithm,
            scopeIds
        });
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var keyId = doc.GetProperty("keyId").GetString()!;
        var secret = doc.GetProperty("secret").GetString()!;

        state.PrimaryKey = new IssuedCredential(keyId, algorithm, secret);
    }

    [Given("客戶端自行產生 {string} 金鑰對並上傳公鑰為系統頒發 Key 授予 Scope {string}")]
    public async Task GivenIssueClientPublicKey(string algorithm, string scopeName)
    {
        var pair = AsymmetricKeyGenerator.Generate(algorithm);
        var scopeId = state.Scopes[scopeName];

        var resp = await state.AdminClient.PostAsJsonAsync($"/api/admin/systems/{state.SystemId}/keys", new
        {
            algorithm,
            scopeIds = new[] { scopeId },
            publicKeyPem = pair.PublicKeyPem
        });
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var keyId = doc.GetProperty("keyId").GetString()!;

        state.PrimaryKey = new IssuedCredential(keyId, algorithm, pair.PrivateKeyPem, pair.PublicKeyPem);
    }

    [Given("為系統頒發一把後台代產的 {string} Key 並授予 Scope {string}")]
    public async Task GivenIssueServerGeneratedAsymmetricKey(string algorithm, string scopeName)
    {
        var scopeId = state.Scopes[scopeName];
        var resp = await state.AdminClient.PostAsJsonAsync($"/api/admin/systems/{state.SystemId}/keys", new
        {
            algorithm,
            scopeIds = new[] { scopeId }
        });
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var keyId = doc.GetProperty("keyId").GetString()!;
        var privateKeyPem = doc.GetProperty("privateKeyPem").GetString()!;

        state.PrimaryKey = new IssuedCredential(keyId, algorithm, privateKeyPem);
    }

    [Given("呼叫端已使用該 Key 成功呼叫 GET {string} 寫入快取")]
    public async Task GivenKeyWarmedInCache(string path)
    {
        var resp = await state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Get,
            path,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());
        Assert.Equal(200, (int)resp.StatusCode);
    }

    [When("呼叫端使用該 Key 簽章發送 GET {string}")]
    public Task WhenSendSignedGet(string pathAndQuery) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Get,
            pathAndQuery,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用該 Key 簽章發送 DELETE {string}")]
    public Task WhenSendSignedDelete(string pathAndQuery) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Delete,
            pathAndQuery,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用該 Key 簽章發送 PUT {string} 並帶入 JSON Body {string}")]
    public Task WhenSendSignedPut(string path, string jsonBody) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Put,
            path,
            jsonBody: jsonBody,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用該 Key 簽章發送 PATCH {string} 並帶入 JSON Body {string}")]
    public Task WhenSendSignedPatch(string path, string jsonBody) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Patch,
            path,
            jsonBody: jsonBody,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端以 GET 計算 {string} 的簽章卻改以 DELETE 發送")]
    public Task WhenMethodSubstitutionGetToDelete(string path)
    {
        var now = TestHooks.TimeProvider.GetUtcNow();
        var timestamp = now.ToUnixTimeSeconds().ToString();
        var nonce = Guid.NewGuid().ToString("N");
        var getCanonical = CanonicalRequestBuilder.Build("GET", path, null, timestamp, nonce, []);
        var getSig = RequestSigner.Sign(state.PrimaryKey!.Algorithm, state.PrimaryKey.Credential, getCanonical);

        return state.SendSignedRequestAsync(
            state.PrimaryKey,
            HttpMethod.Delete,
            path,
            overrideTimestamp: timestamp,
            overrideNonce: nonce,
            overrideSignature: getSig);
    }

    [When("呼叫端使用該 Key 簽章發送 POST {string} 並帶入 JSON Body {string}")]
    public Task WhenSendSignedPost(string path, string jsonBody) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Post,
            path,
            jsonBody: jsonBody,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用竄改後的簽章發送 GET {string}")]
    public Task WhenSendTamperedSignature(string path) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Get,
            path,
            overrideSignature: Convert.ToBase64String(new byte[32]),
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用不存在的 KeyId {string} 發送 GET {string}")]
    public Task WhenSendWithUnknownKeyId(string unknownKeyId, string path)
    {
        var fakeCred = new IssuedCredential(unknownKeyId, "HMAC-SHA256", "sk_live_dummy_secret_value_123456");
        return state.SendSignedRequestAsync(
            fakeCred,
            HttpMethod.Get,
            path,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());
    }

    [When("呼叫端使用固定 Nonce {string} 簽章發送 GET {string}")]
    [When("呼叫端再次使用相同 Nonce {string} 簽章發送 GET {string}")]
    public Task WhenSendWithFixedNonce(string nonce, string path) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Get,
            path,
            overrideNonce: nonce,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用 {int} 秒前的 Timestamp 簽章發送 GET {string}")]
    public Task WhenSendWithExpiredTimestamp(int secondsAgo, string path)
    {
        var expiredTs = TestHooks.TimeProvider.GetUtcNow().AddSeconds(-secondsAgo).ToUnixTimeSeconds().ToString();
        return state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Get,
            path,
            overrideTimestamp: expiredTs);
    }

    [When("管理員重發該 Key 並設定寬限期為 {int} 秒")]
    public async Task WhenRotateKey(int gracePeriodSeconds)
    {
        var resp = await state.AdminClient.PostAsJsonAsync(
            $"/api/admin/keys/{state.PrimaryKey!.KeyId}/rotate",
            new { gracePeriodSeconds });
        resp.EnsureSuccessStatusCode();

        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var newKeyId = doc.GetProperty("keyId").GetString()!;
        var newSecret = doc.GetProperty("secret").GetString()!;
        state.SecondaryKey = new IssuedCredential(newKeyId, state.PrimaryKey.Algorithm, newSecret);
    }

    [When("呼叫端使用舊 Key 簽章發送 GET {string}")]
    public Task WhenSendWithOldKey(string path) =>
        state.SendSignedRequestAsync(
            state.PrimaryKey!,
            HttpMethod.Get,
            path,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("呼叫端使用新 Key 簽章發送 GET {string}")]
    public Task WhenSendWithNewKey(string path) =>
        state.SendSignedRequestAsync(
            state.SecondaryKey!,
            HttpMethod.Get,
            path,
            nowOverride: TestHooks.TimeProvider.GetUtcNow());

    [When("系統時間推進 {int} 秒")]
    public void WhenAdvanceTime(int seconds)
    {
        TestHooks.TimeProvider.Advance(TimeSpan.FromSeconds(seconds));
    }

    [When("管理員註銷該 Key 原因為 {string}")]
    public async Task WhenRevokeKey(string reason)
    {
        var resp = await state.AdminClient.PostAsJsonAsync(
            $"/api/admin/keys/{state.PrimaryKey!.KeyId}/revoke",
            new { reason });
        resp.EnsureSuccessStatusCode();
    }

    [When("管理員恢復啟用該 Key")]
    public async Task WhenActivateKey()
    {
        var resp = await state.AdminClient.PostAsync(
            $"/api/admin/keys/{state.PrimaryKey!.KeyId}/activate",
            null);
        resp.EnsureSuccessStatusCode();
    }

    [When("管理員停用系統")]
    public async Task WhenDisableSystem()
    {
        var resp = await state.AdminClient.PatchAsJsonAsync(
            $"/api/admin/systems/{state.SystemId}",
            new { isEnabled = false });
        resp.EnsureSuccessStatusCode();
    }

    [When("管理員為該 Key 更新 Scope 為 {string}")]
    public async Task WhenUpdateKeyScopes(string commaSeparatedScopes)
    {
        var scopeIds = commaSeparatedScopes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => state.Scopes[name])
            .ToArray();

        var resp = await state.AdminClient.PutAsJsonAsync(
            $"/api/admin/keys/{state.PrimaryKey!.KeyId}/scopes",
            new { scopeIds });
        resp.EnsureSuccessStatusCode();
    }

    [Then("回應狀態碼應為 {int}")]
    public void ThenStatusCodeShouldBe(int expectedStatusCode)
    {
        Assert.NotNull(state.LastResponse);
        Assert.Equal(expectedStatusCode, (int)state.LastResponse!.StatusCode);
    }

    [Then("錯誤代碼應為 {string}")]
    public void ThenErrorCodeShouldBe(string expectedErrorCode)
    {
        Assert.False(string.IsNullOrWhiteSpace(state.LastResponseBody));
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        var errorCode = doc.RootElement.GetProperty("errorCode").GetString();
        Assert.Equal(expectedErrorCode, errorCode);
    }

    [Then("稽核紀錄應包含該 Key 的 {string} 事件")]
    public async Task ThenAuditLogsShouldContainKeyAction(string action)
    {
        var resp = await state.AdminClient.GetAsync($"/api/admin/audit-logs?action={action}&targetId={state.PrimaryKey!.KeyId}");
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var items = doc.GetProperty("items");
        Assert.True(items.GetArrayLength() > 0);
    }

    [Then("稽核紀錄不應包含 {string} 的 {string} 事件")]
    public async Task ThenAuditLogsShouldNotContainTargetAction(string targetId, string action)
    {
        var resp = await state.AdminClient.GetAsync($"/api/admin/audit-logs?action={action}&targetId={targetId}");
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var items = doc.GetProperty("items");
        Assert.Equal(0, items.GetArrayLength());
    }

    private List<Guid> _page1Ids = [];
    private int _auditPageSize;
    private string? _lastNextCursor;
    private string? _lastPrevCursor;

    [Given("已連續建立 {int} 個 Scope 產生稽核紀錄")]
    public async Task GivenCreateMultipleScopes(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            await CreateScopeAsync($"audit:scope-{i}");
        }
    }

    [When("管理員查詢稽核紀錄每頁 {int} 筆取得第 1 頁")]
    public async Task WhenQueryAuditFirstPage(int pageSize)
    {
        _auditPageSize = pageSize;
        state.LastResponse = await state.AdminClient.GetAsync($"/api/admin/audit-logs?pageSize={pageSize}&direction=next");
        state.LastResponseBody = await state.LastResponse.Content.ReadAsStringAsync();
    }

    [When("管理員使用 nextCursor 往後翻至第 2 頁")]
    public async Task WhenQueryAuditNextPage()
    {
        Assert.False(string.IsNullOrWhiteSpace(_lastNextCursor));
        state.LastResponse = await state.AdminClient.GetAsync(
            $"/api/admin/audit-logs?pageSize={_auditPageSize}&direction=next&cursor={Uri.EscapeDataString(_lastNextCursor!)}");
        state.LastResponseBody = await state.LastResponse.Content.ReadAsStringAsync();
    }

    [When("管理員使用 prevCursor 往前翻回第 1 頁")]
    public async Task WhenQueryAuditPrevPage()
    {
        Assert.False(string.IsNullOrWhiteSpace(_lastPrevCursor));
        state.LastResponse = await state.AdminClient.GetAsync(
            $"/api/admin/audit-logs?pageSize={_auditPageSize}&direction=prev&cursor={Uri.EscapeDataString(_lastPrevCursor!)}");
        state.LastResponseBody = await state.LastResponse.Content.ReadAsStringAsync();
    }

    [When("管理員以 direction {string} 查詢稽核紀錄")]
    public async Task WhenQueryAuditWithDirection(string direction)
    {
        state.LastResponse = await state.AdminClient.GetAsync($"/api/admin/audit-logs?direction={Uri.EscapeDataString(direction)}");
        state.LastResponseBody = await state.LastResponse.Content.ReadAsStringAsync();
    }

    [Then("該頁應有 {int} 筆紀錄且 hasPrev 為 {word} 且 hasNext 為 {word}")]
    public void ThenAuditPageShouldHaveFlags(int expectedCount, string expectedHasPrev, string expectedHasNext)
    {
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        var root = doc.RootElement;
        var items = root.GetProperty("items");
        Assert.Equal(expectedCount, items.GetArrayLength());
        Assert.Equal(bool.Parse(expectedHasPrev), root.GetProperty("hasPrev").GetBoolean());
        Assert.Equal(bool.Parse(expectedHasNext), root.GetProperty("hasNext").GetBoolean());

        _page1Ids = items.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        _lastPrevCursor = root.GetProperty("prevCursor").ValueKind == JsonValueKind.String
            ? root.GetProperty("prevCursor").GetString()
            : null;
        _lastNextCursor = root.GetProperty("nextCursor").ValueKind == JsonValueKind.String
            ? root.GetProperty("nextCursor").GetString()
            : null;
    }

    [Then("該頁應有 {int} 筆紀錄且 hasPrev 為 {word} 且與第 1 頁無重複")]
    public void ThenAuditPage2ShouldHaveNoDuplicates(int expectedCount, string expectedHasPrev)
    {
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        var root = doc.RootElement;
        var items = root.GetProperty("items");
        Assert.Equal(expectedCount, items.GetArrayLength());
        Assert.Equal(bool.Parse(expectedHasPrev), root.GetProperty("hasPrev").GetBoolean());

        var page2Ids = items.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Empty(page2Ids.Intersect(_page1Ids));

        _lastPrevCursor = root.GetProperty("prevCursor").ValueKind == JsonValueKind.String
            ? root.GetProperty("prevCursor").GetString()
            : null;
        _lastNextCursor = root.GetProperty("nextCursor").ValueKind == JsonValueKind.String
            ? root.GetProperty("nextCursor").GetString()
            : null;
    }

    [Then("該頁應與第 1 頁的 ID 順序完全一致且 hasPrev 為 {word}")]
    public void ThenAuditPrevPageShouldMatchPage1(string expectedHasPrev)
    {
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        var root = doc.RootElement;
        var items = root.GetProperty("items");
        var actualIds = items.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(_page1Ids, actualIds);
        Assert.Equal(bool.Parse(expectedHasPrev), root.GetProperty("hasPrev").GetBoolean());
    }

    private async Task CreateScopeAsync(string name)
    {
        var resp = await state.AdminClient.PostAsJsonAsync("/api/admin/scopes", new
        {
            systemId = state.SystemId,
            name,
            description = $"Scope {name}"
        });
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        state.Scopes[name] = doc.GetProperty("id").GetGuid();
    }
}
