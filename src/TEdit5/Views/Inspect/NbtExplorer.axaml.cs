using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views.Inspect;

public partial class NbtExplorer : UserControl
{
    private NbtNodeViewModel[] _roots = [];
    private NbtExplorerViewModel? _model;
    public DocumentViewModel? Document
    {
        get;
        init
        {
            field = value;
            if (value == null) return;
            _model = new(value.World);
            Reload();
        }
    }

    public NbtExplorer()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            // The panel can be either newly constructed or cached with a previous search.
            if (Document?.Inspection is not { PendingNbtTarget: { } target } inspection) return;
            inspection.PendingNbtTarget = null;
            Search.Text = "";
            Reload();
            Tree.SelectedItem = NbtExplorerViewModel.FindEntity(_roots, target);
        };
    }

    private void SearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Reload();
        e.Handled = true;
    }

    private void Refresh(object? sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        Tree.SelectedItem = null;
        _roots = _model?.Load(Search.Text) ?? [];
        Tree.ItemsSource = _roots;
        Error.Text = _roots.Length == 0 ? Language.find_no_results : "";
    }

    private void SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var node = Tree.SelectedItem as NbtNodeViewModel;
        Editor.IsVisible = node != null && _model?.EditableParent(_roots, node) != null;
        Value.Text = Editor.IsVisible ? NbtExplorerViewModel.ValueText(node!) : "";
        FocusTile.IsVisible = node is { HasCoordinates: true } && Document?.CanFocus == true;
        Open.IsVisible = node != null && _model?.FindObject(node) != null;
        Error.Text = "";
    }

    private void Navigate(object? sender, RoutedEventArgs e)
    {
        if (Tree.SelectedItem is NbtNodeViewModel { HasCoordinates: true } node && Document?.CanFocus == true)
            Document.RequestFocus(node.CoordX, node.CoordY);
    }

    private void EditObject(object? sender, RoutedEventArgs e)
    {
        if (Document == null || Tree.SelectedItem is not NbtNodeViewModel node || _model?.FindObject(node) is not { } source) return;
        Navigate(sender, e);
        Document.Inspection.OpenObject(source);
        Document.OpenPanel(SidebarTab.SpecialTiles);
    }

    private void Apply(object? sender, RoutedEventArgs e)
    {
        if (Document == null || Tree.SelectedItem is not NbtNodeViewModel node ||
            _model?.EditableParent(_roots, node) is not { } parent) return;
        using var operation = Document.TryBeginOperation(Language.nbt_explorer_title);
        if (operation == null) return;
        if (!NbtExplorerViewModel.Apply(parent, node, Value.Text ?? ""))
        {
            Error.Text = $"{Language.common_error} · {node.TypeLabel}";
            return;
        }
        Document.MarkModified();
        Reload();
    }
}
