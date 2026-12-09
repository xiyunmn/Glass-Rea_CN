using System.Globalization;
using GlassRea.App.Controls;
using GlassRea.App.Support;
using GlassRea.Core.Alerts;
using GlassRea.Core.Localization;
using GlassRea.Core.Paths;
using GlassRea.Core.Protocol;
using GlassRea.Core.Updates;
using GlassRea.Core.Usage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace GlassRea.App.Pages;

public sealed partial class SettingsPage : UserControl, IPage
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Glass-Rea";
    /// <summary>The Store copy's startup task (Store\Package.appxmanifest).</summary>
    private const string StartupTaskId = "GlassReaAtSignIn";
    private const double Gb = 1024d * 1024 * 1024;
    private static readonly string[] PriorityValues = [Priority.Normal, Priority.AboveNormal, Priority.High];
    private static int _section; // the section stays picked between visits
    public const int About = 4;
    private static event Action<int>? SectionRequested;
    private bool _checking, _installing;
    private readonly Dictionary<string, Button> _swatches = [];
    private readonly Grid[] _sections;
    private readonly IReadOnlyList<LanguageOption> _languages;
    private bool _loading = true, _loaded, _showingStartup;

    public SettingsPage()
    {
        InitializeComponent();
        _sections = [GeneralSection, NotificationsSection, DataSection, AppearanceSection, AboutSection];
        _languages = Strings.Available();
        ApplyLocalization();
        SectionPick.SelectionChanged += i => ShowSection(i, animate: true);
        ShowSection(_section, animate: false);
        PriorityPick.SelectionChanged += OnPriority;
        MonthDayPick.ItemsSource = Enumerable.Range(1, 31).Select(Cycle.Ordinal).ToList();
        WeekPick.SelectionChanged += _ => OnCycle(WeekPick, null!);
        LanguagePick.ItemsSource = _languages.Select(l => l.Name).ToList();
        var langIndex = Enumerable.Range(0, _languages.Count).FirstOrDefault(i =>
            string.Equals(_languages[i].Code, Preferences.State.Language, StringComparison.OrdinalIgnoreCase), 0);
        LanguagePick.SelectedIndex = langIndex;
        ShowLocalSettings();
        ThemePick.SelectionChanged += i => Appearance.Update(s => s.Theme = (ThemeChoice)i);
        Swatches.ItemsSource = Appearance.Palettes.Select(Swatch).ToList();
        BuildGlassControls();
        ShowAppearance();
        Unloaded += (_, _) => Appearance.Changed -= ShowAppearance;
        Loaded += (_, _) => { ShowAppearance(); Appearance.Changed += ShowAppearance; };
        VersionText.Text = Packaging.IsPackaged
            ? Strings.F("settings.about.versionStore", "Version {0}, from the Microsoft Store", Updater.Current.ToString(3))
            : Strings.F("settings.about.version", "Version {0}", Updater.Current.ToString(3));
        AutoUpdateBox.IsOn = Preferences.State.CheckForUpdates;
        if (Packaging.IsPackaged) CheckButton.Visibility = AutoUpdateRow.Visibility = Visibility.Collapsed;
        // Only the Store copy has a listing to rate.
        if (Packaging.IsPackaged) RateButton.Visibility = Visibility.Visible;
        ShowUpdate();
        // The page is kept between visits: listen only while it's on screen.
        Unloaded += (_, _) => { SectionRequested -= OnSectionRequested; Updater.Checked -= OnUpdateChecked; };
        Loaded += (_, _) =>
        {
            SectionRequested += OnSectionRequested;
            Updater.Checked += OnUpdateChecked;
            if (SectionPick.SelectedIndex != _section) ShowSection(_section, animate: false);
            ShowUpdate();
        };
        _loading = false;
    }

    private void ApplyLocalization()
    {
        SectionPick.SetItems(
            Strings.T("settings.sec.general", "General"),
            Strings.T("settings.sec.notifications", "Notifications"),
            Strings.T("settings.sec.data", "Data"),
            Strings.T("settings.sec.appearance", "Appearance"),
            Strings.T("settings.sec.about", "About"));
        AutomationProperties.SetName(SectionPick, Strings.T("settings.sectionsAuto", "Settings sections"));

        StartupCardTitle.Text = Strings.T("settings.startup.card", "Startup");
        StartWithWindowsTitle.Text = Strings.T("settings.startup.startWithWindows", "Start with Windows");
        AutomationProperties.SetName(StartupBox, StartWithWindowsTitle.Text);
        StartupCaption.Text = Strings.T("settings.startup.opensAtSignIn", "Opens when you sign in");
        StartHiddenTitle.Text = Strings.T("settings.startup.startHidden", "Start hidden in the tray");
        AutomationProperties.SetName(StartHiddenBox, StartHiddenTitle.Text);
        StartHiddenCaption.Text = Strings.T("settings.startup.startHiddenCaption", "No window at sign-in, just the tray icon");
        StartupNote.Text = Strings.T("settings.startup.note", "Recording runs whether this window is open or not, for what's on under Permissions.");

        WindowCardTitle.Text = Strings.T("settings.window.card", "Window");
        MinimizeTrayTitle.Text = Strings.T("settings.window.minimize", "Minimize to the tray");
        AutomationProperties.SetName(MinimizeTrayBox, MinimizeTrayTitle.Text);
        MinimizeTrayCaption.Text = Strings.T("settings.window.minimizeCaption", "Minimizing hides the window from the taskbar");
        CloseTrayTitle.Text = Strings.T("settings.window.close", "Close to the tray");
        AutomationProperties.SetName(CloseTrayBox, CloseTrayTitle.Text);
        CloseTrayCaption.Text = Strings.T("settings.window.closeCaption", "Closing keeps Glass-Rea in the tray");
        WindowNote.Text = Strings.T("settings.window.note", "With Close to the tray off, closing the window quits the app and its notifications. Recording carries on.");

        PerformanceCardTitle.Text = Strings.T("settings.perf.card", "Performance");
        UltraTitle.Text = Strings.T("settings.perf.ultra", "Ultra performance");
        AutomationProperties.SetName(UltraBox, UltraTitle.Text);
        UltraCaption.Text = Strings.T("settings.perf.ultraCaption", "Solid glass, a plain window and no animations, for the least processor while the window is open");
        PriorityTitle.Text = Strings.T("settings.perf.priority", "Ask Windows for priority");
        PriorityCaption.Text = Strings.T("settings.perf.priorityCaption", "More processor time when the PC is busy, so recording and live numbers keep up");
        AutomationProperties.SetName(PriorityPick, Strings.T("settings.perf.priorityAuto", "Priority"));
        PriorityPick.SetItems(
            Strings.T("settings.perf.normal", "Normal"),
            Strings.T("settings.perf.aboveNormal", "Above normal"),
            Strings.T("settings.perf.high", "High"));
        PriorityNote.Text = Strings.T("settings.perf.note", "Normal suits most PCs. High can slow games and other apps a little.");

        LanguageCardTitle.Text = Strings.T("lang.title", "Language");
        LanguageCaption.Text = Strings.T("lang.caption", "Display language for Glass-Rea");
        AutomationProperties.SetName(LanguagePick, Strings.T("lang.automation", "Language"));

        PermissionsCardTitle.Text = Strings.T("settings.perm.card", "Permissions");
        PermissionsNote.Text = Strings.T("settings.perm.note", "The service runs with system rights and uses them only for what's on here. Turning one off stops it at once; turning off Blocking apps lifts every block.");
        DeleteHistoryTitle.Text = Strings.T("settings.perm.deleteTitle", "Delete history");
        DeleteHistoryCaption.Text = Strings.T("settings.perm.deleteCaption", "Usage, connections, devices and alerts recorded so far. Settings and blocks stay.");
        DeleteHistoryButton.Content = Strings.T("settings.perm.deleteButton", "Delete history");

        NotifyWhatTitle.Text = Strings.T("settings.notify.whatCard", "What to tell you about");
        NewAppTitle.Text = Strings.T("settings.notify.newApp", "A new app goes online");
        NewAppCaption.Text = Strings.T("settings.notify.newAppCaption", "The first time a program uses the internet");
        AutomationProperties.SetName(NewAppBox, Strings.T("settings.notify.newAppAuto", "Alert when a new app goes online"));
        NewDeviceTitle.Text = Strings.T("settings.notify.newDevice", "A new device joins your network");
        NewDeviceCaption.Text = Strings.T("settings.notify.newDeviceCaption", "A phone, laptop or gadget not seen before");
        AutomationProperties.SetName(NewDeviceBox, Strings.T("settings.notify.newDeviceAuto", "Alert when a new device joins"));
        PresenceTitle.Text = Strings.T("settings.notify.presence", "A device leaves or comes back");
        PresenceCaption.Text = Strings.T("settings.notify.presenceCaption", "Missing for 15 minutes, then back again");
        AutomationProperties.SetName(PresenceBox, Strings.T("settings.notify.presenceAuto", "Alert when a device leaves or comes back"));
        NotifyLimitsNote.Text = Strings.T("settings.notify.limitsNote", "Data limit warnings are always on once a limit is set, at 80% and at 100%.");
        WinNotifyTitle.Text = Strings.T("settings.notify.winCard", "Windows notifications");
        ShowNotifyTitle.Text = Strings.T("settings.notify.show", "Show notifications");
        ShowNotifyCaption.Text = Strings.T("settings.notify.showCaption", "When off, alerts are only listed on the Alerts page");
        AutomationProperties.SetName(ShowNotifyBox, Strings.T("settings.notify.showAuto", "Show Windows notifications"));
        TryNotifyTitle.Text = Strings.T("settings.notify.try", "Try it");
        TryNotifyCaption.Text = Strings.T("settings.notify.tryCaption", "Each one has a short title and a line on what it means");
        TestNotifyButton.Content = Strings.T("settings.notify.tryButton", "Send a test");
        DndNote.Text = Strings.T("settings.notify.dndNote", "Windows' Do not disturb and Focus hold them back until you're free.");

        LimitsCardTitle.Text = Strings.T("settings.data.limitsCard", "Data limits");
        DailyLimitTitle.Text = Strings.T("settings.data.daily", "Daily limit");
        DailyLimitCaption.Text = Strings.T("settings.data.dailyCaption", "Starts again at midnight");
        DailyBox.PlaceholderText = MonthlyBox.PlaceholderText = Strings.T("settings.data.none", "None");
        AutomationProperties.SetName(DailyBox, Strings.T("settings.data.dailyAuto", "Daily limit in GB"));
        MonthlyLimitTitle.Text = Strings.T("settings.data.monthly", "Monthly limit");
        MonthlyResetText.Text = FormatMonthlyReset(Cycle.DefaultMonthDay);
        AutomationProperties.SetName(MonthlyBox, Strings.T("settings.data.monthlyAuto", "Monthly limit in GB"));
        LimitsNote.Text = Strings.T("settings.data.limitsNote", "Counts internet traffic on every network together. Leave empty for no limit.");
        TunnelsCardTitle.Text = Strings.T("settings.data.tunnelsCard", "VPN tunnels");
        TunnelsDesc.Text = Strings.T("settings.data.tunnelsDesc", "A VPN such as Cloudflare WARP takes every app's traffic, encrypts it, and sends it again as its own. Glass-Rea already counts each app by itself, so the VPN's copy is the same data twice. It's listed, but never added to your totals.");
        AutomationProperties.SetName(TunnelBox, Strings.T("settings.data.tunnelsAuto", "VPN tunnel programs, comma separated"));
        TunnelNote.Text = Strings.T("settings.data.tunnelsNote", "Program file names, separated by commas.");
        CycleCardTitle.Text = Strings.T("settings.data.cycleCard", "When usage starts again");
        MonthDayTitle.Text = Strings.T("settings.data.monthDay", "Monthly reset day");
        MonthDayCaption.Text = Strings.T("settings.data.monthDayCaption", "Match your internet plan's billing day");
        AutomationProperties.SetName(MonthDayPick, MonthDayTitle.Text);
        WeekStartTitle.Text = Strings.T("settings.data.weekStart", "Weeks start on");
        WeekStartCaption.Text = Strings.T("settings.data.weekStartCaption", "For the Week view and its totals");
        WeekPick.SetItems(Cycle.WeekStarts.Select(Cycle.WeekdayDisplay).ToArray());
        CycleNote.Text = Strings.T("settings.data.cycleNote", "Days start at midnight. A reset day of 29 to 31 falls on the last day of shorter months.");
        NetworksCardTitle.Text = Strings.T("settings.data.networksCard", "Networks");
        NetworksDesc.Text = Strings.T("settings.data.networksDesc", "Use is counted on the network this PC was on, Wi-Fi or wired; with a VPN on, on the network underneath it. Pick one at the top of Overview, Apps or Connections to see only its share.");
        NoNetworks.Text = Strings.T("settings.data.noNetworks", "No network yet. The one this PC is on shows here within a few seconds.");

        AppearanceCardTitle.Text = Strings.T("settings.look.card", "Appearance");
        ThemeTitle.Text = Strings.T("settings.look.theme", "Theme");
        ThemeCaption.Text = Strings.T("settings.look.themeCaption", "Light, dark, or whatever Windows uses");
        ThemePick.SetItems(
            Strings.T("settings.look.themeSystem", "System"),
            Strings.T("settings.look.themeLight", "Light"),
            Strings.T("settings.look.themeDark", "Dark"));
        AccentTitle.Text = Strings.T("settings.look.accent", "Accent colour");
        AccentCaption.Text = Strings.T("settings.look.accentCaption", "Use your Windows accent, or pick one of ours");
        var follow = Strings.T("settings.look.followWindows", "Follow Windows");
        FollowBox.OnContent = FollowBox.OffContent = follow;
        GlassCardTitle.Text = Strings.T("settings.glass.card", "Glass");
        ResetGlassButton.Content = Strings.T("settings.glass.reset", "Reset glass");
        EffectsNote.Text = Strings.T("settings.glass.note", "With Ultra performance on, or Transparency effects off in Windows settings, the app stays solid whatever these say. Windows sets how strongly the window itself blurs the desktop; Frosting controls the app's own glass.");

        MadeByText.Text = Strings.T("settings.about.madeBy", "Made by Tem Revil");
        AboutDesc.Text = Strings.T("settings.about.desc", "A personal network monitor for this PC: what uses the internet, how much, and what's on your network.");
        FeedbackLabel.Text = Strings.T("settings.about.feedback", "Send feedback");
        AutomationProperties.SetName(FeedbackButton, Strings.T("settings.about.feedbackAuto", "Send feedback about Glass-Rea"));
        RateLabel.Text = Strings.T("settings.about.rate", "Rate Glass-Rea");
        AutomationProperties.SetName(RateButton, Strings.T("settings.about.rateAuto", "Rate Glass-Rea in the Microsoft Store"));
        AutomationProperties.SetName(VisitSiteLink, Strings.T("settings.about.visitAuto", "Visit temrevil.com"));
        ServiceCardTitle.Text = Strings.T("settings.about.serviceCard", "Recording service");
        UpdatesCardTitle.Text = Strings.T("settings.about.updatesCard", "Updates");
        CheckLabel.Text = Strings.T("settings.about.checkNow", "Check now");
        AutomationProperties.SetName(CheckButton, Strings.T("settings.about.checkAuto", "Check for updates now"));
        InstallButton.Content = Strings.T("settings.about.downloadInstall", "Download and install");
        ReleaseLink.Content = Strings.T("settings.about.releaseNotesLink", "Release notes on GitHub");
        AutoUpdateTitle.Text = Strings.T("settings.about.autoUpdate", "Check for updates automatically");
        AutoUpdateCaption.Text = Strings.T("settings.about.autoUpdateCaption", "Once a day, with a notification when a new version is out");
        AutomationProperties.SetName(AutoUpdateBox, AutoUpdateTitle.Text);
        LogsCardTitle.Text = Strings.T("settings.about.logsCard", "Logs");
        LogsDesc.Text = Strings.T("settings.about.logsDesc", "Glass-Rea notes crashes, errors, moments the window stopped responding and anything that was slow, here on this PC. Nothing leaves it unless you send it. If something went wrong, send the logs to temrevil@gmail.com with a line on what happened.");
        EmailLogsLabel.Text = Strings.T("settings.about.emailLogs", "Email the logs");
        SaveLogsLabel.Text = Strings.T("settings.about.saveLogs", "Save a copy");
        OpenLogsLabel.Text = Strings.T("settings.about.openLogs", "Open the logs folder");
    }

    private static string FormatMonthlyReset(int day) => Strings.IsEnglish
        ? $"Starts again on the {Cycle.Ordinal(day)}"
        : Strings.F("settings.data.monthlyCaption", "Starts again on the {0}", day);

    private void OnLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguagePick.SelectedIndex < 0 || LanguagePick.SelectedIndex >= _languages.Count) return;
        var chosen = _languages[LanguagePick.SelectedIndex].Code;
        if (string.Equals(Preferences.State.Language, chosen, StringComparison.OrdinalIgnoreCase)) return;
        Preferences.Update(p => p.Language = chosen);
        Strings.Use(chosen);
    }

    /// <summary>Makes Settings open on <paramref name="section"/>, now if it's showing, or the next time it is.</summary>
    public static void Open(int section)
    {
        _section = section;
        SectionRequested?.Invoke(section);
    }

    private void OnSectionRequested(int section) => DispatcherQueue.TryEnqueue(() => ShowSection(section, animate: true));

    private void OnUpdateChecked() => DispatcherQueue.TryEnqueue(ShowUpdate);

    // ---------- updates ----------

    private void ShowUpdate()
    {
        if (Packaging.IsPackaged)
        {
            UpdateText.Text = Strings.T("settings.about.storeUpdates", "The Microsoft Store keeps Glass-Rea up to date: it installs each new version by itself, keeping your history and settings.");
            return;
        }
        if (_installing) return;
        var release = Updater.Available;
        if (release is not null)
        {
            var when = release.Published > DateTimeOffset.MinValue
                ? Strings.F("settings.about.updatePublished", ", released {0}", Fmt.Date(release.Published.ToUnixTimeSeconds()))
                : "";
            UpdateText.Text = Strings.F("settings.about.updateAvailable", "Version {0} is available{1}. You have {2}. Your history and settings are kept.",
                release.Version.ToString(3), when, Updater.Current.ToString(3));
            ReleaseNotes.Text = Releases.PlainNotes(release.Notes) is { Length: > 0 } notes ? notes
                : Strings.T("settings.about.noReleaseNotes", "No notes were published with this release.");
            ReleaseLink.NavigateUri = new Uri(release.PageUrl);
            ReleasePanel.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateText.Text = Updater.LastChecked is { } at
                ? Strings.F("settings.about.upToDate", "You have the latest version, {0}. Checked {1}.", Updater.Current.ToString(3), Fmt.Ago(at.ToUnixTimeSeconds()))
                : Strings.T("settings.about.checkPrompt", "Glass-Rea's releases are published on GitHub. Check to see if there's a newer one.");
            ReleasePanel.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (_checking) return;
        _checking = true;
        CheckButton.IsEnabled = false;
        CheckRing.IsActive = true;
        CheckRing.Visibility = Visibility.Visible;
        CheckLabel.Text = Strings.T("settings.about.checking", "Checking");
        try
        {
            await Updater.Check();
            ShowUpdate();
        }
        catch (UpdateException ex) { UpdateText.Text = ex.Message; }
        finally
        {
            _checking = false;
            CheckButton.IsEnabled = true;
            CheckRing.IsActive = false;
            CheckRing.Visibility = Visibility.Collapsed;
            CheckLabel.Text = Strings.T("settings.about.checkNow", "Check now");
        }
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (Updater.Available is not { } release || _installing) return;
        _installing = true;
        InstallButton.IsEnabled = CheckButton.IsEnabled = false;
        DownloadBar.Value = 0;
        DownloadBar.Visibility = Visibility.Visible;
        UpdateText.Text = Strings.F("settings.about.downloading", "Downloading version {0} ({1})...", release.Version.ToString(3), Fmt.Bytes(release.SetupSize));
        try
        {
            var path = await Updater.Download(release, new Progress<double>(p => DownloadBar.Value = p));
            UpdateText.Text = Strings.T("settings.about.downloaded", "Downloaded and checked: it's the release's own file, properly signed. Windows will ask to let the setup make changes; it closes this window and opens the new version when it's done.");
            await Updater.Install(path);
        }
        catch (UpdateException ex) { UpdateText.Text = ex.Message; }
        finally
        {
            _installing = false;
            InstallButton.IsEnabled = CheckButton.IsEnabled = true;
            DownloadBar.Visibility = Visibility.Collapsed;
        }
    }

    private void OnAutoUpdate(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Preferences.Update(p => p.CheckForUpdates = AutoUpdateBox.IsOn);
    }

    public TimeSpan RefreshEvery => TimeSpan.FromSeconds(5);

    private void ShowSection(int index, bool animate)
    {
        _section = index;
        SectionPick.SelectedIndex = index;
        for (var i = 0; i < _sections.Length; i++) _sections[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        if (animate) Motion.Stagger(_sections[index], startDelayMs: 0);
    }

    // ---------- this PC: startup, window, notifications ----------

    private void ShowLocalSettings()
    {
        if (Packaging.IsPackaged) _ = ShowStartupTask();
        else
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            var entry = run?.GetValue(RunName) as string;
            StartupBox.IsOn = entry is not null;
            StartHiddenBox.IsOn = entry is null || entry.Contains("--tray", StringComparison.Ordinal);
            StartHiddenBox.IsEnabled = StartupBox.IsOn;
        }
        var p = Preferences.State;
        MinimizeTrayBox.IsOn = p.MinimizeToTray;
        CloseTrayBox.IsOn = p.CloseToTray;
        ShowNotifyBox.IsOn = p.ShowNotifications;
    }

    /// <summary>
    /// The Store copy starts at sign-in through its startup task, which Windows' Settings > Apps > Startup also turns
    /// on and off. Turned off there, only there can it be turned on again.
    /// </summary>
    private async Task ShowStartupTask()
    {
        var task = await Windows.ApplicationModel.StartupTask.GetAsync(StartupTaskId);
        _showingStartup = true;
        StartupBox.IsOn = task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        StartupBox.IsEnabled = task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.Disabled;
        StartupCaption.Text = task.State switch
        {
            Windows.ApplicationModel.StartupTaskState.DisabledByUser => Strings.T("settings.startup.disabledByUser", "Turned off in Windows' Settings > Apps > Startup; turn it on there"),
            Windows.ApplicationModel.StartupTaskState.DisabledByPolicy or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy => Strings.T("settings.startup.byPolicy", "Set by your organization"),
            _ => Strings.T("settings.startup.opensAtSignIn", "Opens when you sign in"),
        };
        StartHiddenBox.IsOn = Preferences.State.StartHidden;
        StartHiddenBox.IsEnabled = StartupBox.IsOn;
        _showingStartup = false;
    }

    private async Task SetStartupTask(bool on)
    {
        var task = await Windows.ApplicationModel.StartupTask.GetAsync(StartupTaskId);
        if (on) await task.RequestEnableAsync();
        else task.Disable();
        await ShowStartupTask();
    }

    private async void OnDeleteHistory(object sender, RoutedEventArgs e)
    {
        var ask = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = Appearance.IsDark ? ElementTheme.Dark : ElementTheme.Light, // a popup, outside the window's theme
            Title = Strings.T("settings.perm.deleteAskTitle", "Delete history?"),
            Content = Strings.T("settings.perm.deleteAskBody", "Usage, connections, devices and alerts recorded so far are removed. Settings and blocks stay."),
            PrimaryButtonText = Strings.T("common.delete", "Delete"),
            CloseButtonText = Strings.T("common.cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await ask.ShowAsync() != ContentDialogResult.Primary) return;
        DeleteHistoryButton.IsEnabled = false;
        try
        {
            await Service.Do("history.delete");
            DeleteHistoryCaption.Text = Strings.T("settings.perm.deleted", "Deleted. What's recorded from now on shows as usual.");
        }
        catch (Exception ex) when (Service.IsOffline(ex) || ex is ServiceException)
        {
            DeleteHistoryCaption.Text = Strings.F("settings.perm.deleteFailed", "Couldn't delete it: {0}", ex.Message);
        }
        finally { DeleteHistoryButton.IsEnabled = true; }
    }

    private void OnStartup(object sender, RoutedEventArgs e)
    {
        if (_loading || _showingStartup) return;
        StartHiddenBox.IsEnabled = StartupBox.IsOn;
        if (Packaging.IsPackaged)
        {
            Preferences.Update(p => p.StartHidden = StartHiddenBox.IsOn);
            if (ReferenceEquals(sender, StartupBox)) _ = SetStartupTask(StartupBox.IsOn);
            return;
        }
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (StartupBox.IsOn) run.SetValue(RunName, $"\"{Environment.ProcessPath}\"" + (StartHiddenBox.IsOn ? " --tray" : ""));
        else run.DeleteValue(RunName, false);
    }

    private void OnWindowPrefs(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Preferences.Update(p =>
        {
            p.MinimizeToTray = MinimizeTrayBox.IsOn;
            p.CloseToTray = CloseTrayBox.IsOn;
            p.ShowNotifications = ShowNotifyBox.IsOn;
        });
    }

    private void OnUltra(object sender, RoutedEventArgs e)
    {
        if (_loading || UltraBox.IsOn == Appearance.State.UltraPerformance) return;
        Appearance.Update(s => s.UltraPerformance = UltraBox.IsOn);
    }

    private void OnTestNotify(object sender, RoutedEventArgs e) =>
        App.Current.Notify(
            Strings.T("settings.notify.testTitle", "Notifications are working"),
            Strings.T("settings.notify.testBody", "This is how Glass-Rea tells you about new apps, new devices and data limits. Click one to see it on the Alerts page."),
            evenWhenOff: true);

    private async void OnPriority(int index)
    {
        if (_loading || !_loaded) return;
        var value = PriorityValues[index];
        var error = await Save(new() { [SettingKeys.Priority] = value });
        var self = Priority.ApplyToSelf(value);
        PriorityNote.Text = error ?? (self
            ? index == 0
                ? Strings.T("settings.perf.savedNormal", "Saved. Glass-Rea runs at normal priority.")
                : Strings.F("settings.perf.savedRaised", "Saved. Windows now gives Glass-Rea {0} priority.", PriorityLabel(index))
            : Strings.T("settings.perf.savedServiceOnly", "Saved for the service, but Windows refused it for this window."));
    }

    private static string PriorityLabel(int index) => index == 1
        ? Strings.T("settings.perf.aboveNormal", "above normal")
        : Strings.T("settings.perf.high", "high");

    // ---------- appearance (kept on this PC, applied at once) ----------

    private Button Swatch(PaletteDef p)
    {
        var displayName = Strings.T($"palette.{p.Key}", p.Name);
        var dot = new Ellipse
        {
            Width = 18, Height = 18,
            Fill = new LinearGradientBrush
            {
                StartPoint = new(0, 0), EndPoint = new(1, 1),
                GradientStops =
                {
                    new GradientStop { Offset = 0.5, Color = p.LightAccent },
                    new GradientStop { Offset = 0.5, Color = p.DarkAccent },
                },
            },
            Stroke = new SolidColorBrush(Appearance.WithAlpha(Microsoft.UI.Colors.Gray, 0.35)),
            StrokeThickness = 1,
        };
        var b = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { dot, new TextBlock { Text = displayName } } },
            CornerRadius = new CornerRadius(17),
            Padding = new Thickness(7, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(b, Strings.F("settings.look.accentAuto", "{0} accent", displayName));
        b.Click += (_, _) => Appearance.Update(s => { s.Palette = p.Key; s.FollowWindowsAccent = false; });
        _swatches[p.Key] = b;
        return b;
    }

    private void ShowAppearance()
    {
        _loading = true;
        var s = Appearance.State;
        ThemePick.SelectedIndex = (int)s.Theme;
        UltraBox.IsOn = s.UltraPerformance;
        FollowBox.IsOn = s.FollowWindowsAccent;
        foreach (var (key, b) in _swatches)
        {
            var on = !s.FollowWindowsAccent && key == s.Palette;
            b.IsEnabled = !s.FollowWindowsAccent;
            b.BorderThickness = new Thickness(on ? 2 : 1);
            b.BorderBrush = on ? (Brush)Application.Current.Resources["AccentBrush"] : (Brush)Application.Current.Resources["CardStrokeBrush"];
        }
        Swatches.Opacity = s.FollowWindowsAccent ? 0.45 : 1;
        foreach (var (def, slider, value) in _glassRows)
        {
            var v = def.Get(s);
            if ((int)Math.Round(slider.Value) != v) slider.Value = v;
            value.Text = def.Show(v);
        }
        var tint = Appearance.ParseTint(s.TintColor) ?? Microsoft.UI.Colors.White;
        _tintSwatch!.Fill = new SolidColorBrush(tint);
        _tintHex!.Text = s.TintColor;
        if (_tintPicker!.Color != tint) _tintPicker.Color = tint;
        EffectsNote.Opacity = Appearance.Solid ? 1 : 0.8;
        _loading = false;
    }

    private void OnFollow(object sender, RoutedEventArgs e)
    {
        if (!_loading) Appearance.Update(s => s.FollowWindowsAccent = FollowBox.IsOn);
    }

    /// <summary>One glass slider: what it's called, what it does, its range, and how it reads and writes the setting.</summary>
    private sealed record GlassSetting(string LabelKey, string Label, string CaptionKey, string Caption, int Min, int Max,
        Func<AppearanceState, int> Get, Action<AppearanceState, int> Set, Func<int, string> Show);

    private readonly List<(GlassSetting Def, Slider Slider, TextBlock Value)> _glassRows = [];
    private Rectangle? _tintSwatch;
    private TextBlock? _tintHex;
    private ColorPicker? _tintPicker;

    private static string Number(int v) => v.ToString(CultureInfo.InvariantCulture);
    private static string Percent(int v) => $"{Number(v)}%";

    /// <summary>The same controls as RealGlass's, in its order (Frosting is Blur, Glass opacity the inverse of Glass).</summary>
    private static readonly GlassSetting[] GlassSettings =
    [
        new("settings.glass.aberration", "Chromatic aberration", "settings.glass.aberrationCaption", "Splits light into its colours at the edge, like a prism", 0, 100,
            s => s.Aberration, (s, v) => s.Aberration = v, Number),
        new("settings.glass.frosting", "Frosting", "settings.glass.frostingCaption", "How much the glass softens what's behind it", 0, 100, s => s.Blur, (s, v) => s.Blur = v, Number),
        new("settings.glass.opacity", "Glass opacity", "settings.glass.opacityCaption", "How solid the glass and the cards are", 0, 100,
            s => 100 - s.Glass, (s, v) => s.Glass = 100 - v, Percent),
        new("settings.glass.light", "Light strength", "settings.glass.lightCaption", "How brightly the edge catches the light", 0, 300, s => s.Light, (s, v) => s.Light = v, Percent),
        new("settings.glass.softness", "Edge smoothness", "settings.glass.softnessCaption", "How softly the glass fades in at its edge", 0, 100, s => s.Softness, (s, v) => s.Softness = v, Percent),
        new("settings.glass.ior", "Refraction index", "settings.glass.iorCaption", "How strongly the edge bends what's behind it. Glass is 1.50, diamond 2.42", 110, 250,
            s => s.Ior, (s, v) => s.Ior = v, v => (v / 100.0).ToString("0.00", CultureInfo.InvariantCulture)),
        new("settings.glass.corners", "Corner radius", "settings.glass.cornersCaption", "How round the corners are, as a share of each shape's own", 0, 100,
            s => s.Corners, (s, v) => s.Corners = v, Percent),
        new("settings.glass.shininess", "Specular shininess", "settings.glass.shininessCaption", "Higher makes the highlight smaller and sharper", 1, 100,
            s => s.Shininess, (s, v) => s.Shininess = v, Number),
        new("settings.glass.thickness", "Thickness", "settings.glass.thicknessCaption", "How tall the edge stands. Thicker glass bends light further", 10, 300,
            s => s.Thickness, (s, v) => s.Thickness = v, Percent),
        new("settings.glass.tintStrength", "Tint strength", "settings.glass.tintStrengthCaption", "How much the tint colour shows", 0, 100, s => s.Tint, (s, v) => s.Tint = v, Percent),
    ];

    private void BuildGlassControls()
    {
        var cells = GlassSettings.Select(GlassRow).ToList();
        cells.Insert(cells.Count - 1, TintColourRow()); // the colour sits just before its strength
        for (var i = 0; i < cells.Count; i++)
        {
            if (i % 3 == 0) GlassGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(cells[i], i / 3);
            Grid.SetColumn(cells[i], i % 3);
            GlassGrid.Children.Add(cells[i]);
        }
    }

    private Border GlassRow(GlassSetting def)
    {
        var label = Strings.T(def.LabelKey, def.Label);
        var caption = Strings.T(def.CaptionKey, def.Caption);
        var value = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var slider = new Slider { Minimum = def.Min, Maximum = def.Max, StepFrequency = 1 };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) =>
        {
            if (!_loading) Appearance.Update(s => def.Set(s, (int)Math.Round(e.NewValue)));
        };
        _glassRows.Add((def, slider, value));
        return Cell(label, caption, value, slider);
    }

    private Border TintColourRow()
    {
        _tintSwatch = new Rectangle
        {
            Width = 18, Height = 18, RadiusX = 9, RadiusY = 9, StrokeThickness = 1,
            Stroke = new SolidColorBrush(Appearance.WithAlpha(Microsoft.UI.Colors.Gray, 0.35)),
        };
        _tintHex = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        _tintPicker = new ColorPicker
        {
            IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorSliderVisible = true,
            IsColorChannelTextInputVisible = false, IsHexInputVisible = true, ColorSpectrumShape = ColorSpectrumShape.Ring,
        };
        _tintPicker.ColorChanged += (_, e) =>
        {
            if (!_loading) Appearance.Update(s => s.TintColor = Appearance.ToHex(e.NewColor));
        };
        var pick = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _tintSwatch, _tintHex } },
            Flyout = new Flyout { Content = _tintPicker },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        var label = Strings.T("settings.glass.tintColor", "Tint colour");
        AutomationProperties.SetName(pick, label);
        return Cell(label, Strings.T("settings.glass.tintColorCaption", "What the glass is tinted with"), null, pick);
    }

    private static Border Cell(string label, string caption, TextBlock? value, FrameworkElement control)
    {
        var title = new Grid { Children = { new TextBlock { Text = label } } };
        if (value is not null) title.Children.Add(value);
        return new Border
        {
            Style = (Style)Application.Current.Resources["Row"],
            Child = new StackPanel
            {
                Spacing = 4,
                Children = { title, new TextBlock { Text = caption, Style = (Style)Application.Current.Resources["Caption"] }, control },
            },
        };
    }

    private void OnResetGlass(object sender, RoutedEventArgs e) => Appearance.Update(s => s.ResetGlass());

    // ---------- service settings (saved to the service as you change them) ----------

    // ---------- logs ----------

    private string? _serviceVersion;

    /// <summary>
    /// Packs the logs into a .zip in the temp folder, shows it in Explorer and opens a new email to the developer,
    /// since an email link can't attach a file itself.
    /// </summary>
    private async void OnSendLogs(object sender, RoutedEventArgs e)
    {
        SendLogsButton.IsEnabled = false;
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "Glass-Rea");
            Directory.CreateDirectory(dir);
            var zip = Path.Combine(dir, LogsFileName() + ".zip");
            await Task.Run(() => { using var file = File.Create(zip); Log.Bundle(file, _serviceVersion); });
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{zip}\"");
            var body = $"What happened (and roughly when):\r\n\r\n\r\n\r\nThe logs are attached: {Path.GetFileName(zip)}";
            await Windows.System.Launcher.LaunchUriAsync(new Uri($"mailto:{LogsTo}?subject={Uri.EscapeDataString($"Glass-Rea {Updater.Current.ToString(3)} logs")}&body={Uri.EscapeDataString(body)}"));
            ShowLogs(InfoBarSeverity.Informational,
                Strings.T("settings.about.logsEmailTitle", "Attach the file Explorer is showing"),
                Strings.F("settings.about.logsEmailBody", "Your email app should have opened a message to {0}. Drag {1} into it, say what happened, and send it.", LogsTo, Path.GetFileName(zip)));
        }
        catch (Exception ex)
        {
            Log.Error("Settings", "Couldn't prepare the logs to email", ex);
            ShowLogs(InfoBarSeverity.Error, Strings.T("settings.about.logsPrepareFailed", "Couldn't prepare the logs"), ex.Message);
        }
        finally { SendLogsButton.IsEnabled = true; }
    }

    private async void OnSaveLogs(object sender, RoutedEventArgs e)
    {
        SaveLogsButton.IsEnabled = false;
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = LogsFileName(), SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Desktop };
            picker.FileTypeChoices.Add(Strings.T("settings.about.zipFile", "Zip file"), [".zip"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance));
            if (await picker.PickSaveFileAsync() is not { } target) return;
            await Task.Run(() => { using var file = File.Create(target.Path); Log.Bundle(file, _serviceVersion); });
            ShowLogs(InfoBarSeverity.Success, Strings.T("settings.about.logsSaved", "Logs saved"), target.Path);
        }
        catch (Exception ex)
        {
            Log.Error("Settings", "Couldn't save the logs", ex);
            ShowLogs(InfoBarSeverity.Error, Strings.T("settings.about.logsSaveFailed", "Couldn't save the logs"), ex.Message);
        }
        finally { SaveLogsButton.IsEnabled = true; }
    }

    /// <summary>Windows' rating dialog for Glass-Rea, as the rating bar opens it. Offered even after a rating, to change it.</summary>
    private async void OnFeedback(object sender, RoutedEventArgs e) => await SurveyDialog.Open(XamlRoot);

    private async void OnRate(object sender, RoutedEventArgs e)
    {
        if (MainWindow.Instance is { } window) await Rating.Request(window);
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Log.File.Directory);
        System.Diagnostics.Process.Start("explorer.exe", $"\"{Log.File.Directory}\"");
    }

    private const string LogsTo = "temrevil@gmail.com";

    private static string LogsFileName() => "Glass-Rea logs " + DateTime.Now.ToString("yyyy-MM-dd HH-mm", System.Globalization.CultureInfo.InvariantCulture);

    private void ShowLogs(InfoBarSeverity severity, string title, string message)
    {
        LogsBar.Severity = severity;
        LogsBar.Title = title;
        LogsBar.Message = message;
        LogsBar.IsOpen = true;
    }

    public async Task Refresh()
    {
        var status = await Service.Call<ServiceStatus>("status");
        _serviceVersion = status.Version;
        var allowed = status.Permissions;
        var recording = status.Capturing
            ? Strings.F("settings.about.serviceRecording", "Recording since {0}.", Fmt.DateTime(status.TrackingSince))
            : allowed is { Usage: false }
                ? Strings.F("settings.about.serviceNotRecording", "Not recording: {0}.", PermissionText.OffTitle(Feature.Usage))
                : Strings.F("settings.about.serviceNotRecording", "Not recording: {0}.", status.CaptureError ?? Strings.T("main.status.starting", "starting"));
        var history = allowed is { History: false } && status.HistoryImport == "pending"
            ? PermissionText.OffTitle(Feature.History) : Strings.HistoryStatus(status.HistoryImport);
        ServiceText.Text = Strings.F("settings.about.serviceSummary", "{0}\nWindows history: {1}.\nData is kept in C:\\ProgramData\\Glass-Rea.", recording, history);
        // A service older than 1.2.8 asks nothing and can't delete history.
        PermissionsCard.Visibility = allowed is null ? Visibility.Collapsed : Visibility.Visible;
        ShowNetworks();
        if (_loaded) return; // load once per visit so typing is never overwritten

        var s = await Service.Call<Dictionary<string, string>>("settings");
        _loading = true;
        DailyBox.Text = ToGb(s.GetValueOrDefault(SettingKeys.DailyLimit));
        MonthlyBox.Text = ToGb(s.GetValueOrDefault(SettingKeys.MonthlyLimit));
        NewAppBox.IsOn = s.GetValueOrDefault(SettingKeys.AlertNewApp) == "true";
        NewDeviceBox.IsOn = s.GetValueOrDefault(SettingKeys.AlertNewDevice) == "true";
        PresenceBox.IsOn = s.GetValueOrDefault(SettingKeys.AlertDevicePresence) == "true";
        TunnelBox.Text = s.GetValueOrDefault(SettingKeys.TunnelProcesses, "");
        PriorityPick.SelectedIndex = Math.Max(0, Array.IndexOf(PriorityValues, s.GetValueOrDefault(SettingKeys.Priority)));
        var day = Cycle.ParseMonthDay(s.GetValueOrDefault(SettingKeys.MonthStartDay));
        MonthDayPick.SelectedIndex = day - 1;
        WeekPick.SelectedIndex = Math.Max(0, Array.IndexOf(Cycle.WeekStarts, Cycle.ParseWeekStart(s.GetValueOrDefault(SettingKeys.WeekStart))));
        MonthlyResetText.Text = FormatMonthlyReset(day);
        _loading = false;
        _loaded = true;
    }

    // ---------- networks ----------

    private string _networksShown = "";

    /// <summary>Each network use was counted on, by the name you gave it or Windows' name; rebuilt only when that changed.</summary>
    private void ShowNetworks()
    {
        var known = Networks.Known.Where(n => n.Id != NetworkLabel.Unknown).ToList();
        var rows = known.Select(n => (Network: n, Note: NetworkNote(n))).ToList();
        var shape = string.Join("\n", rows.Select(r => $"{r.Network.Id}\t{NetworkLabel.For(r.Network)}\t{r.Note}"));
        if (shape == _networksShown) return;
        _networksShown = shape;
        NetworkRows.Children.Clear();
        foreach (var (network, note) in rows) NetworkRows.Children.Add(NetworkRow(network, note));
        NoNetworks.Visibility = known.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string NetworkNote(NetworkInfo n)
    {
        var notes = new List<string>();
        if (NetworkKinds.Display(n.Kind) is { } kind) notes.Add(kind);
        notes.Add(n.Current
            ? Strings.T("settings.data.netConnectedNow", "connected now")
            : Strings.F("settings.data.netLastUsed", "last used {0}", Fmt.Ago(n.LastSeen)));
        if (!string.IsNullOrWhiteSpace(n.CustomName) && n.Name.Length > 0)
            notes.Add(Strings.F("settings.data.netWindowsName", "Windows calls it {0}", n.Name));
        var text = string.Join(Strings.IsChinese ? " · " : ", ", notes);
        return Strings.IsEnglish ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    private Border NetworkRow(NetworkInfo n, string note)
    {
        var name = NetworkLabel.For(n);
        var rename = new Button
        {
            Width = 30, Height = 30, Padding = new Thickness(0), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Content = new FontIcon { Glyph = "\uE70F", FontSize = 13, Foreground = (Brush)Application.Current.Resources["TextSecondaryBrush"] },
        };
        AutomationProperties.SetName(rename, Strings.F("settings.data.netRenameAuto", "Rename {0}", name));
        ToolTipService.SetToolTip(rename, Strings.T("common.rename", "Rename"));
        rename.Click += (_, _) => RenameFlyout.Show(rename, n.CustomName ?? "", n.Name, Strings.T("settings.data.netUseWindowsName", "Use Windows' name"), NetworkLabel.MaxNameLength,
            text => Service.Do("network.rename", settings: new() { ["name"] = text }, network: n.Id),
            async () => { Networks.Use(await Service.Call<List<NetworkInfo>>("networks")); ShowNetworks(); });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = note, Style = (Style)Application.Current.Resources["Caption"] });
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(rename, 1);
        grid.Children.Add(words);
        grid.Children.Add(rename);
        return new Border { Style = (Style)Application.Current.Resources["Row"], Child = grid };
    }

    private async void OnCycle(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !_loaded || MonthDayPick.SelectedIndex < 0 || WeekPick.SelectedIndex < 0) return;
        var day = MonthDayPick.SelectedIndex + 1;
        var values = new Dictionary<string, string>
        {
            [SettingKeys.MonthStartDay] = day.ToString(CultureInfo.InvariantCulture),
            [SettingKeys.WeekStart] = Cycle.WeekStartKey(Cycle.WeekStarts[WeekPick.SelectedIndex]),
        };
        var error = await Save(values);
        if (error is null) Periods.Use(values);
        MonthlyResetText.Text = FormatMonthlyReset(day);
        var (from, to, _) = Periods.Range(Periods.Kind.Month, DateTime.Today);
        CycleNote.Text = error ?? Strings.F("settings.data.cycleSaved", "Saved. This month now runs {0} to {1}. A reset day of 29 to 31 falls on the last day of shorter months.",
            Fmt.Date(from), Fmt.Date(to - 86400));
    }

    private static string ToGb(string? bytes) => long.TryParse(bytes, out var b) && b > 0 ? Fmt.Number(b / Gb) : "";

    private static string? FromGb(string text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return "0";
        if (!Fmt.TryParseNumber(text, out var gb) || gb < 0) { error = Strings.F("settings.data.invalidGb", "\"{0}\" isn't a number of GB. Use digits, like 50 or 2.5.", text.Trim()); return null; }
        return ((long)Math.Round(gb * Gb)).ToString(CultureInfo.InvariantCulture);
    }

    private async void OnLimits(object sender, RoutedEventArgs e)
    {
        if (_loading || !_loaded) return;
        var daily = FromGb(DailyBox.Text, out var e1);
        var monthly = FromGb(MonthlyBox.Text, out var e2);
        if ((e1 ?? e2) is { } err) { LimitsNote.Text = err; return; }
        // Show what was understood, in Latin digits, whatever keyboard it was typed on.
        DailyBox.Text = ToGb(daily);
        MonthlyBox.Text = ToGb(monthly);
        LimitsNote.Text = await Save(new() { [SettingKeys.DailyLimit] = daily!, [SettingKeys.MonthlyLimit] = monthly! })
            ?? Strings.T("settings.data.limitsSaved", "Saved. Counted as your internet provider counts it, a VPN's overhead included, on every network together; leave empty for no limit.");
    }

    private async void OnAlerts(object sender, RoutedEventArgs e)
    {
        if (_loading || !_loaded) return;
        await Save(new()
        {
            [SettingKeys.AlertNewApp] = NewAppBox.IsOn ? "true" : "false",
            [SettingKeys.AlertNewDevice] = NewDeviceBox.IsOn ? "true" : "false",
            [SettingKeys.AlertDevicePresence] = PresenceBox.IsOn ? "true" : "false",
        });
    }

    private async void OnTunnels(object sender, RoutedEventArgs e)
    {
        if (_loading || !_loaded) return;
        var list = string.Join(",", TunnelBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        TunnelBox.Text = list.Replace(",", ", ");
        TunnelNote.Text = await Save(new() { [SettingKeys.TunnelProcesses] = list }) ?? Strings.T("common.saved", "Saved.");
    }

    /// <summary>Saves to the service. Returns an error message, or null when it worked.</summary>
    private static async Task<string?> Save(Dictionary<string, string> values)
    {
        try { await Service.Do("settings.set", settings: values); return null; }
        catch (Exception ex) { return Strings.F("common.saveFailed", "Couldn't save: {0}", ex.Message); }
    }
}
