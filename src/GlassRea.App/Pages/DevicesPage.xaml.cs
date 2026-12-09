using GlassRea.App.Controls;
using GlassRea.App.Support;
using GlassRea.Core.Localization;
using GlassRea.Core.Look;
using GlassRea.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlassRea.App.Pages;

/// <param name="Custom">The name you gave it, or "".</param>
/// <param name="Own">What it would be called without your name.</param>
/// <param name="ForgetShown">This PC and the router are always there, so they can't be taken off the list.</param>
public sealed record DeviceRow(string Name, string Note, string Glyph, string Os, Visibility OsShown, string Ip, string Mac, string First, string Last, double Fade,
    string Custom, string Own, Visibility ForgetShown)
{
    public string RenameTip => Strings.T("common.rename", "Rename");
    public string RenameAuto => Strings.T("devices.renameAuto", "Rename this device");
    public string ForgetTip => Strings.T("devices.forget", "Forget");
    public string ForgetAuto => Strings.T("devices.forgetAuto", "Forget this device");
}

/// <summary>Everything seen on the Wi-Fi: the router, this PC, phones, TVs. A new one raises an alert.</summary>
public sealed partial class DevicesPage : UserControl, IPage
{
    private readonly LiveList<DeviceItem, DeviceRow> _rows = new(d => (d.Mac, d.Ip));

    public DevicesPage()
    {
        InitializeComponent();
        PageHeading.Text = Strings.T("devices.title", "Devices on your network");
        ScanText.Text = Strings.T("devices.scanNow", "Scan now");
        PublicHintTitle.Text = Strings.T("devices.public.title", "Windows treats this network as public");
        PublicHintBody.Text = Strings.T("devices.public.body", "On a public network Glass-Rea doesn't listen for devices announcing their names, so fewer of them are named. If this is your home or work network, set it to Private in Windows settings.");
        OpenNetworkSettingsButton.Content = Strings.T("devices.public.open", "Open network settings");
        List.ItemsSource = _rows;
    }

    public TimeSpan RefreshEvery => TimeSpan.FromSeconds(20);

    public async Task Refresh()
    {
        var status = await Service.Call<ServiceStatus>("status");
        var devices = await Service.Call<List<DeviceInfo>>("devices");
        var recent = status.LastDeviceScan - 600;
        var online = devices.Count(d => d.LastSeen >= recent);
        Summary.Text = status.LastDeviceScan == 0
            ? Strings.T("devices.summaryInitial", "The first scan runs shortly after the service starts.")
            : Strings.IsEnglish
                ? $"{online} device{(online == 1 ? "" : "s")} online at the last scan, {Fmt.Ago(status.LastDeviceScan)}. Scans run every 5 minutes."
                : Strings.F("devices.summary", "{0} devices online at the last scan, {1}. Scans run every 5 minutes.", online, Fmt.Ago(status.LastDeviceScan));
        PublicHint.Visibility = status.NetworkPublic ? Visibility.Visible : Visibility.Collapsed;
        if (!ScanRing.IsActive) ScanButton.IsEnabled = CanScan; // the service refuses a scan while discovery is off
        var sep = Strings.IsChinese ? " · " : ", ";
        var rows = devices
            .OrderByDescending(d => d.IsGateway).ThenByDescending(d => d.IsThisPc).ThenByDescending(d => d.LastSeen >= recent)
            .ThenBy(DeviceLabel.For, StringComparer.CurrentCultureIgnoreCase)
            .Select(d =>
            {
                var name = DeviceLabel.For(d);
                var notes = new List<string>();
                if (d.IsThisPc) notes.Add(Strings.T("devices.thisPc", "This PC"));
                else if (DeviceLabel.What(d) is { } what && !what.Equals(name, StringComparison.CurrentCultureIgnoreCase)) notes.Add(what);
                if (d.Randomized) notes.Add(Strings.T("devices.privateAddress", "Private address"));
                notes.Add(d.LastSeen < recent ? Strings.T("devices.offline", "Offline") : Strings.T("devices.online", "Online"));
                var os = DeviceOs.Display(d.Os) ?? "";
                return new DeviceRow(name, string.Join(sep, notes), Glyph(d), os, os.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
                    d.Ip, d.Mac, Strings.F("devices.firstSeen", "First seen {0}", Fmt.Date(d.FirstSeen)), Strings.F("devices.lastSeen", "Last seen {0}", Fmt.Ago(d.LastSeen)), d.LastSeen < recent ? 0.55 : 1,
                    d.CustomName ?? "", DeviceLabel.For(d with { CustomName = null }),
                    d.IsThisPc || d.IsGateway ? Visibility.Collapsed : Visibility.Visible);
            }).ToList();
        _rows.Sync(rows);
    }

    /// <summary>Segoe Fluent Icons for each kind of device.</summary>
    private static string Glyph(DeviceInfo d) => (d.IsGateway ? DeviceKinds.Router : d.IsThisPc ? DeviceKinds.Computer : d.Kind) switch
    {
        DeviceKinds.Router => "\uE968",
        DeviceKinds.Computer => "\uE7F8",
        DeviceKinds.Phone => "\uE8EA",
        DeviceKinds.Tablet => "\uE70A",
        DeviceKinds.Tv => "\uE7F4",
        DeviceKinds.Speaker => "\uE7F5",
        DeviceKinds.Printer => "\uE749",
        DeviceKinds.Console => "\uE7FC",
        DeviceKinds.Camera => "\uE722",
        DeviceKinds.Watch => "\uE916",
        DeviceKinds.SmartHome => "\uE80F",
        DeviceKinds.Storage => "\uEDA2",
        DeviceKinds.Network => "\uE701",
        _ => "\uE772",
    };

    private async void OnOpenNetworkSettings(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:network-wifi"));

    /// <summary>Your own name for a device, kept by the service; blank goes back to the name it gives itself.</summary>
    private void OnRename(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DeviceItem { Row: var row } } button) return;
        RenameFlyout.Show(button, row.Custom, row.Own, Strings.T("devices.useOwnName", "Use its own name"), DeviceLabel.MaxNameLength,
            name => Service.Do("device.rename", settings: new() { ["mac"] = row.Mac, ["name"] = name }), Refresh);
    }

    /// <summary>Takes a device off the list, after asking. It comes back by itself if it's still on the network.</summary>
    private void OnForget(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DeviceItem { Row: var row } } button) return;
        var error = new TextBlock { Style = (Style)Application.Current.Resources["Caption"], TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var forget = new Button { Content = Strings.T("devices.forget", "Forget"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 12, Width = 260,
                Children =
                {
                    new TextBlock { Text = Strings.F("devices.forgetTitle", "Forget {0}?", row.Name), Style = (Style)Application.Current.Resources["CardTitle"], TextWrapping = TextWrapping.Wrap },
                    new TextBlock
                    {
                        Text = row.Custom.Length > 0
                            ? Strings.T("devices.forgetBodyCustom", "It comes back by itself the next time a scan finds it on your network, under its own name rather than the one you gave it.")
                            : Strings.T("devices.forgetBody", "It comes back by itself the next time a scan finds it on your network."),
                        Style = (Style)Application.Current.Resources["Caption"], TextWrapping = TextWrapping.Wrap,
                    },
                    error, forget,
                },
            },
        };
        forget.Click += async (_, _) =>
        {
            forget.IsEnabled = false;
            try
            {
                await Service.Do("device.forget", settings: new() { ["mac"] = row.Mac });
                flyout.Hide();
                await Refresh();
            }
            catch (Exception ex) when (Service.IsOffline(ex) || ex is ServiceException)
            {
                error.Text = ex is ServiceException ? ex.Message : Strings.T("common.serviceNotAnswering", "The Glass-Rea service isn't answering. Try again in a moment.");
                error.Visibility = Visibility.Visible;
                forget.IsEnabled = true;
            }
        };
        flyout.ShowAt(button);
    }

    private static bool CanScan => !PermissionState.IsOff(Feature.Devices);

    /// <summary>Scans now and shows the list as soon as the scan has finished (it takes a few seconds).</summary>
    private async void OnScan(object sender, RoutedEventArgs e)
    {
        ScanButton.IsEnabled = false;
        ScanRing.IsActive = true;
        ScanRing.Visibility = Visibility.Visible;
        ScanText.Text = Strings.T("devices.scanning", "Scanning");
        try
        {
            var before = (await Service.Call<ServiceStatus>("status")).LastDeviceScan;
            await Service.Do("scan");
            // A scan pings the whole network and asks each device what it is; on a big network it can take a minute.
            for (var waited = 0; waited < 90; waited += 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                if ((await Service.Call<ServiceStatus>("status")).LastDeviceScan != before) break;
            }
            await Refresh();
        }
        catch (Exception ex) when (Service.IsOffline(ex) || ex is ServiceException) { /* the window shows service problems */ }
        finally
        {
            ScanButton.IsEnabled = CanScan;
            ScanRing.IsActive = false;
            ScanRing.Visibility = Visibility.Collapsed;
            ScanText.Text = Strings.T("devices.scanNow", "Scan now");
        }
    }
}
