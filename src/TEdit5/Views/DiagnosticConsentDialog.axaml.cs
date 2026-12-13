using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TEdit.Properties;

namespace TEdit5.Views;

public partial class DiagnosticConsentDialog : Window
{
    public DiagnosticConsentDialog() : this(false) { }

    internal DiagnosticConsentDialog(bool configured)
    {
        InitializeComponent();
        LocalOnly.Text = Language.ResourceManager.GetString("telemetry_avalonia_intro", Language.Culture);
        Question.Text = Language.ResourceManager.GetString(configured ? "telemetry_avalonia_question" : "telemetry_local_question", Language.Culture);
        // The policy is a bundled document. Expanding it cannot initiate a network request.
        using var policy = typeof(App).Assembly.GetManifestResourceStream("TEdit5.PRIVACY.md");
        if (policy != null)
        {
            using var reader = new StreamReader(policy);
            var markdown = reader.ReadToEnd();
            Policy.Expanding += (_, _) => Policy.Content ??= new PrivacyPolicyView(markdown);
            Policy.Expanded += (_, _) =>
            {
                if (Policy.TranslatePoint(default, Body) is { } top)
                    Body.Offset = new Vector(0, Body.Offset.Y + top.Y);
            };
        }
        else Policy.IsVisible = false;
        Opened += (_, _) => Decline.Focus();
    }

    private void AcceptClick(object? sender, RoutedEventArgs args) => Close(true);
    private void DeclineClick(object? sender, RoutedEventArgs args) => Close(false);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else base.OnKeyDown(e);
    }
}
