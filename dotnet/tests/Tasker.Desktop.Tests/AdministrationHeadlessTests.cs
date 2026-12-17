using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class AdministrationHeadlessTests
{
    private static string? TextOf(TextBlock text)
    {
        if (text.Text is not null)
        {
            return text.Text;
        }

        return text.Inlines is null
            ? null
            : string.Concat(text.Inlines.OfType<Run>().Select(run => run.Text));
    }

    [AvaloniaFact]
    public async Task Sidebar_navigation_renders_project_settings_and_admin_panel()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-admin-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var data = new HeadlessAdministrationData();
            var source = new HeadlessAdministrationSource
            {
                Snapshot = data.Snapshot(),
                Settings = data.Settings(),
                Admin = data.Admin(),
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                administrationSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var settingsScreen = window.FindControl<Grid>("SettingsScreen")!;
            var adminScreen = window.FindControl<Grid>("AdminScreen")!;
            Assert.False(settingsScreen.IsVisible);
            Assert.False(adminScreen.IsVisible);
            Assert.Empty(source.SettingsCalls);
            Assert.Empty(source.AdminCalls);

            vm.SelectSectionCommand.Execute(AppSection.Settings);
            await WaitUntilAsync(() => vm.IsSettingsReady);
            Dispatcher.UIThread.RunJobs();

            Assert.True(settingsScreen.IsVisible);
            Assert.False(adminScreen.IsVisible);
            Assert.Single(source.SettingsCalls);
            var settingsSections = window.FindControl<ItemsControl>("SettingsSections")!;
            Assert.True(settingsSections.IsVisible);
            Assert.Equal(7, vm.SettingsSections.Count);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Settings", texts);
            Assert.Contains("Tasker", texts);
            Assert.Contains("Catalog is read-only; project members can be managed below.", texts);
            Assert.Contains("Refresh", texts);
            Assert.Contains("Statuses", texts);
            Assert.Contains("Status sets", texts);
            Assert.Contains("Task types", texts);
            Assert.Contains("Series", texts);
            Assert.Contains("Fields", texts);
            Assert.Contains("Enums", texts);
            Assert.Contains("Link types", texts);
            Assert.Contains("Todo", texts);
            Assert.Contains("Default", texts);
            Assert.Contains("TSK", texts);
            Assert.Contains("High, Low", texts);
            Assert.Contains("blocks → is blocked by", texts);
            Assert.True(window.FindControl<Button>("RefreshSettingsButton")!.IsEnabled);

            vm.SelectSectionCommand.Execute(AppSection.Admin);
            await WaitUntilAsync(() => vm.IsAdminReady);
            Dispatcher.UIThread.RunJobs();

            Assert.False(settingsScreen.IsVisible);
            Assert.True(adminScreen.IsVisible);
            Assert.Equal("TaskerNew", Assert.Single(source.AdminCalls));
            var adminSections = window.FindControl<ItemsControl>("AdminSections")!;
            Assert.True(adminSections.IsVisible);
            Assert.Equal(4, vm.AdminSections.Count);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Admin panel", texts);
            Assert.Contains("Profile", texts);
            Assert.Contains("Users", texts);
            Assert.Contains("Agents", texts);
            Assert.Contains("Tokens", texts);
            Assert.Contains("Admin", texts);
            Assert.Contains("Alice", texts);
            Assert.Contains("Coder", texts);
            Assert.Contains("Coder · Claude", texts);
            Assert.Contains("tsk_abc · Active", texts);
            Assert.True(window.FindControl<Button>("RefreshAdminButton")!.IsEnabled);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public async Task Admin_agent_actions_work_from_ui_with_keyboard_and_refresh()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-admin-actions-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var data = new HeadlessAdministrationData();
            var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
            var agents = new List<TaskerAdminAgent>
            {
                new(data.AgentId, "Coder", createdAt, "v1", new TaskerUserRights(true, false, false, true), []),
            };
            var newAgentId = Guid.NewGuid();
            TaskerAdminData CurrentAdmin() => new(null, data.Admin().Users, agents.ToArray(), TokensAvailable: false);
            var source = new HeadlessAdministrationSource
            {
                Snapshot = data.Snapshot(),
                Admin = CurrentAdmin(),
            };
            source.CreateAgentHandler = (_, username) =>
            {
                agents.Add(new TaskerAdminAgent(newAgentId, username, createdAt, "v1", null, []));
                source.Admin = CurrentAdmin();
                return Task.FromResult(new TaskerAdminUser(
                    newAgentId, username, "agent", null, null, false, createdAt, "v1", true));
            };
            source.UpdateAgentHandler = (_, id, username, rights, version) =>
            {
                var index = agents.FindIndex(agent => agent.Id == id);
                var current = agents[index];
                var updated = current with
                {
                    Username = username ?? current.Username,
                    Rights = rights ?? current.Rights,
                    Version = version + "-next",
                };
                agents[index] = updated;
                source.Admin = CurrentAdmin();
                return Task.FromResult(new TaskerAdminUser(
                    updated.Id,
                    updated.Username,
                    "agent",
                    null,
                    null,
                    false,
                    createdAt,
                    updated.Version,
                    true,
                    updated.Rights));
            };
            source.DeleteAgentHandler = (_, id, _) =>
            {
                agents.RemoveAll(agent => agent.Id == id);
                source.Admin = CurrentAdmin();
                return Task.CompletedTask;
            };
            var profile = new HeadlessLocalProfileStore { SystemName = "sys-user" };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Admin,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                administrationSource: source,
                localProfile: profile);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Button FindAction(string automationName) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("admin-row-action") &&
                                  AutomationProperties.GetName(button) == automationName);

            var dialog = window.FindControl<Border>("AdminDialogOverlay")!;
            Assert.True(vm.IsAdminReady);
            Assert.False(dialog.IsVisible);
            Assert.True(window.FindControl<Border>("AdminProfilePanel")!.IsVisible);
            var profileBox = window.FindControl<TextBox>("AdminProfileNameTextBox")!;
            Assert.Equal("sys-user", profileBox.Text);

            // Local profile name (the same value as tasker whoami) is editable.
            profileBox.Text = "Ivan";
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.CanSaveAdminProfile);
            Click(window, window.FindControl<Button>("SaveAdminProfileButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Ivan", profile.ConfiguredName);
            Assert.Equal("Name: Ivan", vm.AdminProfileMessage);
            Click(window, window.FindControl<Button>("ResetAdminProfileButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(profile.ConfiguredName);
            Assert.Equal("sys-user", profileBox.Text);

            // The section action is a regular button: Enter opens the dialog and focuses its field.
            var createButton = FindAction("Create agent");
            Assert.Same(vm.BeginCreateAdminAgentCommand, createButton.Command);
            Assert.True(createButton.Focus());
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.IsVisible);
            var nameBox = window.FindControl<TextBox>("AdminAgentNameTextBox")!;
            await WaitUntilAsync(() => nameBox.IsFocused);
            Assert.Equal("Create agent", window.FindControl<TextBlock>("AdminDialogTitle")!.Text);
            nameBox.Text = "NewBot";
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Button>("PrimaryAdminDialogButton")!.IsEnabled);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitUntilAsync(() =>
                !vm.IsAdminDialogOpen &&
                source.CreateAgentCalls.Count == 1 &&
                vm.AdminSections.Any(section => section.Rows.Any(row => row.Title == "NewBot")));
            Dispatcher.UIThread.RunJobs();
            Assert.False(dialog.IsVisible);
            Assert.Equal(("TaskerNew", "NewBot"), Assert.Single(source.CreateAgentCalls));
            Assert.Equal("Agent created: NewBot", window.FindControl<TextBlock>("AdminActionMessageText")!.Text);
            await WaitUntilAsync(() => window.FindControl<Button>("RefreshAdminButton")!.IsFocused);

            // Rename through the row action button, Enter submits from the focused text box.
            Click(window, FindAction("Rename: NewBot"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.IsVisible);
            var renameBox = window.FindControl<TextBox>("AdminAgentNameTextBox")!;
            await WaitUntilAsync(() => renameBox.IsFocused);
            Assert.Equal("NewBot", renameBox.Text);
            renameBox.Text = "RenamedBot";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitUntilAsync(() =>
                !vm.IsAdminDialogOpen &&
                agents.Any(agent => agent.Username == "RenamedBot"));
            Assert.Equal("Agent renamed: RenamedBot", vm.AdminActionMessage);
            Assert.Equal("RenamedBot", Assert.Single(source.UpdateAgentCalls).Username);

            // Rights: checkboxes are bound two-way; Save refreshes the row summary.
            Click(window, FindAction("Rights: RenamedBot"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<StackPanel>("AdminRightsPanel")!.IsVisible);
            var deleteCheckBox = window.FindControl<CheckBox>("AdminRightsDeleteTasksCheckBox")!;
            var configureCheckBox = window.FindControl<CheckBox>("AdminRightsConfigureProjectCheckBox")!;
            await WaitUntilAsync(() => window.FindControl<CheckBox>("AdminRightsEditTasksCheckBox")!.IsFocused);
            // A freshly created agent has no explicit rights record: that means full access.
            Assert.True(vm.AdminRightsDeleteTasksDraft);
            Assert.True(vm.AdminRightsConfigureProjectDraft);
            Assert.True(deleteCheckBox.IsChecked == true);
            Assert.True(configureCheckBox.IsChecked == true);
            Click(window, window.FindControl<Button>("AdminRightsDenyAllButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.AdminRightsDeleteTasksDraft);
            Assert.False(deleteCheckBox.IsChecked == true);
            Assert.False(configureCheckBox.IsChecked == true);
            Click(window, deleteCheckBox);
            Click(window, configureCheckBox);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.AdminRightsDeleteTasksDraft);
            Assert.True(vm.AdminRightsConfigureProjectDraft);
            Assert.False(vm.AdminRightsEditTasksDraft);
            Assert.False(vm.AdminRightsManageSeriesDraft);
            Click(window, window.FindControl<Button>("PrimaryAdminDialogButton")!);
            await WaitUntilAsync(() =>
                !vm.IsAdminDialogOpen &&
                source.UpdateAgentCalls.Count == 2 &&
                vm.AdminSections.Any(section => section.Rows.Any(row => row.Subtitle.Contains("rights: 2 of 4"))));
            Assert.Equal(new TaskerUserRights(false, true, true, false), source.UpdateAgentCalls[^1].Rights);
            Assert.Equal("Agent rights changed: RenamedBot", vm.AdminActionMessage);

            // Delete: destructive confirmations focus Cancel, so Enter cancels safely.
            Click(window, FindAction("Delete: RenamedBot"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<StackPanel>("AdminDeletePanel")!.IsVisible);
            await WaitUntilAsync(() => window.FindControl<Button>("CancelAdminDialogButton")!.IsFocused);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitUntilAsync(() => !vm.IsAdminDialogOpen);
            Assert.Empty(source.DeleteAgentCalls);

            // Esc closes any dialog.
            Click(window, FindAction("Create agent"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsAdminDialogOpen);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "\u001b");
            await WaitUntilAsync(() => !vm.IsAdminDialogOpen);

            Click(window, FindAction("Delete: RenamedBot"));
            Dispatcher.UIThread.RunJobs();
            Click(window, window.FindControl<Button>("PrimaryAdminDialogButton")!);
            await WaitUntilAsync(() =>
                !vm.IsAdminDialogOpen &&
                source.DeleteAgentCalls.Count == 1 &&
                !vm.AdminSections.Any(section => section.Rows.Any(row => row.Title == "RenamedBot")));
            Assert.Equal("Agent deleted: RenamedBot", vm.AdminActionMessage);
            Assert.Equal("Tokens are available only on the server.", vm.AdminSections.Single(section => section.Title == "Tokens").EmptyText);
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetName(button)?.StartsWith("Issue token", StringComparison.Ordinal) == true);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Admin_token_actions_show_secret_once_and_revoke_from_ui()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-admin-tokens-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var data = new HeadlessAdministrationData();
            var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
            var agents = data.Admin().Agents.ToList();
            var source = new HeadlessAdministrationSource
            {
                Snapshot = data.Snapshot(),
                Admin = data.Admin(),
            };
            source.CreateAgentTokenHandler = (_, agentId, name, expiresAt) =>
            {
                var info = new TaskerAgentToken(
                    Guid.NewGuid(), agentId, name, "tsk_new", createdAt, expiresAt, null, null);
                var index = agents.FindIndex(agent => agent.Id == agentId);
                agents[index] = agents[index] with { Tokens = [.. agents[index].Tokens, info] };
                source.Admin = data.Admin() with { Agents = agents.ToArray() };
                return Task.FromResult(new TaskerIssuedAgentToken("tsk_new_secret", info));
            };
            source.RevokeAgentTokenHandler = (_, agentId, tokenId) =>
            {
                var index = agents.FindIndex(agent => agent.Id == agentId);
                agents[index] = agents[index] with
                {
                    Tokens = agents[index].Tokens
                        .Select(token => token.Id == tokenId ? token with { RevokedAt = createdAt } : token)
                        .ToArray(),
                };
                source.Admin = data.Admin() with { Agents = agents.ToArray() };
                return Task.CompletedTask;
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Light,
                    Language = AppLanguage.En,
                    Section = AppSection.Admin,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                administrationSource: source,
                localProfile: new HeadlessLocalProfileStore());
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Button FindAction(string automationName) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("admin-row-action") &&
                                  AutomationProperties.GetName(button) == automationName);

            Assert.True(vm.IsAdminReady);
            Assert.False(window.FindControl<Border>("AdminProfilePanel")!.IsVisible);

            Click(window, FindAction("Issue token: Coder"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Border>("AdminDialogOverlay")!.IsVisible);
            var nameBox = window.FindControl<TextBox>("AdminTokenNameTextBox")!;
            await WaitUntilAsync(() => nameBox.IsFocused);
            nameBox.Text = "Laptop";
            var lifetimeCombo = window.FindControl<ComboBox>("AdminTokenLifetimeComboBox")!;
            lifetimeCombo.SelectedItem = vm.AdminTokenLifetimes.Single(option => option.Days == 30);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(30, vm.SelectedAdminTokenLifetime!.Days);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitUntilAsync(() => !vm.IsAdminDialogOpen && vm.HasAdminIssuedToken);
            Dispatcher.UIThread.RunJobs();

            var issueCall = Assert.Single(source.CreateTokenCalls);
            Assert.Equal(("TaskerNew", data.AgentId, "Laptop"), (
                issueCall.WorkspaceKey,
                issueCall.AgentId,
                issueCall.Name));
            Assert.NotNull(issueCall.ExpiresAt);
            var issuedPanel = window.FindControl<Border>("AdminIssuedTokenPanel")!;
            Assert.True(issuedPanel.IsVisible);
            Assert.Equal("tsk_new_secret", window.FindControl<TextBox>("AdminIssuedTokenValueTextBox")!.Text);
            string? copied = null;
            vm.CopyTextRequested += text => copied = text;
            Click(window, window.FindControl<Button>("CopyAdminIssuedTokenButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("tsk_new_secret", copied);
            Click(window, window.FindControl<Button>("DismissAdminIssuedTokenButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.False(issuedPanel.IsVisible);
            Assert.False(vm.HasAdminIssuedToken);

            // Revoke asks for confirmation and removes the action from the revoked token row.
            Click(window, FindAction("Revoke token: Laptop"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<StackPanel>("AdminRevokePanel")!.IsVisible);
            Assert.Equal(
                "Revoke token “Laptop”? An agent using it will lose access immediately.",
                window.FindControl<TextBlock>("AdminRevokeBody")!.Text);
            Click(window, window.FindControl<Button>("PrimaryAdminDialogButton")!);
            await WaitUntilAsync(() =>
                !vm.IsAdminDialogOpen &&
                source.RevokeTokenCalls.Count == 1 &&
                !window.GetVisualDescendants().OfType<Button>()
                    .Any(button => AutomationProperties.GetName(button) == "Revoke token: Laptop"));
            Assert.Equal("Token “Laptop” revoked", vm.AdminActionMessage);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private sealed class HeadlessLocalProfileStore : ILocalProfileStore
    {
        private string? _configured;

        public string SystemName { get; init; } = "sys-user";

        public string? ConfiguredName => _configured;

        public string EffectiveName => _configured ?? SystemName;

        public void SetName(string? name)
        {
            _configured = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task Project_members_section_lists_adds_edits_and_removes_members()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-members-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var data = new HeadlessAdministrationData();
            var createdAt = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
            var aliceId = Guid.NewGuid();
            var coderId = Guid.NewGuid();
            var doraId = Guid.NewGuid();
            TaskerAdminUser User(Guid id, string name, bool agent, Guid? ownerId, TaskerUserRights? rights) =>
                new(id, name, agent ? "agent" : "human", ownerId, $"{name}@example.test", false, createdAt, "u1", agent, rights);
            var alice = User(aliceId, "Alice", false, null, null);
            var coder = User(coderId, "Coder", true, aliceId, new TaskerUserRights(true, false, true, false));
            var dora = User(doraId, "Dora", false, null, null);
            var source = new HeadlessAdministrationSource
            {
                Snapshot = data.Snapshot(),
                Settings = data.Settings(),
                Admin = data.Admin(),
                Members = [alice, coder],
                Candidates = [dora, alice],
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Settings,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                administrationSource: source,
                projectMembersSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1100, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.IsMembersReady);
            Dispatcher.UIThread.RunJobs();

            var section = window.FindControl<Border>("SettingsMembersSection")!;
            var list = window.FindControl<ItemsControl>("SettingsMembersList")!;
            var addButton = window.FindControl<Button>("AddProjectMemberButton")!;
            var refreshButton = window.FindControl<Button>("RefreshMembersButton")!;
            Assert.True(section.IsVisible);
            Assert.True(list.IsVisible);
            Assert.True(addButton.IsEnabled);
            Assert.True(refreshButton.IsEnabled);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Members", texts);
            Assert.Contains("Alice", texts);
            Assert.Contains("Coder", texts);
            Assert.Contains("rights: 2 of 4", texts);
            Assert.Contains("agent · owner Alice", texts);

            await vm.OpenAddProjectMemberCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            var addPanel = window.FindControl<Border>("SettingsMembersAddPanel")!;
            var searchBox = window.FindControl<TextBox>("MemberSearchTextBox")!;
            var candidatesList = window.FindControl<ItemsControl>("MemberCandidatesList")!;
            var noCandidates = window.FindControl<TextBlock>("MemberNoCandidatesText")!;
            Assert.True(addPanel.IsVisible);
            Assert.True(searchBox.IsVisible);
            Assert.True(candidatesList.IsVisible);
            Assert.Equal(["Dora"], vm.VisibleMemberCandidates.Select(candidate => candidate.Name));
            var addCandidateButton = candidatesList.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Command == vm.AddProjectMemberCommand);
            Assert.True(addCandidateButton.IsVisible);
            Assert.True(addCandidateButton.IsEnabled);

            searchBox.Text = "zzz";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.VisibleMemberCandidates);
            Assert.True(noCandidates.IsVisible);
            Assert.False(candidatesList.IsVisible);
            searchBox.Text = "Dora";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Dora"], vm.VisibleMemberCandidates.Select(candidate => candidate.Name));
            Assert.True(candidatesList.IsVisible);
            Assert.False(noCandidates.IsVisible);

            await vm.AddProjectMemberCommand.ExecuteAsync(vm.VisibleMemberCandidates[0]);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.SettingsMembers.Any(member => member.Name == "Dora") && !vm.IsMembersBusy);
            Dispatcher.UIThread.RunJobs();

            Assert.False(addPanel.IsVisible);
            Assert.Equal(3, vm.SettingsMembers.Count);
            var message = window.FindControl<TextBlock>("SettingsMembersMessageText")!;
            Assert.True(message.IsVisible);
            Assert.Equal("Member added", message.Text);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Dora", texts);

            var coderItem = vm.SettingsMembers.Single(member => member.Name == "Coder");
            vm.EditProjectMemberRightsCommand.Execute(coderItem);
            Dispatcher.UIThread.RunJobs();
            var rightsPanel = window.FindControl<Border>("MemberRightsPanel")!;
            var editTasks = window.FindControl<CheckBox>("MemberRightsEditTasksCheckBox")!;
            var deleteTasks = window.FindControl<CheckBox>("MemberRightsDeleteTasksCheckBox")!;
            var configureProject = window.FindControl<CheckBox>("MemberRightsConfigureProjectCheckBox")!;
            var manageSeries = window.FindControl<CheckBox>("MemberRightsManageSeriesCheckBox")!;
            var saveRights = window.FindControl<Button>("SaveMemberRightsButton")!;
            Assert.True(rightsPanel.IsVisible);
            Assert.Equal(true, editTasks.IsChecked);
            Assert.Equal(false, deleteTasks.IsChecked);
            Assert.Equal(true, configureProject.IsChecked);
            Assert.Equal(false, manageSeries.IsChecked);
            Assert.True(saveRights.IsEnabled);

            deleteTasks.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.MemberRightsDeleteTasks);
            await vm.SaveMemberRightsCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => !vm.IsMembersBusy && !vm.IsMemberRightsOpen);
            Dispatcher.UIThread.RunJobs();

            Assert.False(rightsPanel.IsVisible);
            Assert.Equal("Agent rights in the project changed", window.FindControl<TextBlock>("SettingsMembersMessageText")!.Text);
            Assert.Equal("rights: 3 of 4", vm.SettingsMembers.Single(member => member.Name == "Coder").RightsText);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("rights: 3 of 4", texts);

            var doraItem = vm.SettingsMembers.Single(member => member.Name == "Dora");
            vm.RequestRemoveProjectMemberCommand.Execute(doraItem);
            Dispatcher.UIThread.RunJobs();
            var confirmPanel = window.FindControl<Border>("MemberRemoveConfirmPanel")!;
            var confirmText = window.GetVisualDescendants().OfType<TextBlock>()
                .Select(TextOf)
                .Single(text => text == "Dora will lose access to the project.");
            Assert.True(confirmPanel.IsVisible);
            Assert.NotNull(confirmText);
            Assert.True(window.FindControl<Button>("ConfirmRemoveMemberButton")!.IsEnabled);
            await vm.ConfirmRemoveProjectMemberCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => !vm.IsMembersBusy && vm.SettingsMembers.All(member => member.Name != "Dora"));
            Dispatcher.UIThread.RunJobs();

            Assert.False(confirmPanel.IsVisible);
            Assert.False(vm.IsMembersMessageError);
            Assert.Equal("Member removed", window.FindControl<TextBlock>("SettingsMembersMessageText")!.Text);
            Assert.Equal(["Alice", "Coder"], vm.SettingsMembers.Select(member => member.Name));
            Assert.True(list.IsVisible);
            Assert.False(addPanel.IsVisible);
            Assert.False(rightsPanel.IsVisible);
            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Project_members_section_explains_server_only_on_local_daemon()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-members-server-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var data = new HeadlessAdministrationData();
            var source = new HeadlessAdministrationSource
            {
                Snapshot = data.Snapshot(),
                Settings = data.Settings(),
                Admin = data.Admin(),
                MembersError = new TaskerApiException("members is available only on the server"),
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Settings,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                administrationSource: source,
                projectMembersSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.IsMembersServerOnly);
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.FindControl<Border>("SettingsMembersSection")!.IsVisible);
            var hint = window.FindControl<TextBlock>("SettingsMembersServerOnlyText")!;
            Assert.True(hint.IsVisible);
            Assert.Contains("only on the server", hint.Text);
            Assert.False(window.FindControl<Button>("AddProjectMemberButton")!.IsEnabled);
            Assert.False(window.FindControl<StackPanel>("SettingsMembersErrorPanel")!.IsVisible);
            Assert.False(window.FindControl<ItemsControl>("SettingsMembersList")!.IsVisible);
            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private sealed class HeadlessAdministrationData
    {
        public Guid ProjectId { get; } = Guid.NewGuid();

        public Guid StatusId { get; } = Guid.NewGuid();

        public Guid StatusSetId { get; } = Guid.NewGuid();

        public Guid TypeId { get; } = Guid.NewGuid();

        public Guid SeriesId { get; } = Guid.NewGuid();

        public Guid FieldId { get; } = Guid.NewGuid();

        public Guid EnumId { get; } = Guid.NewGuid();

        public Guid HighId { get; } = Guid.NewGuid();

        public Guid LowId { get; } = Guid.NewGuid();

        public Guid LinkTypeId { get; } = Guid.NewGuid();

        public Guid MeId { get; } = Guid.NewGuid();

        public Guid AliceId { get; } = Guid.NewGuid();

        public Guid AgentId { get; } = Guid.NewGuid();

        public Guid TokenId { get; } = Guid.NewGuid();

        private static readonly DateTimeOffset CreatedAt =
            new(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);

        public TaskerWorkspaceSnapshot Snapshot()
        {
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(ProjectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    ProjectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 1, 1, 1, 1, 1),
                    []),
                null,
                new TaskerTaskListData([], [], [], []));
        }

        public TaskerProjectSettings Settings()
        {
            return new TaskerProjectSettings(
                new TaskerSettingsProject(ProjectId, "Tasker", CreatedAt, "p1"),
                [new TaskerSettingsStatus(StatusId, "Todo", "#2684FF", "First status", "dashed", "st1")],
                [new TaskerSettingsStatusSet(StatusSetId, "Default", [StatusId], "set1")],
                [
                    new TaskerSettingsTaskType(
                        TypeId,
                        "Task",
                        "Task type description",
                        StatusSetId,
                        [new TaskerTaskTypeField(FieldId, true)],
                        "t1"),
                ],
                [new TaskerSettingsSeries(SeriesId, "Tasks", "TSK", "se1")],
                [new TaskerSettingsField(FieldId, "Priority", "enum", false, EnumId, "f1")],
                [
                    new TaskerSettingsEnum(
                        EnumId,
                        "Priority",
                        [new TaskerFieldEnumValue(HighId, "High"), new TaskerFieldEnumValue(LowId, "Low")],
                        "e1"),
                ],
                [new TaskerSettingsLinkType(LinkTypeId, "Blocks", "blocks", "is blocked by", false, false, false, "l1")]);
        }

        public TaskerAdminData Admin()
        {
            return new TaskerAdminData(
                new TaskerAdminUser(
                    MeId,
                    "Admin",
                    "human",
                    null,
                    "admin@example.test",
                    true,
                    CreatedAt,
                    "u1",
                    false,
                    new TaskerUserRights(true, true, true, true)),
                [
                    new TaskerAdminUser(
                        AliceId,
                        "Alice",
                        "human",
                        null,
                        "alice@example.test",
                        false,
                        CreatedAt,
                        "u1",
                        false),
                ],
                [
                    new TaskerAdminAgent(
                        AgentId,
                        "Coder",
                        CreatedAt,
                        "u1",
                        new TaskerUserRights(true, false, false, true),
                        [new TaskerAgentToken(TokenId, AgentId, "Claude", "tsk_abc", CreatedAt, null, null, null)]),
                ]);
        }
    }

    private sealed class HeadlessAdministrationSource :
        ITaskerWorkspaceSource,
        ITaskerAdministrationSource,
        ITaskerProjectMembersSource
    {
        public TaskerWorkspaceSnapshot Snapshot { get; set; } = TaskerWorkspaceSnapshot.Stopped();

        public TaskerProjectSettings? Settings { get; set; }

        public TaskerAdminData? Admin { get; set; }

        public List<TaskerAdminUser> Members { get; set; } = [];

        public List<TaskerAdminUser> Candidates { get; set; } = [];

        public Exception? MembersError { get; set; }

        public Func<string, string, Task<TaskerAdminUser>> CreateAgentHandler { get; set; } =
            (_, _) => throw new TaskerApiException("No create agent handler");

        public Func<string, Guid, string?, TaskerUserRights?, string, Task<TaskerAdminUser>> UpdateAgentHandler
            { get; set; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update agent handler");

        public Func<string, Guid, string, Task> DeleteAgentHandler { get; set; } =
            (_, _, _) => throw new TaskerApiException("No delete agent handler");

        public Func<string, Guid, string, DateTimeOffset?, Task<TaskerIssuedAgentToken>> CreateAgentTokenHandler
            { get; set; } =
            (_, _, _, _) => throw new TaskerApiException("No create token handler");

        public Func<string, Guid, Guid, Task> RevokeAgentTokenHandler { get; set; } =
            (_, _, _) => throw new TaskerApiException("No revoke token handler");

        public Func<string, Guid, string?, string?, string, Task<TaskerAdminUser>> UpdateUserHandler { get; set; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update user handler");

        public Func<string, Guid, string?, string, Task> ChangeUserPasswordHandler { get; set; } =
            (_, _, _, _) => throw new TaskerApiException("No change password handler");

        public List<(string WorkspaceKey, Guid ProjectId)> SettingsCalls { get; } = [];

        public List<string> AdminCalls { get; } = [];

        public List<(string WorkspaceKey, string Username)> CreateAgentCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string? Username, TaskerUserRights? Rights, string Version)>
            UpdateAgentCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string Version)> DeleteAgentCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string Name, DateTimeOffset? ExpiresAt)> CreateTokenCalls
            { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, Guid TokenId)> RevokeTokenCalls { get; } = [];

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Snapshot);
        }

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            SettingsCalls.Add((workspaceKey, projectId));
            return Task.FromResult(Settings);
        }

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            AdminCalls.Add(workspaceKey);
            return Task.FromResult(Admin);
        }

        public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            if (MembersError is not null)
            {
                return Task.FromException<IReadOnlyList<TaskerAdminUser>>(MembersError);
            }

            return Task.FromResult<IReadOnlyList<TaskerAdminUser>>(Members.ToArray());
        }

        public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<TaskerAdminUser>>(Candidates.ToArray());
        }

        public Task<TaskerAdminUser> AddProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            TaskerUserRights? rights,
            CancellationToken cancellationToken = default)
        {
            var user = Candidates.Single(candidate => candidate.Id == userId);
            var added = new TaskerAdminUser(
                user.Id, user.Username, user.Kind, user.OwnerId, user.Email, user.IsAdmin,
                user.CreatedAt, user.Version, user.IsAgent,
                user.IsAgent ? rights ?? new TaskerUserRights(true, true, true, true) : null);
            Members.Add(added);
            return Task.FromResult(added);
        }

        public Task<TaskerAdminUser> UpdateProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            TaskerUserRights rights,
            CancellationToken cancellationToken = default)
        {
            var index = Members.FindIndex(member => member.Id == userId);
            var existing = Members[index];
            var updated = existing with { Rights = rights };
            Members[index] = updated;
            return Task.FromResult(updated);
        }

        public Task RemoveProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            CancellationToken cancellationToken = default)
        {
            Members.RemoveAll(member => member.Id == userId);
            return Task.CompletedTask;
        }

        public Task<TaskerAdminUser> CreateAgentAsync(
            string workspaceKey,
            string username,
            CancellationToken cancellationToken = default)
        {
            CreateAgentCalls.Add((workspaceKey, username));
            return CreateAgentHandler(workspaceKey, username);
        }

        public Task<TaskerAdminUser> UpdateAgentAsync(
            string workspaceKey,
            Guid agentId,
            string? username,
            TaskerUserRights? rights,
            string version,
            CancellationToken cancellationToken = default)
        {
            UpdateAgentCalls.Add((workspaceKey, agentId, username, rights, version));
            return UpdateAgentHandler(workspaceKey, agentId, username, rights, version);
        }

        public Task DeleteAgentAsync(
            string workspaceKey,
            Guid agentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            DeleteAgentCalls.Add((workspaceKey, agentId, version));
            return DeleteAgentHandler(workspaceKey, agentId, version);
        }

        public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            string name,
            DateTimeOffset? expiresAt,
            CancellationToken cancellationToken = default)
        {
            CreateTokenCalls.Add((workspaceKey, agentId, name, expiresAt));
            return CreateAgentTokenHandler(workspaceKey, agentId, name, expiresAt);
        }

        public Task RevokeAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            Guid tokenId,
            CancellationToken cancellationToken = default)
        {
            RevokeTokenCalls.Add((workspaceKey, agentId, tokenId));
            return RevokeAgentTokenHandler(workspaceKey, agentId, tokenId);
        }

        public Task<TaskerAdminUser> UpdateUserAsync(
            string workspaceKey,
            Guid userId,
            string? username,
            string? email,
            string version,
            CancellationToken cancellationToken = default)
        {
            return UpdateUserHandler(workspaceKey, userId, username, email, version);
        }

        public Task ChangeUserPasswordAsync(
            string workspaceKey,
            Guid userId,
            string? currentPassword,
            string newPassword,
            CancellationToken cancellationToken = default)
        {
            return ChangeUserPasswordHandler(workspaceKey, userId, currentPassword, newPassword);
        }
    }
}
