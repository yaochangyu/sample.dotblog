using System.Net.Http.Json;
using System.Text.Json;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Lab.Creds.Tests.Hooks;
using Lab.Creds.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Reqnroll;

namespace Lab.Creds.Tests.Steps;

[Binding]
public sealed class AdminAccountSteps(ScenarioState state)
{
    private HttpClient? _secondClient;
    private readonly Dictionary<string, Guid> _accountIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tempPasswords = new(StringComparer.Ordinal);
    private string? _lastTempPassword;
    private string? _lastTargetUsername;

    private static CredsDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<CredsDbContext>()
            .UseNpgsql(TestHooks.PostgresConnectionString)
            .Options;
        return new CredsDbContext(options);
    }

    private async Task EnsureAccountIdLoadedAsync(string username)
    {
        if (_accountIds.ContainsKey(username)) return;
        await using var db = CreateDbContext();
        var id = await db.AdminUsers
            .Where(u => u.Username == username)
            .Select(u => u.Id)
            .FirstOrDefaultAsync();
        Assert.NotEqual(Guid.Empty, id);
        _accountIds[username] = id;
    }

    private async Task CaptureAsync(HttpResponseMessage response)
    {
        state.LastResponse = response;
        state.LastResponseBody = await response.Content.ReadAsStringAsync();
    }

    [When(@"管理員建立帳號 ""(.*)"" 顯示名稱 ""(.*)"" 角色 ""(.*)""")]
    public async Task CreateAccount(string username, string displayName, string role)
    {
        _lastTargetUsername = username;
        var res = await state.AdminClient.PostAsJsonAsync("/api/admin/accounts", new
        {
            username,
            displayName,
            role
        });
        await CaptureAsync(res);

        if (res.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(state.LastResponseBody!);
            _accountIds[username] = doc.RootElement.GetProperty("id").GetGuid();
            var tempPwd = doc.RootElement.GetProperty("temporaryPassword").GetString()!;
            _tempPasswords[username] = tempPwd;
            _lastTempPassword = tempPwd;
        }
    }

    [Given(@"管理員已建立並啟用帳號 ""(.*)"" 顯示名稱 ""(.*)"" 密碼 ""(.*)"" 角色 ""(.*)""")]
    public async Task SeedActiveAccount(string username, string displayName, string password, string role)
    {
        await using var db = CreateDbContext();
        var hasher = new PasswordHasher<AdminUser>();
        var now = TestHooks.TimeProvider.GetUtcNow();
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            Username = username,
            DisplayName = displayName,
            Role = role,
            IsEnabled = true,
            MustChangePassword = false,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            PasswordChangedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.AdminUsers.Add(user);
        await db.SaveChangesAsync();
        _accountIds[username] = user.Id;
    }

    [Then(@"回應應包含一次性臨時密碼且資料庫中僅存雜湊")]
    public async Task VerifyTemporaryPasswordHashed()
    {
        Assert.False(string.IsNullOrWhiteSpace(_lastTempPassword));
        Assert.True(_lastTempPassword!.Length >= 12);

        await using var db = CreateDbContext();
        var user = await db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Username == _lastTargetUsername);
        Assert.NotNull(user);
        Assert.True(user.MustChangePassword);
        Assert.NotEqual(_lastTempPassword, user.PasswordHash);
        Assert.DoesNotContain(_lastTempPassword, user.PasswordHash, StringComparison.Ordinal);
    }

    [When(@"登出後以帳號 ""(.*)"" 與其臨時密碼登入")]
    public async Task LogoutAndLoginWithTempPassword(string username)
    {
        await state.AdminClient.PostAsync("/api/admin/auth/logout", null);
        await LoginWithTempPassword(username);
    }

    [When(@"以帳號 ""(.*)"" 與其臨時密碼登入")]
    public async Task LoginWithTempPassword(string username)
    {
        var tempPwd = _tempPasswords[username];
        await LoginAs(username, tempPwd);
    }

    [When(@"登出後以帳號 ""(.*)"" 密碼 ""(.*)"" 登入")]
    public async Task LogoutAndLogin(string username, string password)
    {
        await state.AdminClient.PostAsync("/api/admin/auth/logout", null);
        await LoginAs(username, password);
    }

    [When(@"以帳號 ""(.*)"" 密碼 ""(.*)"" 登入")]
    public async Task LoginAs(string username, string password)
    {
        var res = await state.AdminClient.PostAsJsonAsync("/api/admin/auth/login", new
        {
            username,
            password
        });
        await CaptureAsync(res);
    }

    [Then(@"回應的 mustChangePassword 應為 true 且角色應為 ""(.*)""")]
    public void AssertMustChangePasswordAndRole(string expectedRole)
    {
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        Assert.True(doc.RootElement.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(expectedRole, doc.RootElement.GetProperty("role").GetString());
    }

    [When(@"以臨時密碼將密碼變更為 ""(.*)""")]
    public async Task ChangeFromTempPassword(string newPassword)
    {
        await ChangePassword(_lastTempPassword!, newPassword);
    }

    [When(@"呼叫後台查詢系統列表")]
    public async Task GetSystems()
    {
        var res = await state.AdminClient.GetAsync("/api/admin/systems");
        await CaptureAsync(res);
    }

    [When(@"呼叫後台建立系統代碼 ""(.*)"" 名稱 ""(.*)""")]
    public async Task PostSystem(string code, string name)
    {
        var res = await state.AdminClient.PostAsJsonAsync("/api/admin/systems", new { code, name });
        await CaptureAsync(res);
    }

    [When(@"呼叫後台查詢帳號列表")]
    public async Task GetAccounts()
    {
        var res = await state.AdminClient.GetAsync("/api/admin/accounts");
        await CaptureAsync(res);
    }

    [When(@"管理員將帳號 ""(.*)"" 設為停用")]
    [When(@"管理員嘗試停用帳號 ""(.*)""")]
    public async Task DisableAccount(string username)
    {
        await EnsureAccountIdLoadedAsync(username);
        var res = await state.AdminClient.PatchAsJsonAsync(
            $"/api/admin/accounts/{_accountIds[username]}",
            new { isEnabled = false });
        await CaptureAsync(res);
    }

    [When(@"管理員嘗試將帳號 ""(.*)"" 角色改為 ""(.*)""")]
    public async Task ChangeAccountRole(string username, string role)
    {
        await EnsureAccountIdLoadedAsync(username);
        var res = await state.AdminClient.PatchAsJsonAsync(
            $"/api/admin/accounts/{_accountIds[username]}",
            new { role });
        await CaptureAsync(res);
    }

    [When(@"管理員重設帳號 ""(.*)"" 的密碼")]
    public async Task ResetPassword(string username)
    {
        _lastTargetUsername = username;
        await EnsureAccountIdLoadedAsync(username);
        var res = await state.AdminClient.PostAsync(
            $"/api/admin/accounts/{_accountIds[username]}/reset-password",
            null);
        await CaptureAsync(res);

        if (res.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(state.LastResponseBody!);
            var tempPwd = doc.RootElement.GetProperty("temporaryPassword").GetString()!;
            _tempPasswords[username] = tempPwd;
            _lastTempPassword = tempPwd;
        }
    }

    [Then(@"回應應包含一次性臨時密碼且資料庫稽核紀錄包含 ""(.*)"" 且不含該密碼")]
    public async Task VerifyResetPasswordAudit(string action)
    {
        Assert.False(string.IsNullOrWhiteSpace(_lastTempPassword));
        await using var db = CreateDbContext();
        var logs = await db.AuditLogs.AsNoTracking().ToListAsync();
        Assert.Contains(logs, l => l.Action == action);
        Assert.DoesNotContain(logs, l => l.DetailJson.Contains(_lastTempPassword!, StringComparison.Ordinal));
    }

    [Then(@"資料庫稽核紀錄應包含 ""(.*)"" 與 ""(.*)"" 且不含 ""(.*)""")]
    public async Task VerifyAuditLogs(string action1, string action2, string forbiddenText)
    {
        await using var db = CreateDbContext();
        var logs = await db.AuditLogs.AsNoTracking().ToListAsync();
        Assert.Contains(logs, l => l.Action == action1);
        Assert.Contains(logs, l => l.Action == action2);
        Assert.DoesNotContain(logs, l => l.DetailJson.Contains(forbiddenText, StringComparison.Ordinal));
    }

    [Given(@"另一個用戶端已用帳號 ""(.*)"" 密碼 ""(.*)"" 登入")]
    public async Task SecondClientLogin(string username, string password)
    {
        _secondClient = TestHooks.CreateAdminClient();
        var res = await _secondClient.PostAsJsonAsync("/api/admin/auth/login", new { username, password });
        Assert.Equal(System.Net.HttpStatusCode.OK, res.StatusCode);
    }

    [When(@"另一個用戶端呼叫後台查詢系統列表")]
    public async Task SecondClientGetSystems()
    {
        var res = await _secondClient!.GetAsync("/api/admin/systems");
        await CaptureAsync(res);
    }

    [When(@"系統時間快轉 (\d+) 天")]
    public void AdvanceDays(int days)
    {
        TestHooks.TimeProvider.Advance(TimeSpan.FromDays(days));
    }

    [Then(@"回應的 passwordExpiryWarning 應為 true 且 daysUntilPasswordExpiry 應為 (\d+)")]
    public void AssertExpiryWarning(int expectedDays)
    {
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        Assert.True(doc.RootElement.GetProperty("passwordExpiryWarning").GetBoolean());
        Assert.Equal(expectedDays, doc.RootElement.GetProperty("daysUntilPasswordExpiry").GetInt32());
    }

    [Then(@"回應的 passwordExpired 應為 true")]
    public void AssertPasswordExpired()
    {
        using var doc = JsonDocument.Parse(state.LastResponseBody!);
        Assert.True(doc.RootElement.GetProperty("passwordExpired").GetBoolean());
    }

    [Then(@"回應內容應包含 ""(.*)""")]
    public void AssertResponseBodyContains(string expected)
    {
        Assert.NotNull(state.LastResponseBody);
        Assert.Contains(expected, state.LastResponseBody, StringComparison.Ordinal);
    }

    [When(@"以舊密碼 ""(.*)"" 將密碼變更為 ""(.*)""")]
    public async Task ChangePassword(string currentPassword, string newPassword)
    {
        var res = await state.AdminClient.PostAsJsonAsync("/api/admin/auth/change-password", new
        {
            currentPassword,
            newPassword
        });
        await CaptureAsync(res);
    }

    // ---------- UI (Playwright) ----------

    [When(@"管理員切換至帳號管理頁籤")]
    public async Task UiSwitchToAccountsTab()
    {
        await state.Page!.GetByTestId("tab-accounts").ClickAsync();
        await state.Page.GetByTestId("accounts-table").WaitForAsync();
    }

    [When(@"管理員透過網頁新增帳號 ""(.*)"" 顯示名稱 ""(.*)"" 角色 ""(.*)""")]
    public async Task UiCreateAccount(string username, string displayName, string role)
    {
        var page = state.Page!;
        await page.GetByTestId("open-create-account-modal-btn").ClickAsync();
        await page.GetByTestId("create-account-modal").WaitForAsync();
        await page.GetByTestId("account-username").FillAsync(username);
        await page.GetByTestId("account-display-name").FillAsync(displayName);
        await page.GetByTestId("account-role").SelectOptionAsync(role);
        await page.GetByTestId("create-account-confirm-btn").ClickAsync();
    }

    [Then(@"網頁應彈出一次性臨時密碼視窗並顯示 ""(.*)""")]
    public async Task UiAssertTempPasswordModal(string username)
    {
        var page = state.Page!;
        await page.GetByTestId("temp-password-modal").WaitForAsync();
        await Assertions.Expect(page.GetByTestId("temp-password-username")).ToHaveTextAsync(username);
        var tempPwd = await page.GetByTestId("temp-password-value").InnerTextAsync();
        Assert.True(tempPwd.Trim().Length >= 12);
    }

    [When(@"管理員關閉一次性臨時密碼視窗")]
    public async Task UiCloseTempPasswordModal()
    {
        var page = state.Page!;
        await page.GetByTestId("temp-password-modal-close").ClickAsync();
        await page.GetByTestId("temp-password-modal").WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Hidden
        });
    }

    [Then(@"^帳號列表中應顯示 ""(.*)"" 與 ""(.*)"" 且角色為 ""(.*)""$")]
    public async Task UiAssertAccountRow(string username, string displayName, string role)
    {
        var row = state.Page!.GetByTestId($"account-row-{username}");
        var text = await row.InnerTextAsync();
        Assert.Contains(username, text);
        Assert.Contains(displayName, text);
        Assert.Contains(role, text);
    }

    [When(@"管理員透過網頁編輯帳號 ""(.*)"" 的顯示名稱為 ""(.*)""")]
    public async Task UiEditAccountDisplayName(string username, string newDisplayName)
    {
        var page = state.Page!;
        await page.GetByTestId($"edit-account-btn-{username}").ClickAsync();
        await page.GetByTestId("edit-account-modal").WaitForAsync();
        await page.GetByTestId("edit-account-display-name").FillAsync(newDisplayName);
        await page.GetByTestId("edit-account-confirm-btn").ClickAsync();
        await page.GetByTestId("edit-account-modal").WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Hidden
        });
    }

    [Then(@"^帳號列表中應顯示 ""([^""]+)""$")]
    public async Task UiAssertAccountsTableContains(string expectedText)
    {
        var table = state.Page!.GetByTestId("accounts-table");
        var text = await table.InnerTextAsync();
        Assert.Contains(expectedText, text);
    }

    [When(@"管理員透過網頁將帳號 ""(.*)"" 停用")]
    public async Task UiDisableAccount(string username)
    {
        await state.Page!.GetByTestId($"toggle-account-btn-{username}").ClickAsync();
        await Assertions.Expect(state.Page.GetByTestId($"account-row-{username}")).ToContainTextAsync("停用");
    }

    [Then(@"帳號 ""(.*)"" 在列表中應顯示為 ""(.*)""")]
    public async Task UiAssertAccountStatus(string username, string expectedStatus)
    {
        var row = state.Page!.GetByTestId($"account-row-{username}");
        await Assertions.Expect(row).ToContainTextAsync(expectedStatus);
    }

    [Given(@"資料庫中已存在密碼過期的帳號 ""(.*)"" 密碼 ""(.*)""")]
    public async Task SeedExpiredAccount(string username, string password)
    {
        await using var db = CreateDbContext();
        var hasher = new PasswordHasher<AdminUser>();
        var now = TestHooks.TimeProvider.GetUtcNow();
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            Username = username,
            DisplayName = username,
            Role = AdminRoles.Viewer,
            IsEnabled = true,
            MustChangePassword = false,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            PasswordChangedAt = now.AddDays(-181),
            CreatedAt = now.AddDays(-200),
            UpdatedAt = now.AddDays(-181)
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.AdminUsers.Add(user);
        await db.SaveChangesAsync();
    }

    [When(@"瀏覽器開啟後台登入頁以帳號 ""(.*)"" 密碼 ""(.*)"" 登入")]
    public async Task UiLoginWithAccount(string username, string password)
    {
        var page = state.Page!;
        await page.GotoAsync($"{state.AdminBaseUrl}/login");
        await page.GetByTestId("login-username").FillAsync(username);
        await page.GetByTestId("login-password").FillAsync(password);
        await page.GetByTestId("login-submit").ClickAsync();
    }

    [Then(@"網頁應停留在 ""(.*)"" 並顯示到期提示")]
    public async Task UiAssertStaysOnChangePassword(string expectedPath)
    {
        var page = state.Page!;
        await page.WaitForURLAsync($"**{expectedPath}**");
        await Assertions.Expect(page.GetByTestId("expiry-notice")).ToBeVisibleAsync();
    }

    [When(@"瀏覽器直接前往 ""(.*)""")]
    public async Task UiGotoPath(string path)
    {
        await state.Page!.GotoAsync($"{state.AdminBaseUrl}{path}");
    }

    [When(@"在變更密碼頁面以舊密碼 ""(.*)"" 更新為新密碼 ""(.*)""")]
    public async Task UiSubmitChangePassword(string currentPassword, string newPassword)
    {
        var page = state.Page!;
        await page.GetByTestId("current-password").FillAsync(currentPassword);
        await page.GetByTestId("new-password").FillAsync(newPassword);
        await page.GetByTestId("confirm-password").FillAsync(newPassword);
        await page.GetByTestId("change-password-submit").ClickAsync();
    }
}
