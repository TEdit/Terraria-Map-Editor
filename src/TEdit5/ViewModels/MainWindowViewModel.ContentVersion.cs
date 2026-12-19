using System.Linq;
using TEdit.Configuration;
using TEdit.Terraria;

namespace TEdit5.ViewModels;

public partial class MainWindowViewModel
{
    public ContentVersionChoice[] ContentVersionOptions { get; } = ContentVersionFilter.GetOptions();

    public bool LockToWorldVersion
    {
        get => SelectedDocument is { ContentPreference: { } choice } doc && choice.IsLocked(doc.World, Preferences.FilterVanillaWorldContent, Preferences.FilterTModLoaderWorldContent);
        set
        {
            if (value != LockToWorldVersion) SetContentVersion(value, SpecificContentVersion);
        }
    }

    public bool CanSelectContentVersion => HasWorld && !LockToWorldVersion;

    public string SpecificContentVersion
    {
        get => ContentVersionFilter.SpecificVersion(SelectedDocument?.ContentPreference?.SpecificVersion);
        set
        {
            if (CanSelectContentVersion && value != null && value != SpecificContentVersion)
                SetContentVersion(false, value);
        }
    }

    public string ContentVersionLabel => LockToWorldVersion && SelectedDocument is { } doc
        ? WorldConfiguration.SaveConfiguration?.GetGameVersionForSaveVersion(doc.World.Version) ?? doc.World.Version.ToString()
        : ContentVersionOptions.First(o => o.Key == SpecificContentVersion).Label;

    private void SetContentVersion(bool locked, string version)
    {
        if (SelectedDocument is not { } doc) return;
        var defaults = new ContentVersionPreference();
        var specific = ContentVersionFilter.SpecificVersion(version);
        doc.ContentPreference = specific == ContentVersionFilter.Latest
            ? locked == defaults.IsLocked(doc.World, Preferences.FilterVanillaWorldContent, Preferences.FilterTModLoaderWorldContent) ? defaults : new(locked)
            : new(locked, specific);
        RefreshContentVersion();
        doc.SaveContentVersion();
    }

    private void DocumentSaved()
    {
        Preferences.RememberWorld(SelectedDocument?.FilePath);
        // Only the final save version is authoritative. Converters can temporarily
        // change World.Version on a worker while writing the destination.
        if (LockToWorldVersion) RefreshContentVersion();
    }

    public void RefreshContentVersion()
    {
        var doc = SelectedDocument;
        ContentVersionFilter.Apply(doc?.World, doc?.ContentPreference ?? new(), Preferences.FilterVanillaWorldContent, Preferences.FilterTModLoaderWorldContent, message => System.Diagnostics.Trace.TraceWarning(message));
        doc?.Inspection.RefreshContentVersion(doc.World.Version);
        this.RaisePropertyChanged(nameof(LockToWorldVersion));
        this.RaisePropertyChanged(nameof(CanSelectContentVersion));
        this.RaisePropertyChanged(nameof(SpecificContentVersion));
        this.RaisePropertyChanged(nameof(ContentVersionLabel));
    }
}
