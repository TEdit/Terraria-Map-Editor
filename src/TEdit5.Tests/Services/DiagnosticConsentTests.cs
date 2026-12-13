using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task BothPromptModesUseTheActiveEditorLanguageWithoutFallingBack()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (locale, _) in MainWindow.Languages())
            {
                var culture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                var strings = Language.ResourceManager.GetResourceSet(culture, true, false)!;
                foreach (var configured in new[] { false, true })
                {
                    var dialog = new DiagnosticConsentDialog(configured);
                    try
                    {
                        var body = strings.GetString(configured ? "telemetry_avalonia_question" : "telemetry_local_question")!;
                        var intro = strings.GetString("telemetry_avalonia_intro")!;
                        await Assert.That(string.IsNullOrWhiteSpace(intro)).IsFalse().Because(locale);
                        await Assert.That(body).Contains("•").Because(locale);
                        await Assert.That(body.Contains("Microsoft Application Insights")).IsEqualTo(configured).Because(locale);
                        await Assert.That(dialog.Title).IsEqualTo(strings.GetString(nameof(Language.telemetry_prompt_title)));
                        await Assert.That(dialog.FindControl<TextBlock>("LocalOnly")!.Text).IsEqualTo(intro);
                        await Assert.That(dialog.FindControl<TextBlock>("Question")!.Text).IsEqualTo(body);
                        await Assert.That(dialog.FindControl<Expander>("Policy")!.Header).IsEqualTo(strings.GetString(nameof(Language.telemetry_prompt_link)));
                        await Assert.That(dialog.FindControl<Button>("Accept")!.Content).IsEqualTo(strings.GetString(nameof(Language.common_yes)));
                        await Assert.That(dialog.FindControl<Button>("Decline")!.Content).IsEqualTo(strings.GetString(nameof(Language.common_no)));
                    }
                    finally { dialog.Close(); }
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
        await Assert.That(preferences.Reporting).IsNull();
        Configure("invalid");
        await Assert.That(preferences.Reporting).IsNull();
        Configure(deployment);
        await Assert.That(DiagnosticConsent.Decision(preferences)).IsNull();
        await Assert.That(created).IsEmpty();
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]), preferences);
        var draft = new SettingsViewModel(preferences, MainWindow.Languages());
        await Assert.That(draft.EnableTelemetry).IsFalse();
        await Assert.That(draft.Apply(model)).IsTrue();
        await Assert.That(created).IsEmpty();
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = DiagnosticConsent.OfferAsync(owner, preferences);
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<DiagnosticConsentDialog>();
            await Assert.That(dialog.FindControl<TextBlock>("Question")!.Text).IsEqualTo(Language.ResourceManager.GetString("telemetry_avalonia_question", Language.Culture));
            dialog.Close();
            await pending;
            await Assert.That(created).IsEmpty();
            await Assert.That(preferences.AllowErrorReports).IsNull();
            pending = DiagnosticConsent.OfferAsync(owner, preferences);
            dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<DiagnosticConsentDialog>();
            dialog.FindControl<Button>("Accept")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending;
            await Assert.That(preferences.AllowErrorReports).IsTrue();
            var saved = JsonSerializer.Serialize(preferences);
            await Assert.That(saved).DoesNotContain(deployment);
            var first = created.ShouldHaveSingleItem();
            preferences.Reporting!.ReportUnhandled(new IOException());
            await Assert.That(first.Attempts).IsEqualTo(1);
            draft = new SettingsViewModel(preferences, MainWindow.Languages());
            await Assert.That(draft.EnableTelemetry).IsTrue();
            draft.EnableTelemetry = false;
            await Assert.That(draft.Apply(model)).IsTrue();
            await Assert.That(first.Disposed).IsTrue();
            preferences.Reporting.ReportUnhandled(new IOException());
            await Assert.That(first.Attempts).IsEqualTo(1);
            Configure(deployment);
            await Assert.That(DiagnosticConsent.Decision(preferences)).IsFalse();
            await Assert.That(created).HasSingleItem();
            preferences.Reporting!.Dispose();
            preferences = JsonSerializer.Deserialize<EditorPreferences>(saved)!;
            Configure(deployment);
            await Assert.That(created.Count).IsEqualTo(2);
            Configure(Guid.NewGuid().ToString());
            await Assert.That(created[1].Disposed).IsTrue();
            await Assert.That(DiagnosticConsent.Decision(preferences)).IsNull();
            await Assert.That(created.Count).IsEqualTo(2);
        }
        finally
        {
            preferences.Reporting?.Dispose();
            owner.Close();
        }
    }

    [Test]
    [Arguments(true, 1)]
    [Arguments(false, 0)]
    [Arguments(null, -1)]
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

        await Assert.That(preferences.Telemetry).IsEqualTo(-1);
        await DiagnosticConsent.OfferAsync(preferences, Ask, Save);
        await Assert.That(preferences.Telemetry).IsEqualTo(expected);
        await Assert.That(saved.Count).IsEqualTo(answer.HasValue ? 1 : 0);
        await Assert.That(preferences.ShowCrashReportPrompt).IsFalse();

        preferences = answer.HasValue ? JsonSerializer.Deserialize<EditorPreferences>(saved.ShouldHaveSingleItem())! : new();
        await DiagnosticConsent.OfferAsync(preferences, Ask, Save);
        await Assert.That(prompts).IsEqualTo(answer.HasValue ? 1 : 2);
        await Assert.That(saved.Count).IsEqualTo(answer.HasValue ? 1 : 0);
        await Assert.That(preferences.Telemetry).IsEqualTo(expected);
    }

    [Test]
    public async Task LatePromptCannotOverrideAnExplicitSettingsChoice()
    {
        var preferences = new EditorPreferences();
        var pending = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0;
        var offer = DiagnosticConsent.OfferAsync(preferences, () => pending.Task, () => writes++);
        DiagnosticConsent.SetPreference(preferences, false);
        pending.SetResult(true);
        await offer;
        await Assert.That(preferences.Telemetry).IsEqualTo(0);
        await Assert.That(writes).IsEqualTo(0);
        await Assert.That(preferences.ShowCrashReportPrompt).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(-1, null, true, -1)]
    [Arguments(-1, true, false, -1)]
    [Arguments(0, true, true, 1)]
    [Arguments(1, false, true, 0)]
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
            var row = draft.Categories[Language.settings_category_privacy].ShouldHaveSingleItem();
            await Assert.That(row.Description).IsEqualTo(Language.ResourceManager.GetString("telemetry_local_only", Language.Culture));
            var toggle = dialog.GetVisualDescendants().OfType<CheckBox>().Where(box => AutomationProperties.GetName(box) == row.Label).ShouldHaveSingleItem();
            await Assert.That(toggle.IsEffectivelyEnabled).IsTrue();
            await Assert.That(toggle.IsChecked).IsEqualTo(initial == 1);
            if (requested.HasValue) toggle.IsChecked = requested.Value;
            await Assert.That(preferences.Telemetry).IsEqualTo(initial);
            string action = save ? Language.settings_save : Language.settings_cancel;
            dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                (button.IsDefault || button.IsCancel) && Equals(button.Content, action))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = await pending.WaitAsync(TimeSpan.FromSeconds(3));
            await Assert.That(saved).IsEqualTo(save);
            if (saved) await Assert.That(draft.Apply(model)).IsTrue();
            await Assert.That(preferences.Telemetry).IsEqualTo(expected);
            await Assert.That(preferences.ShowCrashReportPrompt).IsFalse();
            await Assert.That(preferences.Persist).IsFalse();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("Accept", 1)]
    [Arguments("Decline", 0)]
    [Arguments("Escape", -1)]
    [Arguments("Close", -1)]
    public async Task LocalPromptShowsBundledPolicyAndNeverTreatsDismissalAsConsent(string action, int expected)
    {
        var preferences = new EditorPreferences();
        await Assert.That(preferences.Persist).IsFalse();
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = DiagnosticConsent.OfferAsync(owner, preferences);
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<DiagnosticConsentDialog>();
            await Assert.That(dialog.Title).IsEqualTo(Language.telemetry_prompt_title);
            var notice = dialog.FindControl<TextBlock>("LocalOnly")!;
            await Assert.That(string.IsNullOrWhiteSpace(notice.Text)).IsFalse();
            await Assert.That(notice.Text).IsEqualTo(Language.ResourceManager.GetString("telemetry_avalonia_intro", Language.Culture));
            await Assert.That(dialog.FindControl<TextBlock>("Question")!.Text).IsEqualTo(Language.ResourceManager.GetString("telemetry_local_question", Language.Culture));
            await Assert.That(dialog.GetVisualDescendants().OfType<TextBlock>()).DoesNotContain(t => t.Text == Language.telemetry_prompt_message);
            var policy = dialog.FindControl<Expander>("Policy")!;
            await Assert.That(policy.Header).IsEqualTo(Language.telemetry_prompt_link);
            await Assert.That(policy.IsVisible).IsTrue();
            policy.IsExpanded = true;
            using var stream = typeof(App).Assembly.GetManifestResourceStream("TEdit5.PRIVACY.md")!;
            using var reader = new StreamReader(stream);
            await Assert.That(policy.Content.ShouldBeOfType<PrivacyPolicyView>().Markdown).IsEqualTo(reader.ReadToEnd());
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            dialog.UpdateLayout();
            await Assert.That(preferences.Telemetry).IsEqualTo(-1);
            foreach (var (id, label) in new[] { ("Accept", Language.common_yes), ("Decline", Language.common_no) })
            {
                var button = dialog.FindControl<Button>(id)!;
                await Assert.That(button.Content).IsEqualTo(label);
                await Assert.That(button.IsEffectivelyVisible).IsTrue();
                await Assert.That(button.IsDefault).IsFalse();
                var corner = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), dialog)!.Value;
                await Assert.That(corner.X).IsBetween(1, dialog.ClientSize.Width);
                await Assert.That(corner.Y).IsBetween(1, dialog.ClientSize.Height);
            }

            if (action == "Close") dialog.Close();
            else if (action == "Escape")
                dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            else dialog.FindControl<Button>(action)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            await pending.WaitAsync(TimeSpan.FromSeconds(3));
            await Assert.That(preferences.Telemetry).IsEqualTo(expected);
            await Assert.That(preferences.ShowCrashReportPrompt).IsTrue();
            await Assert.That(owner.OwnedWindows).IsEmpty();
        }
        finally { owner.Close(); }
    }
}
