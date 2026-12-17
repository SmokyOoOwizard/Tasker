using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly DesktopSettingsStore _store;
    private readonly LocalizationService _localization;
    private string? _workspaceName;
    private readonly string? _systemCulture;

    [ObservableProperty]
    private AppSection _selectedSection;

    [ObservableProperty]
    private AppTheme _selectedTheme;

    [ObservableProperty]
    private AppLanguage _selectedLanguage;

    [ObservableProperty]
    private bool _sidebarVisible;

    public MainWindowViewModel(
        DesktopSettings settings,
        DesktopSettingsStore store,
        string? workspaceName = null,
        string? systemCulture = null)
    {
        _store = store;
        _workspaceName = workspaceName;
        _systemCulture = systemCulture;
        _localization = new LocalizationService(settings.Language, systemCulture);
        _selectedSection = settings.Section;
        _selectedTheme = settings.Theme;
        _selectedLanguage = settings.Language;
        _sidebarVisible = settings.SidebarVisible;
    }

    public event EventHandler<AppTheme>? ThemeChanged;

    public Language CurrentLanguage => _localization.Language;

    public string LanguageLabel => _localization.LanguageCode;

    public bool HasWorkspace => _workspaceName is not null;

    public string WindowTitle => _workspaceName ?? AppName;

    public string WorkspaceTabTitle => _workspaceName ?? string.Empty;

    public string AppName => T(L10nKeys.AppName);

    public string ProjectName => T(L10nKeys.ProjectNone);

    public string LogoLetter => T(L10nKeys.AppLogoLetter).ToUpperInvariant();

    public string SidebarProjectTooltip => T(L10nKeys.SidebarProject);

    public string SearchLabel => T(L10nKeys.SidebarSearch);

    public string SearchShortcut => T(L10nKeys.SidebarSearchShortcut);

    public string SectionTasks => T(L10nKeys.SectionTasks);

    public string SectionBoards => T(L10nKeys.SectionBoards);

    public string SectionSettings => T(L10nKeys.SectionSettings);

    public string SectionAdmin => T(L10nKeys.SectionAdmin);

    public string TaskListTitle => T(L10nKeys.TaskListTitle);

    public string SidebarProfile => T(L10nKeys.SidebarProfile);

    public string SidebarLanguageTooltip => T(L10nKeys.SidebarLanguage);

    public string ThemeMenuLabel => T(L10nKeys.AppSettingsTheme);

    public string SidebarShowLabel => T(L10nKeys.SidebarShow);

    public string WorkspaceOpenLabel => T(L10nKeys.WorkspaceOpen);

    public string TabCloseHelp => T(L10nKeys.WorkspaceCloseTab);

    public string DaemonTitle => T(L10nKeys.DaemonTitle);

    public string DaemonStatusText => T(L10nKeys.DaemonStarting);

    public string ContentMessage => T(L10nKeys.OverviewNoWorkspace);

    public string BreadcrumbSeparator => T(L10nKeys.BreadcrumbSeparator);

    public string LanguageSystemLabel => T(L10nKeys.LanguageSystem);

    public string LanguageRuLabel => T(L10nKeys.LanguageRu);

    public string LanguageEnLabel => T(L10nKeys.LanguageEn);

    public string ThemeSystemLabel => T(L10nKeys.ThemeSystem);

    public string ThemeLightLabel => T(L10nKeys.ThemeLight);

    public string ThemeDarkLabel => T(L10nKeys.ThemeDark);

    public bool IsTasksSelected => SelectedSection == AppSection.Tasks;

    public bool IsBoardsSelected => SelectedSection == AppSection.Boards;

    public bool IsSettingsSelected => SelectedSection == AppSection.Settings;

    public bool IsAdminSelected => SelectedSection == AppSection.Admin;

    public bool IsSidebarHidden => !SidebarVisible;

    public string SidebarToggleHelp => T(SidebarVisible ? L10nKeys.SidebarHide : L10nKeys.SidebarShow);

    public string CurrentBreadcrumbTitle => SelectedSection switch
    {
        AppSection.Tasks => TaskListTitle,
        AppSection.Boards => SectionBoards,
        AppSection.Settings => SectionSettings,
        AppSection.Admin => SectionAdmin,
        _ => AppName,
    };

    public bool IsThemeSystem => SelectedTheme == AppTheme.System;

    public bool IsThemeLight => SelectedTheme == AppTheme.Light;

    public bool IsThemeDark => SelectedTheme == AppTheme.Dark;

    public bool IsLanguageSystem => SelectedLanguage == AppLanguage.System;

    public bool IsLanguageRu => SelectedLanguage == AppLanguage.Ru;

    public bool IsLanguageEn => SelectedLanguage == AppLanguage.En;

    [RelayCommand]
    private void SelectSection(AppSection section)
    {
        SelectedSection = section;
    }

    [RelayCommand]
    private void SetTheme(AppTheme theme)
    {
        SelectedTheme = theme;
    }

    [RelayCommand]
    private void SetLanguage(AppLanguage language)
    {
        SelectedLanguage = language;
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        SidebarVisible = !SidebarVisible;
    }

    [RelayCommand]
    private void CloseWorkspaceTab()
    {
        _workspaceName = null;
        OnPropertyChanged(nameof(HasWorkspace));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(WorkspaceTabTitle));
    }

    partial void OnSelectedSectionChanged(AppSection value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsTasksSelected));
        OnPropertyChanged(nameof(IsBoardsSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsAdminSelected));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
    }

    partial void OnSelectedThemeChanged(AppTheme value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
        ThemeChanged?.Invoke(this, value);
    }

    partial void OnSelectedLanguageChanged(AppLanguage value)
    {
        _localization.SetChoice(value, _systemCulture);
        SaveSettings();
        RefreshLocalization();
    }

    partial void OnSidebarVisibleChanged(bool value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsSidebarHidden));
        OnPropertyChanged(nameof(SidebarToggleHelp));
    }

    private string T(string key) => _localization.Get(key);

    private void SaveSettings()
    {
        _store.TrySave(new DesktopSettings
        {
            Theme = SelectedTheme,
            Language = SelectedLanguage,
            Section = SelectedSection,
            SidebarVisible = SidebarVisible,
        });
    }

    private void RefreshLocalization()
    {
        OnPropertyChanged(nameof(CurrentLanguage));
        OnPropertyChanged(nameof(LanguageLabel));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(AppName));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(SidebarProjectTooltip));
        OnPropertyChanged(nameof(SearchLabel));
        OnPropertyChanged(nameof(SearchShortcut));
        OnPropertyChanged(nameof(SectionTasks));
        OnPropertyChanged(nameof(SectionBoards));
        OnPropertyChanged(nameof(SectionSettings));
        OnPropertyChanged(nameof(SectionAdmin));
        OnPropertyChanged(nameof(TaskListTitle));
        OnPropertyChanged(nameof(SidebarProfile));
        OnPropertyChanged(nameof(SidebarLanguageTooltip));
        OnPropertyChanged(nameof(ThemeMenuLabel));
        OnPropertyChanged(nameof(SidebarShowLabel));
        OnPropertyChanged(nameof(WorkspaceOpenLabel));
        OnPropertyChanged(nameof(TabCloseHelp));
        OnPropertyChanged(nameof(DaemonTitle));
        OnPropertyChanged(nameof(DaemonStatusText));
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(BreadcrumbSeparator));
        OnPropertyChanged(nameof(LanguageSystemLabel));
        OnPropertyChanged(nameof(LanguageRuLabel));
        OnPropertyChanged(nameof(LanguageEnLabel));
        OnPropertyChanged(nameof(ThemeSystemLabel));
        OnPropertyChanged(nameof(ThemeLightLabel));
        OnPropertyChanged(nameof(ThemeDarkLabel));
        OnPropertyChanged(nameof(SidebarToggleHelp));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
    }
}
