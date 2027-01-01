using VeyraUI.Core.Model;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Recognition;

namespace VeyraUI.Presentation.ViewModels;

public sealed record NamedOption<T>(string Name, T Value) { public override string ToString() => Name; }
public sealed record CountRow(string Name, int Count);

/// <summary>Turns the planner's short English reasons into the current UI language.</summary>
public static class ReasonLocalizer
{
    public static string Localize(string reason)
    {
        static string After(string r, string prefix) => r[prefix.Length..].Trim();
        if (reason.StartsWith("platform:")) return AppServices.F("ReasonPlatform", After(reason, "platform:"));
        if (reason.StartsWith("publisher:")) return AppServices.F("ReasonPublisher", After(reason, "publisher:"));
        if (reason.StartsWith("category:")) return AppServices.F("ReasonCategory", After(reason, "category:"));
        if (reason.StartsWith("app:")) return AppServices.F("ReasonApp", After(reason, "app:"));
        if (reason.StartsWith("demo")) return AppServices.T("ReasonDemo");
        if (reason.StartsWith("launchers folder")) return AppServices.T("ReasonLaunchers");
        if (reason.StartsWith("web apps")) return AppServices.T("ReasonWebApps");
        if (reason.StartsWith("folder chosen in a rule")) return AppServices.T("ReasonTaught");
        if (reason.StartsWith("game from a platform")) return AppServices.T("ReasonOtherGames");
        if (reason.StartsWith("launcher")) return AppServices.T("ReasonLauncherAsk");
        return reason;
    }

    public static string Level(ConfidenceLevel l) => AppServices.T(l switch { ConfidenceLevel.High => "LevelHigh", ConfidenceLevel.Medium => "LevelMedium", _ => "LevelLow" });
    public static string Skip(SkipReason r) => AppServices.T("Skip_" + r);
    public static string Kind(EntryKind k) => AppServices.T("Kind_" + k);
}
