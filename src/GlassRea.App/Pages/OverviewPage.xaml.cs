using System.Globalization;
using GlassRea.App.Controls;
using GlassRea.App.Support;
using GlassRea.Core.Localization;
using GlassRea.Core.Look;
using GlassRea.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlassRea.App.Pages;

/// <summary>Answers "where did my data go" first: one sentence, the chart, the top apps, then now / month / alerts.</summary>
public sealed partial class OverviewPage : UserControl, IPage
{
    private readonly LiveList<AppItem, AppRow> _topApps = new(r => r.Id);
    private readonly PeriodPicker _period = new(Periods.Kind.Day);
    private string _shownKey = "";
    private bool _counted;

    public OverviewPage()
    {
        InitializeComponent();
        SeeAllLink.Content = Strings.T("overview.seeAll", "See all");
        NoApps.Text = Strings.T("overview.noApps", "No app has used the internet in this period.");
        NowTitle.Text = Strings.T("overview.now.title", "Right now");
        MonthTitle.Text = Strings.T("overview.month.title", "This month");
        AlertsTitle.Text = Strings.T("overview.alerts.title", "Alerts");
        NoAlerts.Text = Strings.T("overview.alerts.empty", "Nothing new. You'll hear about new apps, new devices and limits here.");
        PickerHost.Content = _period;
        _period.Changed += () => _ = Refresh();
        Networks.Changed += () => { if (IsLoaded) _ = Refresh(); };
    }

    public TimeSpan RefreshEvery => TimeSpan.FromSeconds(10);

    public async Task Refresh()
    {
        var from = _period.From;
        var to = Math.Min(_period.To, DateTimeOffset.Now.ToUnixTimeSeconds() + 1);
        var network = Networks.Selected;
        var r = await Service.Call<UsageReport>("usage", from, to, network: network);
        var total = r.NetIn + r.NetOut;
        var when = Phrase();
        var onNet = Networks.On;
        PeriodText.Text = _period.Label;

        var appRows = await AppRow.From(r);
        var top = AppFaces.Merge(r.Apps).Select(m => m.App).Where(a => !a.IsTunnel).MaxBy(a => a.NetIn + a.NetOut);
        if (total == 0)
        {
            HeadA.Text = Strings.IsEnglish
                ? $"Nothing has used the internet {when}{onNet} yet."
                : Strings.F("overview.emptyHead", "Nothing has used the internet {0}{1} yet.", when, onNet);
            HeadTotal.Text = HeadB.Text = "";
        }
        else
        {
            if (Strings.IsEnglish)
            {
                HeadA.Text = "You used ";
                HeadB.Text = $" {when}{onNet}." + (top is null ? "" : $" {AppFaces.For(top).Name} took {Fmt.Percent((double)(top.NetIn + top.NetOut) / total)} of it.");
            }
            else
            {
                HeadA.Text = Strings.F("overview.usedHeadA", "You used ", when, onNet);
                HeadB.Text = top is null
                    ? Strings.T("overview.usedHeadB.plain", ".")
                    : Strings.F("overview.usedHeadB.top", ", {0} took {1} of it.", AppFaces.For(top).Name, Fmt.Percent((double)(top.NetIn + top.NetOut) / total));
            }
            if (!_counted) { _counted = true; Motion.CountUp(DispatcherQueue, total, Fmt.Bytes, s => HeadTotal.Text = s); }
            else HeadTotal.Text = Fmt.Bytes(total);
        }

        var key = $"{_period.Kind}:{from}:{network}";
        Chart.SetBars(Bars.For(r, _period.Kind, _period.From, _period.To), animate: key != _shownKey);
        _shownKey = key;
        DownText.Text = Strings.F("overview.down", "Download {0}", Fmt.Bytes(r.NetIn));
        UpText.Text = Strings.F("overview.up", "Upload {0}", Fmt.Bytes(r.NetOut));
        var tunnel = r.Apps.FirstOrDefault(a => a.IsTunnel && a.NetIn + a.NetOut > 0);
        TunnelText.Text = TunnelLine(r, tunnel);
        if (r.ImportedBefore > from)
        {
            HistoryNote.Text = Strings.F("overview.historyNote", "Before {0} the figures come from the usage history Windows keeps, which records whole hours and counts local network traffic as internet.", Fmt.DateTime(r.ImportedBefore));
            HistoryNote.Visibility = Visibility.Visible;
        }
        else HistoryNote.Visibility = Visibility.Collapsed;

        TopTitle.Text = !IsCurrent()
            ? Strings.T("overview.top.other", "Top apps")
            : _period.Kind switch
            {
                Periods.Kind.Day => Strings.T("overview.top.today", "Top apps today"),
                Periods.Kind.Week => Strings.T("overview.top.week", "Top apps this week"),
                _ => Strings.T("overview.top.month", "Top apps this month"),
            };
        var rows = appRows.Take(7).ToList();
        TopApps.ItemsSource ??= _topApps;
        _topApps.Sync(rows);
        NoApps.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ShowNow();
        await ShowMonth(r, network);
        await ShowAlerts();
    }

    private bool IsCurrent() => _period.From <= DateTimeOffset.Now.ToUnixTimeSeconds() && DateTimeOffset.Now.ToUnixTimeSeconds() < _period.To;

    private string Phrase()
    {
        var inv = CultureInfo.InvariantCulture;
        var start = DateTimeOffset.FromUnixTimeSeconds(_period.From).ToLocalTime();
        if (IsCurrent()) return _period.Kind switch
        {
            Periods.Kind.Day => Strings.T("overview.phrase.today", "today"),
            Periods.Kind.Week => Strings.T("overview.phrase.thisWeek", "this week"),
            _ => Strings.T("overview.phrase.thisMonth", "this month"),
        };
        if (Strings.IsEnglish)
        {
            return _period.Kind switch
            {
                Periods.Kind.Day => "on " + start.ToString("dddd d MMM", inv),
                Periods.Kind.Week => "in the week of " + start.ToString("d MMM", inv),
                _ => "in " + start.ToString("MMMM yyyy", inv),
            };
        }
        return _period.Kind switch
        {
            Periods.Kind.Day => Strings.F("overview.phrase.onDay", "{0}/{1}", start.Month, start.Day),
            Periods.Kind.Week => Strings.F("overview.phrase.inWeek", "week of {0}/{1}", start.Month, start.Day),
            _ => Strings.F("overview.phrase.inMonth", "{0}/{1}", start.Year, start.Month),
        };
    }

    private void ShowNow()
    {
        var live = MainWindow.Live;
        var busy = live?.Top.Where(a => a.InPerSec + a.OutPerSec > 0).ToList() ?? [];
        if (busy.Count == 0)
        {
            NowText.Text = Strings.T("overview.now.idle", "Nothing is using the internet right now.");
            NowMore.Text = "";
            return;
        }
        var first = busy[0];
        NowText.Text = first.InPerSec >= first.OutPerSec
            ? Strings.F("overview.now.down", "{0} is downloading at {1}.", first.Name, Fmt.Rate(first.InPerSec))
            : Strings.F("overview.now.up", "{0} is uploading at {1}.", first.Name, Fmt.Rate(first.OutPerSec));
        var sep = Strings.IsChinese ? "、" : ", ";
        NowMore.Text = busy.Count > 1 ? Strings.F("overview.now.also", "Also active: {0}", string.Join(sep, busy.Skip(1).Take(3).Select(a => a.Name))) : "";
    }

    /// <summary>
    /// With a VPN on, what crossed the connection (what the internet provider counts, and what limits use) is more than
    /// what the apps moved: the VPN's headers and encryption ride along.
    /// </summary>
    private static string TunnelLine(UsageReport r, AppUsage? tunnel)
    {
        if (tunnel is null) return "";
        var connection = r.ConnectionIn + r.ConnectionOut;
        var extra = connection - (r.NetIn + r.NetOut);
        return extra > 0
            ? Strings.F("overview.tunnel.overhead", "Your connection carried {0}, {1} of it {2}'s overhead", Fmt.Bytes(connection), Fmt.Bytes(extra), tunnel.Name)
            : Strings.F("overview.tunnel.plain", "{0} tunnel {1}, not counted twice", tunnel.Name, Fmt.Bytes(r.TunnelIn + r.TunnelOut));
    }

    /// <summary>This month on every network, whichever one the page shows: that's what the monthly limit counts.</summary>
    private async Task ShowMonth(UsageReport current, long? network)
    {
        var (from, to, _) = Periods.Range(Periods.Kind.Month, DateTime.Today);
        var month = network is null && _period.Kind == Periods.Kind.Month && _period.From == from
            ? current
            : await Service.Call<UsageReport>("usage", from, DateTimeOffset.Now.ToUnixTimeSeconds() + 1);
        var used = month.NetIn + month.NetOut;
        MonthText.Text = Fmt.Bytes(used);
        var settings = await Service.Call<Dictionary<string, string>>("settings");
        long.TryParse(settings.GetValueOrDefault(SettingKeys.MonthlyLimit), out var limit);
        var daysLeft = (int)Math.Ceiling((DateTimeOffset.FromUnixTimeSeconds(to) - DateTimeOffset.Now).TotalDays);
        if (limit > 0)
        {
            LimitText.Text = Strings.F("overview.month.limit", "limit {0}", Fmt.Bytes(limit));
            MonthBar.Visibility = Visibility.Visible;
            MonthBar.Value = Math.Min(1, (double)used / limit);
            LeftText.Text = used < limit
                ? (Strings.IsEnglish
                    ? $"{Fmt.Bytes(limit - used)} left, {daysLeft} day{(daysLeft == 1 ? "" : "s")} to go"
                    : Strings.F("overview.month.left", "{0} left, {1} days to go", Fmt.Bytes(limit - used), daysLeft))
                : Strings.F("overview.month.over", "Over by {0}", Fmt.Bytes(used - limit));
            MonthNote.Text = network is null
                ? Strings.T("overview.month.noteLimit", "You'll be told at 80% and 100%.")
                : Strings.T("overview.month.noteLimitFiltered", "All networks together, as the limit counts. You'll be told at 80% and 100%.");
        }
        else
        {
            LimitText.Text = "";
            LeftText.Text = Strings.IsEnglish
                ? $"{daysLeft} day{(daysLeft == 1 ? "" : "s")} to go"
                : Strings.F("overview.month.daysLeft", "{0} days to go", daysLeft);
            MonthBar.Visibility = Visibility.Collapsed;
            MonthNote.Text = network is null
                ? Strings.T("overview.month.noteNoLimit", "No monthly limit. Set one in Settings to get a warning before you run out.")
                : Strings.T("overview.month.noteNoLimitFiltered", "All networks together. No monthly limit. Set one in Settings to get a warning before you run out.");
        }
    }

    private async Task ShowAlerts()
    {
        var alerts = await Service.Call<List<AlertInfo>>("alerts", afterId: 0);
        AlertList.Children.Clear();
        foreach (var a in alerts.OrderByDescending(a => a.Time).Take(2))
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new FontIcon { Glyph = AlertsPage.Glyph(a.Kind), FontSize = 14, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentBrush"], VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = AlertsPage.Title(a), TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = Fmt.Ago(a.Time), Style = (Style)Application.Current.Resources["Caption"] });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            AlertList.Children.Add(row);
        }
        NoAlerts.Visibility = alerts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSeeAll(object sender, RoutedEventArgs e) => MainWindow.Instance?.Navigate("apps");
}
