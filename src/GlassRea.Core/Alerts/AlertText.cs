using GlassRea.Core.Localization;

namespace GlassRea.Core.Alerts;

/// <summary>
/// The words of every alert. The title says what happened in a few words; the body says it plainly and, where it
/// helps, what you can do. The same text shows as the Windows notification and on the Alerts page.
/// </summary>
public static class AlertText
{
    public static (string Title, string Body) NewApp(string? name, string? path)
    {
        var title = string.IsNullOrWhiteSpace(name)
            ? Strings.T("alert.newApp.titleUnnamed", "An unnamed program went online")
            : Strings.F("alert.newApp.title", "{0} went online", name.Trim());
        var body = Strings.T("alert.newApp.body", "This is the first time it has connected to the internet. If you don't recognise it, you can block it on the Firewall page.");
        return (title, string.IsNullOrWhiteSpace(path) ? body : $"{body}\n{path}");
    }

    public static (string Title, string Body) NewDevice(string? name, string ip, string mac) => (
        string.IsNullOrWhiteSpace(name)
            ? Strings.T("alert.newDevice.titleUnnamed", "A new device joined your network")
            : Strings.F("alert.newDevice.title", "{0} joined your network", name.Trim()),
        Strings.F("alert.newDevice.body", "Seen for the first time at {0}, hardware address {1}. If it isn't yours, someone else may be using your network.", ip, mac));

    /// <summary>
    /// A device that came back on a new private address under the name of one of yours, and was taken for it. Anyone
    /// can name a device that way, so it's reported like a new device rather than merged in silence.
    /// </summary>
    public static (string Title, string Body) DeviceNewAddress(string name, string ip, string mac) => (
        Strings.F("alert.newAddr.title", "{0} is on a new private address", name.Trim()),
        Strings.F("alert.newAddr.body", "Now at {0}, hardware address {1}. Phones change their private address now and then, so it's shown as the same device. If it isn't yours, Forget it on the Devices page; someone else may be using your network.", ip, mac));

    public static (string Title, string Body) DeviceLeft(string name, string ip, long goneSeconds) => (
        Strings.F("alert.deviceLeft.title", "{0} left your network", name.Trim()),
        Strings.F("alert.deviceLeft.body", "Not seen for {0}. It was at {1}. You'll be told when it comes back.", Span(goneSeconds), ip));

    public static (string Title, string Body) DeviceBack(string name, string ip, long awaySeconds) => (
        Strings.F("alert.deviceBack.title", "{0} is back on your network", name.Trim()),
        Strings.F("alert.deviceBack.body", "Away for {0}, now at {1}.", Span(awaySeconds), ip));

    /// <summary>A length of time in words, to the minute under a day and to the hour above: "1 hour 5 minutes", "2 days 3 hours".</summary>
    public static string Span(long seconds)
    {
        var minutes = Math.Max(1, seconds / 60);
        if (Strings.IsEnglish)
        {
            static string Unit(long n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";
            if (minutes < 60) return Unit(minutes, "minute");
            var h = minutes / 60;
            if (h < 24) return minutes % 60 == 0 ? Unit(h, "hour") : $"{Unit(h, "hour")} {Unit(minutes % 60, "minute")}";
            return h % 24 == 0 ? Unit(h / 24, "day") : $"{Unit(h / 24, "day")} {Unit(h % 24, "hour")}";
        }
        if (minutes < 60) return Strings.F("alert.span.min", "{0} minutes", minutes);
        var hours = minutes / 60;
        if (hours < 24) return minutes % 60 == 0
            ? Strings.F("alert.span.hour", "{0} hours", hours)
            : Strings.F("alert.span.hourMin", "{0} hours {1} minutes", hours, minutes % 60);
        return hours % 24 == 0
            ? Strings.F("alert.span.day", "{0} days", hours / 24)
            : Strings.F("alert.span.dayHour", "{0} days {1} hours", hours / 24, hours % 24);
    }

    /// <param name="period">"Daily" or "Monthly".</param>
    /// <param name="monthDay">The day of the month the monthly count starts again (Settings > Data).</param>
    public static (string Title, string Body) Limit(string period, int percent, long used, long limit, int monthDay = 1)
    {
        var monthly = period.Equals("Monthly", StringComparison.OrdinalIgnoreCase);
        var restart = !monthly ? Strings.T("alert.limit.resetDaily", "The count starts again at midnight.")
            : monthDay > 28 ? Strings.F("alert.limit.resetMonthlyShort", $"The count starts again on the {Usage.Cycle.Ordinal(monthDay)}, or the last day of a shorter month.", monthDay)
            : Strings.F("alert.limit.resetMonthly", $"The count starts again on the {Usage.Cycle.Ordinal(monthDay)}.", monthDay);
        var amount = monthly
            ? Strings.F("alert.limit.amountMonthly", "{0} of {1} used this month.", Bytes.Format(used), Bytes.Format(limit))
            : Strings.F("alert.limit.amountDaily", "{0} of {1} used today.", Bytes.Format(used), Bytes.Format(limit));
        var noCut = Strings.T("alert.limit.noCut", "Glass-Rea doesn't cut your connection.");
        if (percent >= 100)
        {
            var hitTitle = monthly
                ? Strings.T("alert.limit.titleHitMonthly", "Monthly limit reached")
                : Strings.T("alert.limit.titleHitDaily", "Daily limit reached");
            return (hitTitle, Strings.IsChinese ? $"{amount}{noCut}{restart}" : $"{amount} {noCut} {restart}");
        }
        var warnTitle = monthly
            ? Strings.F("alert.limit.titleWarnMonthly", "{0}% of your monthly limit used", percent)
            : Strings.F("alert.limit.titleWarnDaily", "{0}% of your daily limit used", percent);
        return (warnTitle, Strings.IsChinese ? $"{amount}{restart}" : $"{amount} {restart}");
    }
}
