using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

/// <summary>
/// The “Profile” screen of the current source: the signed-in account of the current server
/// (name, email, password) or the local user name in a local folder. Local sources never
/// call <c>me</c> or the password endpoint.
/// </summary>
public partial class MainWindowViewModel
{
    private CancellationTokenSource? _profileCts;
    private string? _profileWorkspaceKey;
    private AdministrationPhase _profilePhase = AdministrationPhase.Idle;
    private TaskerAdminUser? _profileMe;
    private string _profileError = string.Empty;
    private bool _isProfileBusy;
    private string _profileUsernameDraft = string.Empty;
    private string _profileEmailDraft = string.Empty;
    private string _profileMessage = string.Empty;
    private bool _isProfileMessageError;
    private string _profilePasswordCurrent = string.Empty;
    private string _profilePasswordNew = string.Empty;
    private string _profilePasswordRepeat = string.Empty;
    private string _profilePasswordMessage = string.Empty;
    private bool _isProfilePasswordMessageError;
    private string _profileLocalName = string.Empty;
    private string _profileLocalMessage = string.Empty;
    private bool _isProfileLocalMessageError;

    // ---- source mode and header -------------------------------------------------------

    public bool IsProfileSelected => SelectedSection == AppSection.Profile;

    public bool IsProfileScreenVisible => SelectedSection == AppSection.Profile;

    public bool IsServerProfileVisible => IsProfileScreenVisible && IsServerSource;

    public bool IsLocalProfileVisible => IsProfileScreenVisible && !IsServerSource;

    public string ProfileTitle => T(L10nKeys.AdminPageProfile);

    public string ProfileLead
    {
        get
        {
            if (!IsServerSource)
            {
                return T(L10nKeys.ProfileLeadLocal);
            }

            var server = ActiveSourceTab?.ServerId is { } id ? FindServer(id) : null;
            var name = server?.Name ?? ActiveSourceTab?.Title ?? T(L10nKeys.SourcesServerFallbackName);
            var address = ServerAddress.DisplayHost(server?.Url) ?? server?.Url ?? string.Empty;
            return string.Format(T(L10nKeys.ProfileLeadServer), name, address);
        }
    }

    public bool IsProfileLoading => IsServerProfileVisible && _profilePhase == AdministrationPhase.Loading;

    public bool IsProfileError => IsServerProfileVisible && _profilePhase == AdministrationPhase.Error;

    public bool IsProfileReady => IsServerProfileVisible &&
        _profilePhase == AdministrationPhase.Ready &&
        _profileMe is not null;

    public string ProfileLoadingText => T(L10nKeys.ProfileLoading);

    public string ProfileErrorText => _profileError;

    public string ProfileRetryLabel => T(L10nKeys.AppSettingsServerRetry);

    public string ProfileDisplayName => _profileMe?.Username ?? string.Empty;

    public string ProfileAvatarLetter
    {
        get
        {
            var name = _profileMe?.Username;
            return string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();
        }
    }

    public bool ProfileIsAdmin => _profileMe?.IsAdmin == true;

    public string ProfileAdminLabel => T(L10nKeys.WebProfileAdmin);

    public string ProfileSinceText
    {
        get
        {
            if (_profileMe is not { } me)
            {
                return string.Empty;
            }

            return string.Format(
                T(L10nKeys.WebProfileSince),
                me.Email ?? string.Empty,
                FormatDateLong(me.CreatedAt));
        }
    }

    public string ProfileAccountTitle => T(L10nKeys.AdminPageProfile);

    public string ProfileUsernameLabel => T(L10nKeys.WebCommonUsername);

    public string ProfileEmailLabel => T(L10nKeys.WebCommonEmail);

    public bool IsProfileBusy => _isProfileBusy;

    public bool CanEditProfile => IsProfileReady && !_isProfileBusy;

    public string ProfileUsernameDraft
    {
        get => _profileUsernameDraft;
        set
        {
            if (_profileUsernameDraft == value)
            {
                return;
            }

            _profileUsernameDraft = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSaveProfile));
        }
    }

    public string ProfileEmailDraft
    {
        get => _profileEmailDraft;
        set
        {
            if (_profileEmailDraft == value)
            {
                return;
            }

            _profileEmailDraft = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSaveProfile));
        }
    }

    public bool CanSaveProfile
    {
        get
        {
            if (!IsProfileReady || _isProfileBusy || _profileMe is not { } me)
            {
                return false;
            }

            var username = _profileUsernameDraft.Trim();
            var email = _profileEmailDraft.Trim();
            if (username.Length == 0 || email.Length == 0)
            {
                return false;
            }

            return !string.Equals(username, me.Username, StringComparison.Ordinal) ||
                   !string.Equals(email, me.Email ?? string.Empty, StringComparison.Ordinal);
        }
    }

    public string ProfileSaveLabel => T(L10nKeys.CommonSave);

    public string ProfileMessage => _profileMessage;

    public bool HasProfileMessage => _profileMessage.Length > 0;

    public bool IsProfileMessageError => _isProfileMessageError;

    // ---- password ---------------------------------------------------------------------

    public string ProfilePasswordCurrent
    {
        get => _profilePasswordCurrent;
        set
        {
            if (_profilePasswordCurrent == value)
            {
                return;
            }

            _profilePasswordCurrent = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanChangePassword));
        }
    }

    public string ProfilePasswordNew
    {
        get => _profilePasswordNew;
        set
        {
            if (_profilePasswordNew == value)
            {
                return;
            }

            _profilePasswordNew = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanChangePassword));
        }
    }

    public string ProfilePasswordRepeat
    {
        get => _profilePasswordRepeat;
        set
        {
            if (_profilePasswordRepeat == value)
            {
                return;
            }

            _profilePasswordRepeat = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanChangePassword));
        }
    }

    public bool CanChangePassword =>
        IsProfileReady &&
        !_isProfileBusy &&
        _profilePasswordCurrent.Length > 0 &&
        _profilePasswordNew.Length > 0 &&
        _profilePasswordRepeat.Length > 0;

    public string ProfilePasswordTitle => T(L10nKeys.WebProfileChangePassword);

    public string ProfilePasswordCurrentLabel => T(L10nKeys.WebProfileCurrentPassword);

    public string ProfilePasswordNewLabel => T(L10nKeys.WebProfileNewPassword);

    public string ProfilePasswordRepeatLabel => T(L10nKeys.WebProfileRepeatPassword);

    public string ProfilePasswordHint => T(L10nKeys.WebProfilePasswordHint);

    public string ProfilePasswordChangeLabel => T(L10nKeys.WebProfileChangePassword);

    public string ProfilePasswordMessage => _profilePasswordMessage;

    public bool HasProfilePasswordMessage => _profilePasswordMessage.Length > 0;

    public bool IsProfilePasswordMessageError => _isProfilePasswordMessageError;

    // ---- local profile ----------------------------------------------------------------

    public string ProfileLocalTitle => T(L10nKeys.AdminPageProfile);

    public string ProfileLocalHint => T(L10nKeys.AdminProfileLead);

    public string ProfileLocalNameLabel => T(L10nKeys.AdminProfileName);

    public string ProfileLocalName
    {
        get => _profileLocalName;
        set
        {
            if (_profileLocalName == value)
            {
                return;
            }

            _profileLocalName = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSaveLocalProfile));
        }
    }

    public string ProfileLocalNameHint =>
        string.Format(T(L10nKeys.AdminProfileHint), _localProfile.SystemName);

    public string ProfileLocalResetLabel => T(L10nKeys.AdminProfileReset);

    public string ProfileLocalSaveLabel => T(L10nKeys.CommonSave);

    public string ProfileLocalServerOnlyNote => T(L10nKeys.AdminProfileServerOnly);

    public bool CanSaveLocalProfile =>
        IsLocalProfileVisible &&
        !_isProfileBusy &&
        !string.Equals(
            _profileLocalName.Trim(),
            _localProfile.EffectiveName,
            StringComparison.Ordinal);

    public bool CanResetLocalProfile =>
        IsLocalProfileVisible &&
        !_isProfileBusy &&
        _localProfile.ConfiguredName is not null;

    public string ProfileLocalMessage => _profileLocalMessage;

    public bool HasProfileLocalMessage => _profileLocalMessage.Length > 0;

    public bool IsProfileLocalMessageError => _isProfileLocalMessageError;

    // ---- commands ---------------------------------------------------------------------

    [RelayCommand]
    private void OpenProfile()
    {
        SelectedSection = AppSection.Profile;
    }

    [RelayCommand]
    private async Task RefreshProfileAsync()
    {
        if (_isProfileBusy)
        {
            return;
        }

        if (IsServerSource)
        {
            await LoadProfileAsync();
            return;
        }

        ResetLocalProfileDraft();
        NotifyProfileChanged();
    }

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (!CanSaveProfile ||
            !IsServerSource ||
            _isProfileBusy ||
            _administrationSource is not { } source ||
            _profileMe is not { } me ||
            _profileWorkspaceKey is not { } workspaceKey)
        {
            return;
        }

        var username = _profileUsernameDraft.Trim();
        var email = _profileEmailDraft.Trim();
        _isProfileBusy = true;
        _profileMessage = string.Empty;
        _isProfileMessageError = false;
        NotifyProfileChanged();
        try
        {
            var updated = await source.UpdateUserAsync(
                workspaceKey,
                me.Id,
                username,
                email,
                me.Version,
                CancellationToken.None);
            if (!IsCurrentProfileWorkspace(workspaceKey))
            {
                return;
            }

            _profileMe = updated;
            _profileUsernameDraft = updated.Username;
            _profileEmailDraft = updated.Email ?? string.Empty;
            _profileMessage = T(L10nKeys.ProfileSaved);
            _isProfileMessageError = false;
            SyncActiveServerAccount(updated);
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                await RefreshProfileDataQuietAsync(workspaceKey);
                _profileMessage = T(L10nKeys.SettingsConflictRetry);
                _isProfileMessageError = true;
            }
        }
        catch (TaskerApiException exception)
        {
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                _profileMessage = DescribeProfileError(exception, L10nKeys.ProfileSaveFailed);
                _isProfileMessageError = true;
            }
        }
        catch (Exception exception)
        {
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                _profileMessage = string.Format(T(L10nKeys.ProfileSaveFailed), exception.Message);
                _isProfileMessageError = true;
            }
        }
        finally
        {
            _isProfileBusy = false;
            NotifyProfileChanged();
        }
    }

    [RelayCommand]
    private async Task ChangeProfilePasswordAsync()
    {
        if (!IsProfileReady ||
            _isProfileBusy ||
            _administrationSource is not { } source ||
            _profileMe is not { } me ||
            _profileWorkspaceKey is not { } workspaceKey)
        {
            return;
        }

        var current = _profilePasswordCurrent;
        var next = _profilePasswordNew;
        var repeat = _profilePasswordRepeat;
        if (next.Length < 8)
        {
            _profilePasswordMessage = T(L10nKeys.WebCommonPasswordMin);
            _isProfilePasswordMessageError = true;
            NotifyProfileChanged();
            return;
        }

        if (!string.Equals(next, repeat, StringComparison.Ordinal))
        {
            _profilePasswordMessage = T(L10nKeys.WebProfilePasswordMismatch);
            _isProfilePasswordMessageError = true;
            NotifyProfileChanged();
            return;
        }

        _isProfileBusy = true;
        _profilePasswordMessage = string.Empty;
        _isProfilePasswordMessageError = false;
        NotifyProfileChanged();
        try
        {
            await source.ChangeUserPasswordAsync(
                workspaceKey,
                me.Id,
                current,
                next,
                CancellationToken.None);
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                _profilePasswordCurrent = string.Empty;
                _profilePasswordNew = string.Empty;
                _profilePasswordRepeat = string.Empty;
                _profilePasswordMessage = T(L10nKeys.WebProfilePasswordChanged);
                _isProfilePasswordMessageError = false;
                await TryReauthenticateAfterPasswordChangeAsync(me, next, workspaceKey);
            }
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                await RefreshProfileDataQuietAsync(workspaceKey);
                _profilePasswordMessage = T(L10nKeys.SettingsConflictRetry);
                _isProfilePasswordMessageError = true;
            }
        }
        catch (TaskerApiException exception)
        {
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                _profilePasswordMessage = DescribeProfileError(exception, L10nKeys.ProfilePasswordFailed);
                _isProfilePasswordMessageError = true;
            }
        }
        catch (Exception exception)
        {
            if (IsCurrentProfileWorkspace(workspaceKey))
            {
                _profilePasswordMessage = string.Format(T(L10nKeys.ProfilePasswordFailed), exception.Message);
                _isProfilePasswordMessageError = true;
            }
        }
        finally
        {
            _isProfileBusy = false;
            NotifyProfileChanged();
        }
    }

    [RelayCommand]
    private void SaveLocalProfile()
    {
        if (!CanSaveLocalProfile)
        {
            return;
        }

        var value = _profileLocalName.Trim();
        if (value.Length > LocalProfileStore.MaxNameLength)
        {
            _profileLocalMessage = string.Format(
                T(L10nKeys.AdminProfileTooLong),
                LocalProfileStore.MaxNameLength);
            _isProfileLocalMessageError = true;
        }
        else
        {
            try
            {
                _localProfile.SetName(value.Length == 0 ? null : value);
                _profileLocalName = _localProfile.EffectiveName;
                _profileLocalMessage = string.Format(T(L10nKeys.AdminProfileSaved), _profileLocalName);
                _isProfileLocalMessageError = false;
            }
            catch (Exception exception)
            {
                _profileLocalMessage = string.Format(
                    T(L10nKeys.AdminProfileSaveFailed),
                    exception.Message);
                _isProfileLocalMessageError = true;
            }
        }

        NotifyProfileChanged();
    }

    [RelayCommand]
    private void ResetLocalProfile()
    {
        if (!CanResetLocalProfile)
        {
            return;
        }

        try
        {
            _localProfile.SetName(null);
            _profileLocalName = _localProfile.EffectiveName;
            _profileLocalMessage = string.Format(T(L10nKeys.AdminProfileSaved), _profileLocalName);
            _isProfileLocalMessageError = false;
        }
        catch (Exception exception)
        {
            _profileLocalMessage = string.Format(
                T(L10nKeys.AdminProfileSaveFailed),
                exception.Message);
            _isProfileLocalMessageError = true;
        }

        NotifyProfileChanged();
    }

    // ---- loading and source state ----------------------------------------------------

    private async Task LoadProfileAsync(CancellationToken cancellationToken = default)
    {
        if (_isProfileBusy || !IsServerSource || _administrationSource is null)
        {
            return;
        }

        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } workspaceKey,
                WorkspaceState: var workspaceState,
            } ||
            !string.Equals(workspaceState, "open", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        CancelProfileRequest();
        _profileWorkspaceKey = workspaceKey;
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _profileCts = cts;
        _profilePhase = AdministrationPhase.Loading;
        _profileError = string.Empty;
        NotifyProfileChanged();
        try
        {
            var me = await _administrationSource.GetMeAsync(workspaceKey, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_profileCts, cts))
            {
                return;
            }

            if (me is null)
            {
                _profileMe = null;
                _profilePhase = AdministrationPhase.Error;
                _profileError = string.Format(
                    T(L10nKeys.ProfileLoadFailed),
                    "The current user is not available");
            }
            else
            {
                ApplyProfileMe(me, resetDrafts: true);
                _profilePhase = AdministrationPhase.Ready;
                _profileError = string.Empty;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (ReferenceEquals(_profileCts, cts))
            {
                _profilePhase = AdministrationPhase.Idle;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return;
        }
        catch (TaskerApiException exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_profileCts, cts))
            {
                return;
            }

            _profileMe = null;
            _profilePhase = AdministrationPhase.Error;
            _profileError = exception.StatusCode == 401
                ? T(L10nKeys.ErrorAuthSessionExpired)
                : string.Format(T(L10nKeys.ProfileLoadFailed), exception.Message);
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_profileCts, cts))
            {
                return;
            }

            _profileMe = null;
            _profilePhase = AdministrationPhase.Error;
            _profileError = string.Format(T(L10nKeys.ProfileLoadFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_profileCts, cts))
            {
                _profileCts = null;
                cts.Dispose();
                NotifyProfileChanged();
            }
        }
    }

    private void ApplyProfileMe(TaskerAdminUser me, bool resetDrafts)
    {
        _profileMe = me;
        if (resetDrafts)
        {
            _profileUsernameDraft = me.Username;
            _profileEmailDraft = me.Email ?? string.Empty;
            _profileMessage = string.Empty;
            _isProfileMessageError = false;
            _profilePasswordCurrent = string.Empty;
            _profilePasswordNew = string.Empty;
            _profilePasswordRepeat = string.Empty;
            _profilePasswordMessage = string.Empty;
            _isProfilePasswordMessageError = false;
        }
    }

    private async Task RefreshProfileDataQuietAsync(string workspaceKey)
    {
        if (_administrationSource is null)
        {
            return;
        }

        try
        {
            var me = await _administrationSource.GetMeAsync(workspaceKey, CancellationToken.None);
            if (me is null || !IsCurrentProfileWorkspace(workspaceKey))
            {
                return;
            }

            _profileMe = me;
            _profilePhase = AdministrationPhase.Ready;
            _profileError = string.Empty;
        }
        catch (Exception)
        {
            // Keep the current state and the draft: a failed refresh must not hide the error.
        }
    }

    private async Task TryReauthenticateAfterPasswordChangeAsync(
        TaskerAdminUser me,
        string newPassword,
        string workspaceKey)
    {
        if (_serverHub is null ||
            ActiveSourceTab is not { Kind: SourceTabKind.Server, ServerId: { } serverId } ||
            !_serverHub.Contains(serverId))
        {
            return;
        }

        var session = _serverHub.GetOrCreateSession(serverId);
        if (session.State != ServerSessionState.Ready)
        {
            return;
        }

        try
        {
            var result = await session.SignInAsync(me.Username, newPassword);
            if (result.Outcome == ServerAuthOutcome.Success && IsCurrentProfileWorkspace(workspaceKey))
            {
                ApplySignedInServer(result.Profile, serverId);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }
    }

    private bool IsCurrentProfileWorkspace(string workspaceKey)
    {
        return IsServerSource &&
               string.Equals(_profileWorkspaceKey, workspaceKey, StringComparison.Ordinal);
    }

    private void SyncActiveServerAccount(TaskerAdminUser updated)
    {
        if (_serverHub is null ||
            ActiveSourceTab is not { Kind: SourceTabKind.Server, ServerId: { } serverId } ||
            FindServer(serverId) is not { } existing)
        {
            return;
        }

        var profile = existing with
        {
            Email = updated.Email ?? existing.Email,
            UserId = updated.Id.ToString(),
            IsAdmin = updated.IsAdmin,
        };
        if (profile == existing)
        {
            return;
        }

        var index = _servers.FindIndex(server => server.Id == serverId);
        if (index < 0)
        {
            return;
        }

        _servers[index] = profile;
        _serverHub.Upsert(profile);
        SaveSettings();
        RebuildServerItems();
        NotifySourceTabsChanged();
    }

    private string DescribeProfileError(TaskerApiException exception, string fallbackKey)
    {
        if (exception.StatusCode == 401)
        {
            return T(L10nKeys.ErrorAuthSessionExpired);
        }

        if (exception.StatusCode == 429)
        {
            return T(L10nKeys.ErrorAuthTooManyAttempts);
        }

        if (exception.Code == "user.currentPasswordIncorrect")
        {
            return T(L10nKeys.ErrorUserCurrentPasswordIncorrect);
        }

        if (exception.StatusCode == 403)
        {
            return T(L10nKeys.ProfileForbidden);
        }

        if (exception.StatusCode == 409 || exception.Code == "entity.modified")
        {
            return T(L10nKeys.SettingsConflictRetry);
        }

        return string.Format(T(fallbackKey), exception.Message);
    }

    private void CancelProfileRequest()
    {
        var cts = _profileCts;
        _profileCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    /// <summary>Re-reads the profile at the start of a new source tab / when the section opens.</summary>
    private void PrepareProfileForCurrentSource()
    {
        ResetProfileLoadedState();
        if (!IsServerSource)
        {
            ResetLocalProfileDraft();
        }
    }

    private void ResetProfileLoadedState()
    {
        CancelProfileRequest();
        _profileWorkspaceKey = null;
        _profilePhase = AdministrationPhase.Idle;
        _profileMe = null;
        _profileError = string.Empty;
        _isProfileBusy = false;
        _profileUsernameDraft = string.Empty;
        _profileEmailDraft = string.Empty;
        _profileMessage = string.Empty;
        _isProfileMessageError = false;
        _profilePasswordCurrent = string.Empty;
        _profilePasswordNew = string.Empty;
        _profilePasswordRepeat = string.Empty;
        _profilePasswordMessage = string.Empty;
        _isProfilePasswordMessageError = false;
    }

    private void ResetLocalProfileDraft()
    {
        _profileLocalName = _localProfile.EffectiveName;
        _profileLocalMessage = string.Empty;
        _isProfileLocalMessageError = false;
    }

    /// <summary>Drops the loaded server profile when a server tab can no longer show its data.</summary>
    private void ResetServerProfileForGate()
    {
        if (!IsServerSource)
        {
            return;
        }

        ResetProfileLoadedState();
    }

    private string FormatDateLong(DateTimeOffset value)
    {
        var culture = CultureInfo.GetCultureInfo(CurrentLanguage == Language.Ru ? "ru-RU" : "en-US");
        return value.ToLocalTime().ToString(T(L10nKeys.ProfileDateFormat), culture);
    }

    private string FormatDateDayMonthYear(DateTimeOffset value)
    {
        var culture = CultureInfo.GetCultureInfo(CurrentLanguage == Language.Ru ? "ru-RU" : "en-US");
        return value.ToLocalTime().ToString(T(L10nKeys.AdminTokenDateFormat), culture);
    }

    private void NotifyProfileChanged()
    {
        OnPropertyChanged(nameof(IsProfileSelected));
        OnPropertyChanged(nameof(IsProfileScreenVisible));
        OnPropertyChanged(nameof(IsServerProfileVisible));
        OnPropertyChanged(nameof(IsLocalProfileVisible));
        OnPropertyChanged(nameof(ProfileTitle));
        OnPropertyChanged(nameof(ProfileLead));
        OnPropertyChanged(nameof(IsProfileLoading));
        OnPropertyChanged(nameof(IsProfileError));
        OnPropertyChanged(nameof(IsProfileReady));
        OnPropertyChanged(nameof(ProfileLoadingText));
        OnPropertyChanged(nameof(ProfileErrorText));
        OnPropertyChanged(nameof(ProfileRetryLabel));
        OnPropertyChanged(nameof(ProfileDisplayName));
        OnPropertyChanged(nameof(ProfileAvatarLetter));
        OnPropertyChanged(nameof(ProfileIsAdmin));
        OnPropertyChanged(nameof(ProfileAdminLabel));
        OnPropertyChanged(nameof(ProfileSinceText));
        OnPropertyChanged(nameof(ProfileAccountTitle));
        OnPropertyChanged(nameof(ProfileUsernameLabel));
        OnPropertyChanged(nameof(ProfileEmailLabel));
        OnPropertyChanged(nameof(IsProfileBusy));
        OnPropertyChanged(nameof(CanEditProfile));
        OnPropertyChanged(nameof(ProfileUsernameDraft));
        OnPropertyChanged(nameof(ProfileEmailDraft));
        OnPropertyChanged(nameof(CanSaveProfile));
        OnPropertyChanged(nameof(ProfileSaveLabel));
        OnPropertyChanged(nameof(ProfileMessage));
        OnPropertyChanged(nameof(HasProfileMessage));
        OnPropertyChanged(nameof(IsProfileMessageError));
        OnPropertyChanged(nameof(ProfilePasswordCurrent));
        OnPropertyChanged(nameof(ProfilePasswordNew));
        OnPropertyChanged(nameof(ProfilePasswordRepeat));
        OnPropertyChanged(nameof(CanChangePassword));
        OnPropertyChanged(nameof(ProfilePasswordTitle));
        OnPropertyChanged(nameof(ProfilePasswordCurrentLabel));
        OnPropertyChanged(nameof(ProfilePasswordNewLabel));
        OnPropertyChanged(nameof(ProfilePasswordRepeatLabel));
        OnPropertyChanged(nameof(ProfilePasswordHint));
        OnPropertyChanged(nameof(ProfilePasswordChangeLabel));
        OnPropertyChanged(nameof(ProfilePasswordMessage));
        OnPropertyChanged(nameof(HasProfilePasswordMessage));
        OnPropertyChanged(nameof(IsProfilePasswordMessageError));
        OnPropertyChanged(nameof(ProfileLocalTitle));
        OnPropertyChanged(nameof(ProfileLocalHint));
        OnPropertyChanged(nameof(ProfileLocalNameLabel));
        OnPropertyChanged(nameof(ProfileLocalName));
        OnPropertyChanged(nameof(ProfileLocalNameHint));
        OnPropertyChanged(nameof(ProfileLocalResetLabel));
        OnPropertyChanged(nameof(ProfileLocalSaveLabel));
        OnPropertyChanged(nameof(ProfileLocalServerOnlyNote));
        OnPropertyChanged(nameof(CanSaveLocalProfile));
        OnPropertyChanged(nameof(CanResetLocalProfile));
        OnPropertyChanged(nameof(ProfileLocalMessage));
        OnPropertyChanged(nameof(HasProfileLocalMessage));
        OnPropertyChanged(nameof(IsProfileLocalMessageError));
    }
}
