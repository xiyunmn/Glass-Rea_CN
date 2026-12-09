using GlassRea.Core.Localization;
using GlassRea.Core.Protocol;

namespace GlassRea.Core.Alerts;

/// <summary>
/// The words of the permission screen, the Permissions card in Settings and the bar a page shows while its feature is
/// off. Each says what the feature does and why it needs the service's system rights.
/// </summary>
public static class PermissionText
{
    public static string Title(Feature f) => f switch
    {
        Feature.Usage => Strings.T("perm.usage.title", "Usage per app"),
        Feature.Blocking => Strings.T("perm.blocking.title", "Blocking apps"),
        Feature.History => Strings.T("perm.history.title", "Past usage from Windows"),
        Feature.Devices => Strings.T("perm.devices.title", "Device discovery"),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    public static string Why(Feature f) => f switch
    {
        Feature.Usage => Strings.T("perm.usage.why", "Counts each app's internet use from Windows' network events. Only Windows itself can read those, so the service runs as SYSTEM."),
        Feature.Blocking => Strings.T("perm.blocking.why", "Lets Block internet stop an app in Windows' firewall. Only an administrator or SYSTEM can add firewall filters."),
        Feature.History => Strings.T("perm.history.why", "Reads once what Windows recorded before Glass-Rea was installed. Windows keeps that file where only SYSTEM can open it."),
        Feature.Devices => Strings.T("perm.devices.why", "Finds the phones, TVs and computers on your network and listens for their names. This adds a firewall rule for your private networks only."),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    public static string OffTitle(Feature f) => Strings.F("perm.offTitle", "{0} is off", Title(f));

    public static string OffBody(Feature f) => f switch
    {
        Feature.Usage => Strings.T("perm.usage.offBody", "Nothing is being counted. Turn it on to see what each app uses."),
        Feature.Blocking => Strings.T("perm.blocking.offBody", "Apps can't be blocked. Turn it on to use Block internet."),
        Feature.History => Strings.T("perm.history.offBody", "Windows' past usage isn't read."),
        Feature.Devices => Strings.T("perm.devices.offBody", "Your network isn't scanned. Turn it on to see its devices."),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };
}
