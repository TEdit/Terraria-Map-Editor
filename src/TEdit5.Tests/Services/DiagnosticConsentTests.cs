using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Services;

public class DiagnosticConsentTests
{
    private sealed class RecordingTransport : IDiagnosticTransport
    {
        public int Attempts { get; private set; }
        public bool Disposed { get; private set; }
        public void TrackException(DiagnosticReport report) => Attempts++;
        public void Dispose() => Disposed = true;
    }

    [AvaloniaFact]
    public async Task ReportingRequiresFreshConsentAndSettingsCanRevokeIt()
    {
        var preferences = new EditorPreferences { Telemetry = 1 };
        var created = new List<RecordingTransport>();
        var deployment = Guid.NewGuid().ToString();
        void Configure(string? key) => DiagnosticConsent.Configure(preferences, key, _ =>
        {
            var transport = new RecordingTransport();
            created.Add(transport);
            return transport;
        });
        Configure(null);
        Assert.Null(preferences.Reporting);
        Configure("invalid");
        Assert.Null(preferences.Reporting);
        Configure(deployment);
        Assert.Null(DiagnosticConsent.Decision(preferences));
        Assert.Empty(created);
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]), preferences);
        var draft = new SettingsViewModel(preferences, MainWindow.Languages());
        Assert.False(draft.EnableTelemetry);
        Assert.True(draft.Apply(model));
        Assert.Empty(created);
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = DiagnosticConsent.OfferAsync(owner, preferences);
            var dialog = Assert.IsType<DiagnosticConsentDialog>(Assert.Single(owner.OwnedWindows));
            Assert.Equal(Language.ResourceManager.GetString("telemetry_avalonia_question", Language.Culture),
                dialog.FindControl<TextBlock>("LocalOnly")!.Text);
            dialog.Close();
            await pending;
            Assert.Empty(created);
            Assert.Null(preferences.AllowErrorReports);
            pending = DiagnosticConsent.OfferAsync(owner, preferences);
            dialog = Assert.IsType<DiagnosticConsentDialog>(Assert.Single(owner.OwnedWindows));
            dialog.FindControl<Button>("Accept")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending;
            Assert.True(preferences.AllowErrorReports);
            var saved = JsonSerializer.Serialize(preferences);
            Assert.DoesNotContain(deployment, saved);
            var first = Assert.Single(created);
            preferences.Reporting!.ReportUnhandled(new IOException());
            Assert.Equal(1, first.Attempts);
            draft = new SettingsViewModel(preferences, MainWindow.Languages());
            Assert.True(draft.EnableTelemetry);
            draft.EnableTelemetry = false;
            Assert.True(draft.Apply(model));
            Assert.True(first.Disposed);
            preferences.Reporting.ReportUnhandled(new IOException());
            Assert.Equal(1, first.Attempts);
            Configure(deployment);
            Assert.False(DiagnosticConsent.Decision(preferences));
            Assert.Single(created);
            preferences.Reporting!.Dispose();
            preferences = JsonSerializer.Deserialize<EditorPreferences>(saved)!;
            Configure(deployment);
            Assert.Equal(2, created.Count);
            Configure(Guid.NewGuid().ToString());
            Assert.True(created[1].Disposed);
            Assert.Null(DiagnosticConsent.Decision(preferences));
            Assert.Equal(2, created.Count);
        }
        finally
        {
            preferences.Reporting?.Dispose();
            owner.Close();
        }
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(null, -1)]
    public async Task OnlyExplicitAnswersPersistAndDismissalIsOfferedAgain(bool? answer, int expected)
    {
        // An in-memory stand-in for desktop.json. Do not load or change the real user's preferences.
        var preferences = new EditorPreferences { ShowCrashReportPrompt = false };
        int prompts = 0;
        var saved = new List<string>();
        Task<bool?> Ask()
        {
            prompts++;
            return Task.FromResult(answer);
        }
        void Save() => saved.Add(JsonSerializer.Serialize(preferences));

        Assert.Equal(-1, preferences.Telemetry);
        await DiagnosticConsent.OfferAsync(preferences, Ask, Save);
        Assert.Equal(expected, preferences.Telemetry);
        Assert.Equal(answer.HasValue ? 1 : 0, saved.Count);
        Assert.False(preferences.ShowCrashReportPrompt);

        preferences = answer.HasValue ? JsonSerializer.Deserialize<EditorPreferences>(Assert.Single(saved))! : new();
        await DiagnosticConsent.OfferAsync(preferences, Ask, Save);
        Assert.Equal(answer.HasValue ? 1 : 2, prompts);
        Assert.Equal(answer.HasValue ? 1 : 0, saved.Count);
        Assert.Equal(expected, preferences.Telemetry);
    }

    [Fact]
    public async Task LatePromptCannotOverrideAnExplicitSettingsChoice()
    {
        var preferences = new EditorPreferences();
        var pending = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0;
        var offer = DiagnosticConsent.OfferAsync(preferences, () => pending.Task, () => writes++);
        DiagnosticConsent.SetPreference(preferences, false);
        pending.SetResult(true);
        await offer;
        Assert.Equal(0, preferences.Telemetry);
        Assert.Equal(0, writes);
        Assert.True(preferences.ShowCrashReportPrompt);
    }

    [AvaloniaTheory]
    [InlineData(-1, null, true, -1)]
    [InlineData(-1, true, false, -1)]
    [InlineData(0, true, true, 1)]
    [InlineData(1, false, true, 0)]
    public async Task PrivacySettingsAreDraftedUntilSaveAndDoNotAffectLocalCrashReports(
        int initial, bool? requested, bool save, int expected)
    {
        var preferences = new EditorPreferences { Telemetry = initial, ShowCrashReportPrompt = false };
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]), preferences);
        var owner = new Window();
        owner.Show();
        try
        {
            var draft = new SettingsViewModel(preferences, MainWindow.Languages());
            var dialog = new SettingsDialog { DataContext = draft };
            var pending = dialog.ShowDialog<bool>(owner);
            draft.Search = Language.ResourceManager.GetString("telemetry_local_interest", Language.Culture)!;
            dialog.UpdateLayout();
            var row = Assert.Single(draft.Categories[Language.settings_category_privacy]);
            Assert.Equal(Language.ResourceManager.GetString("telemetry_local_only", Language.Culture), row.Description);
            var toggle = Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(),
                box => AutomationProperties.GetName(box) == row.Label);
            Assert.True(toggle.IsEffectivelyEnabled);
            Assert.Equal(initial == 1, toggle.IsChecked);
            if (requested.HasValue) toggle.IsChecked = requested.Value;
            Assert.Equal(initial, preferences.Telemetry);
            string action = save ? Language.settings_save : Language.settings_cancel;
            dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                (button.IsDefault || button.IsCancel) && Equals(button.Content, action))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = await pending.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(save, saved);
            if (saved) Assert.True(draft.Apply(model));
            Assert.Equal(expected, preferences.Telemetry);
            Assert.False(preferences.ShowCrashReportPrompt);
            Assert.False(preferences.Persist);
        }
        finally { owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Accept", 1)]
    [InlineData("Decline", 0)]
    [InlineData("Escape", -1)]
    [InlineData("Close", -1)]
    public async Task LocalPromptShowsBundledPolicyAndNeverTreatsDismissalAsConsent(string action, int expected)
    {
        var preferences = new EditorPreferences();
        Assert.False(preferences.Persist);
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = DiagnosticConsent.OfferAsync(owner, preferences);
            var dialog = Assert.IsType<DiagnosticConsentDialog>(Assert.Single(owner.OwnedWindows));
            Assert.Equal(Language.telemetry_prompt_title, dialog.Title);
            var notice = dialog.FindControl<TextBlock>("LocalOnly")!;
            Assert.False(string.IsNullOrWhiteSpace(notice.Text));
            Assert.Equal(Language.ResourceManager.GetString("telemetry_local_only", Language.Culture), notice.Text);
            Assert.Equal(Language.ResourceManager.GetString("telemetry_local_question", Language.Culture),
                dialog.FindControl<TextBlock>("Question")!.Text);
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Language.telemetry_prompt_message);
            var policy = dialog.FindControl<Expander>("Policy")!;
            Assert.Equal(Language.telemetry_prompt_link, policy.Header);
            Assert.True(policy.IsVisible);
            policy.IsExpanded = true;
            using var stream = typeof(App).Assembly.GetManifestResourceStream("TEdit5.PRIVACY.md")!;
            using var reader = new StreamReader(stream);
            Assert.Equal(reader.ReadToEnd(), dialog.FindControl<SelectableTextBlock>("PolicyText")!.Text);
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            dialog.UpdateLayout();
            Assert.Equal(-1, preferences.Telemetry);
            foreach (var (id, label) in new[] { ("Accept", Language.common_yes), ("Decline", Language.common_no) })
            {
                var button = dialog.FindControl<Button>(id)!;
                Assert.Equal(label, button.Content);
                Assert.True(button.IsEffectivelyVisible);
                Assert.False(button.IsDefault);
                var corner = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), dialog)!.Value;
                Assert.InRange(corner.X, 1, dialog.ClientSize.Width);
                Assert.InRange(corner.Y, 1, dialog.ClientSize.Height);
            }

            if (action == "Close") dialog.Close();
            else if (action == "Escape")
                dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            else dialog.FindControl<Button>(action)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            await pending.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(expected, preferences.Telemetry);
            Assert.True(preferences.ShowCrashReportPrompt);
            Assert.Empty(owner.OwnedWindows);
        }
        finally { owner.Close(); }
    }
}
