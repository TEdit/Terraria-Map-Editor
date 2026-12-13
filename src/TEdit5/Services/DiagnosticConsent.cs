using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace TEdit5.Services;

internal static class DiagnosticConsent
{
    // Only the standalone release host reads deployment configuration. Scope the
    // decision to both the recipient and the exact data policy presented to users.
    internal static void Configure(EditorPreferences preferences, string? deploymentKey,
        Func<Guid, IDiagnosticTransport>? factory = null)
    {
        preferences.Reporting?.Dispose();
        preferences.Reporting = null;
        preferences.ActiveReportingPolicy = null;
        if (!Guid.TryParseExact(deploymentKey, "D", out var key) || key == Guid.Empty) return;
        preferences.ActiveReportingPolicy = "insights-v1-" + Convert.ToHexString(SHA256.HashData(key.ToByteArray()));
        preferences.Reporting = new DiagnosticReporting(() =>
            factory == null ? new ApplicationInsightsTransport(key) : factory(key));
        preferences.Reporting.SetEnabled(Decision(preferences) == true);
    }

    internal static bool? Decision(EditorPreferences preferences)
    {
        if (preferences.Reporting == null)
            return preferences.Telemetry switch { 1 => true, 0 => false, _ => null };
        if (preferences.ReportingPolicy == preferences.ActiveReportingPolicy)
            return preferences.AllowErrorReports;
        // Respect a previous refusal. An expression of interest never authorizes a report.
        return preferences.Telemetry == 0 || preferences.AllowErrorReports == false ? false : null;
    }

    internal static Task OfferAsync(Window owner, EditorPreferences preferences) =>
        OfferAsync(preferences, () => DialogService.ShowConsentAsync(owner, preferences.Reporting != null), preferences.Save);

    internal static async Task OfferAsync(EditorPreferences preferences, Func<Task<bool?>> prompt, Action save)
    {
        if (Decision(preferences).HasValue) return;
        var reporting = preferences.Reporting;
        var answer = await prompt();
        if (answer is not bool accepted || reporting != preferences.Reporting || Decision(preferences).HasValue) return;
        SetPreference(preferences, accepted);
        save();
    }

    internal static void SetPreference(EditorPreferences preferences, bool accepted)
    {
        if (preferences.Reporting is { } reporting)
        {
            preferences.ReportingPolicy = preferences.ActiveReportingPolicy;
            preferences.AllowErrorReports = accepted;
            reporting.SetEnabled(accepted);
        }
        else
        {
            preferences.Telemetry = accepted ? 1 : 0;
            preferences.ReportingPolicy = null;
            preferences.AllowErrorReports = null;
        }
    }
}
