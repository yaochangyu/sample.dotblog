using System.Text.RegularExpressions;
using Lab.Creds.Tests.Support;
using Microsoft.Playwright;
using Reqnroll;

namespace Lab.Creds.Tests.Steps;

[Binding]
public sealed class AdminUiSteps(ScenarioState state)
{
    private IPage Page => state.Page ?? throw new InvalidOperationException("Playwright Page 未初始化。");

    [Given("瀏覽器開啟後台首頁應顯示登入表單")]
    public async Task GivenOpenAdminHomeShowsLogin()
    {
        await Page.GotoAsync(state.AdminBaseUrl!);
        await Assertions.Expect(Page).ToHaveURLAsync(new Regex("/login$"));
        await Assertions.Expect(Page.GetByTestId("login-form")).ToBeVisibleAsync();
    }

    [When("管理員在網頁輸入帳號密碼登入")]
    public async Task WhenLoginViaWeb()
    {
        await Page.GetByTestId("login-username").FillAsync(ContainersFixture.AdminUsername);
        await Page.GetByTestId("login-password").FillAsync(ContainersFixture.AdminPassword);
        await Page.GetByTestId("login-submit").ClickAsync();
    }

    [Then("網頁應顯示後台管理工作區")]
    public async Task ThenWorkspaceShouldBeVisible()
    {
        await Assertions.Expect(Page.GetByTestId("admin-workspace")).ToBeVisibleAsync();
    }

    [When("管理員透過網頁為系統建立 Scope {string} 說明為 {string}")]
    public async Task WhenCreateScopeViaWeb(string name, string description)
    {
        await Page.GetByTestId("tab-systems").ClickAsync();
        await Page.GetByTestId("subtab-scopes").ClickAsync();
        await Page.GetByTestId("open-create-scope-modal-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("create-scope-modal")).ToBeVisibleAsync();
        await Assertions.Expect(Page.GetByTestId("scope-target-system")).ToContainTextAsync("Web UI 測試系統");
        await Page.GetByTestId("scope-name").FillAsync(name);
        await Page.GetByTestId("scope-description").FillAsync(description);
        await Page.GetByTestId("scope-create-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("create-scope-modal")).ToBeHiddenAsync();
        var container = Page.GetByTestId("scopes-table-container");
        await Assertions.Expect(container.GetByTestId($"scope-row-{name}")).ToBeVisibleAsync();
        await Page.GetByTestId("subtab-keys").ClickAsync();
    }

    [When("管理員透過網頁建立系統代碼 {string} 名稱 {string}")]
    public async Task WhenCreateSystemViaWeb(string code, string name)
    {
        await Page.GetByTestId("tab-systems").ClickAsync();
        await Page.GetByTestId("open-create-system-modal-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("create-system-modal")).ToBeVisibleAsync();
        await Page.GetByTestId("system-code").FillAsync(code);
        await Page.GetByTestId("system-name").FillAsync(name);
        await Page.GetByTestId("system-create-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("create-system-modal")).ToBeHiddenAsync();
        var row = Page.GetByTestId($"system-row-{code}");
        await Assertions.Expect(row).ToBeVisibleAsync();
        await row.ClickAsync();
    }

    [When("管理員在系統 {string} 下透過網頁頒發 {string} Key 並勾選 Scope {string}")]
    public async Task WhenIssueKeyViaWeb(string systemCode, string algorithm, string scopeName)
    {
        await Page.GetByTestId("tab-systems").ClickAsync();
        await Page.GetByTestId($"system-row-{systemCode}").ClickAsync();
        await Page.GetByTestId("open-issue-key-modal-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("issue-key-modal")).ToBeVisibleAsync();
        await Page.GetByTestId("key-algorithm").SelectOptionAsync(algorithm);
        await Page.GetByTestId($"scope-checkbox-{scopeName}").CheckAsync();
        await Page.GetByTestId("key-issue-btn").ClickAsync();
    }

    [Then("網頁應彈出一次性憑證視窗並顯示明文 Secret")]
    public async Task ThenOneTimeCredentialModalVisible()
    {
        await Assertions.Expect(Page.GetByTestId("one-time-credential-modal")).ToBeVisibleAsync();
        var text = await Page.GetByTestId("one-time-credential-value").InnerTextAsync();
        Assert.StartsWith("sk_live_", text);
    }

    [When("管理員關閉一次性憑證視窗並重新整理頁面")]
    public async Task WhenCloseModalAndReload()
    {
        await Page.GetByTestId("one-time-modal-close").ClickAsync();
        await Page.ReloadAsync();
        await Assertions.Expect(Page.GetByTestId("admin-workspace")).ToBeVisibleAsync();
        await Page.GetByTestId("system-row-web-ui-sys").ClickAsync();
    }

    [Then("該 Key 在列表中應顯示為 {string} 且僅見遮罩 Secret 提示")]
    public async Task ThenKeyRowShouldShowStatusAndMask(string status)
    {
        var row = Page.GetByTestId("key-row").First;
        await Assertions.Expect(row.GetByTestId("key-status")).ToHaveTextAsync(status);
        var hint = await row.GetByTestId("key-hint").InnerTextAsync();
        Assert.Contains("****", hint);
    }

    [When("管理員透過網頁註銷該 Key")]
    public async Task WhenRevokeKeyViaWeb()
    {
        await Page.GetByTestId("key-row").First.GetByTestId("revoke-key-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("revoke-modal")).ToBeVisibleAsync();
        await Page.GetByTestId("revoke-reason").FillAsync("UI test revoke");
        await Page.GetByTestId("revoke-confirm-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("revoke-modal")).ToBeHiddenAsync();
    }

    [Then("該 Key 在列表中應顯示為 {string}")]
    public async Task ThenKeyRowShouldShowStatus(string status)
    {
        var row = Page.GetByTestId("key-row").First;
        await Assertions.Expect(row.GetByTestId("key-status")).ToHaveTextAsync(status);
    }

    [When("管理員透過網頁刪除該 Key")]
    public async Task WhenDeleteKeyViaWeb()
    {
        await Page.GetByTestId("key-row").First.GetByTestId("delete-key-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("delete-modal")).ToBeVisibleAsync();
        await Page.GetByTestId("delete-confirm-btn").ClickAsync();
        await Assertions.Expect(Page.GetByTestId("delete-modal")).ToBeHiddenAsync();
    }

    [Then("該系統下應已無任何 Key")]
    public async Task ThenNoKeysShouldRemain()
    {
        await Assertions.Expect(Page.GetByTestId("key-row")).ToHaveCountAsync(0);
    }

    [When("管理員切換至稽核紀錄頁籤")]
    public async Task WhenSwitchToAuditTab()
    {
        await Page.GetByTestId("tab-audit").ClickAsync();
    }

    [Then("稽核紀錄應包含 {string}、{string} 與 {string}")]
    public async Task ThenAuditLogShouldContainThree(string action1, string action2, string action3)
    {
        var table = Page.GetByTestId("audit-log-table");
        await Assertions.Expect(table).ToContainTextAsync(action1);
        await Assertions.Expect(table).ToContainTextAsync(action2);
        await Assertions.Expect(table).ToContainTextAsync(action3);
    }
}
