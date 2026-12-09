using GlassRea.App.Support;
using GlassRea.Core.Localization;
using GlassRea.Core.Look;
using GlassRea.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlassRea.App.Pages;

public sealed record AlertRow(long Id, string Title, string Body, string When, string Glyph);

public sealed partial class AlertsPage : UserControl, IPage
{
    private readonly LiveList<AlertItem, AlertRow> _rows = new(a => a.Id);

    public AlertsPage()
    {
        InitializeComponent();
        PageHeading.Text = Strings.T("alerts.title", "Alerts");
        PageDesc.Text = Strings.T("alerts.desc", "Glass-Rea stays quiet unless something is worth knowing: an app going online for the first time, a new device on your Wi-Fi, or a data limit getting close.");
        InListLabel.Text = Strings.T("alerts.inList", "in the list");
        ChooseAlertsLink.Content = Strings.T("alerts.chooseLink", "Choose which alerts you get");
        EmptyTitle.Text = Strings.T("alerts.emptyTitle", "No alerts yet");
        EmptyBody.Text = Strings.T("alerts.emptyBody", "New apps, new devices and data limits will show up here.");
        List.ItemsSource = _rows;
    }

    public TimeSpan RefreshEvery => TimeSpan.FromSeconds(10);

    public static string Glyph(string kind) => kind switch
    {
        "limit" => "",       // gauge
        "new_device" => "",  // wifi
        "new_app" => "",     // apps
        "device_left" => "\uE711",  // cross
        "device_back" => "\uE73E",  // check mark
        _ => "",             // bell
    };

    /// <summary>The alert's title, finished off when the program it names had no name.</summary>
    public static string Title(AlertInfo a) =>
        a.Title.TrimEnd().EndsWith(':') ? a.Title.TrimEnd().TrimEnd(':') + Strings.T("alerts.unnamedSuffix", ": a program Windows didn't name") : a.Title;

    public async Task Refresh()
    {
        var alerts = await Service.Call<List<AlertInfo>>("alerts", afterId: 0);
        var rows = alerts.OrderByDescending(a => a.Time).Select(a => new AlertRow(a.Id, Title(a), a.Body, Fmt.DateTime(a.Time), Glyph(a.Kind))).ToList();
        _rows.Sync(rows);
        CountText.Text = rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSettings(object sender, RoutedEventArgs e) => MainWindow.Instance?.Navigate("settings");
}
