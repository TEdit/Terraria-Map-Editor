using System.IO;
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
        LocalOnly.Text = Language.ResourceManager.GetString(configured ? "telemetry_avalonia_question" : "telemetry_local_only", Language.Culture);
        Question.Text = Language.ResourceManager.GetString(configured ? "telemetry_avalonia_details" : "telemetry_local_question", Language.Culture);
        // The policy is a bundled document. Expanding it cannot initiate a network request.
        using var policy = typeof(App).Assembly.GetManifestResourceStream("TEdit5.PRIVACY.md");
        if (policy != null)
        {
            using var reader = new StreamReader(policy);
            PolicyText.Text = reader.ReadToEnd();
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
