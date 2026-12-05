using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using TEdit.ViewModel;
using TEdit.Utility;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace TEdit.View.Popups;

public partial class WorldExplorerWindow : FluentWindow
{
    private readonly WorldExplorerViewModel _vm;
    private readonly WorldViewModel _wvm;

    public WorldExplorerWindow(WorldViewModel wvm)
    {
        InitializeComponent();
        _wvm = wvm;
        _vm = new WorldExplorerViewModel(wvm);
        DataContext = _vm;

        Loaded += (_, _) =>
        {
            if (Owner != null)
            {
                MaxHeight = Owner.ActualHeight;
                if (ActualHeight > MaxHeight)
                {
                    Height = MaxHeight;
                }
                // Recenter on owner after clamping
                Top = Owner.Top + (Owner.ActualHeight - ActualHeight) / 2;
                Left = Owner.Left + (Owner.ActualWidth - ActualWidth) / 2;
            }
        };
    }

    /// <summary>
    /// Gets the path of the world that was opened, if any.
    /// </summary>
    public string OpenedWorldPath { get; private set; }

    internal static void CloseFor(WorldViewModel worldViewModel)
    {
        var explorers = Application.Current.Windows.OfType<WorldExplorerWindow>()
            .Where(window => ReferenceEquals(window._wvm, worldViewModel))
            .ToArray();
        foreach (var explorer in explorers)
            explorer.Close();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Filter = "Terraria World File|*.wld|TEdit Backup|*.TEdit|Terraria Backup|*.bak|All Files|*.*",
            Title = Properties.Language.dialog_open_world_file,
            InitialDirectory = DependencyChecker.PathToWorlds
        };

        if (ofd.ShowDialog() == true)
        {
            OpenAndClose(ofd.FileName);
        }
    }

    private void WorldList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ClearBackupSelection();
    }

    private void WorldList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Don't handle if a backup was clicked (backup handles its own double-click)
        if (_vm.SelectedBackup != null) return;

        if (_vm.SelectedWorld != null && !_vm.SelectedWorld.IsMissing)
        {
            OpenAndClose(_vm.SelectedWorld.FilePath);
        }
    }

    private void ExpandToggle_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WorldEntryViewModel entry } && entry.HasBackups)
        {
            entry.IsExpanded = !entry.IsExpanded;
            e.Handled = true;
        }
    }

    private void BackupEntry_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Let button clicks pass through — don't swallow their tunneling events
        if (e.OriginalSource is DependencyObject source && FindParent<Button>(source) != null)
            return;

        if (sender is FrameworkElement { DataContext: BackupEntryViewModel backup })
        {
            if (e.ClickCount == 2)
            {
                OpenAndClose(backup.FilePath);
            }
            else
            {
                _vm.SelectedBackup = backup;
                HighlightSelectedBackup(sender as FrameworkElement);
            }
            e.Handled = true;
        }
    }

    private static T FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var current = child;
        while (current != null)
        {
            if (current is T found) return found;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private FrameworkElement _lastHighlightedBackup;

    private void HighlightSelectedBackup(FrameworkElement element)
    {
        // Clear previous highlight
        if (_lastHighlightedBackup is System.Windows.Controls.Border prevBorder)
        {
            prevBorder.Background = System.Windows.Media.Brushes.Transparent;
        }

        // Apply new highlight
        if (element is System.Windows.Controls.Border border)
        {
            border.Background = (System.Windows.Media.Brush)FindResource("ControlFillColorSecondaryBrush");
            _lastHighlightedBackup = border;
        }
    }

    private void ClearBackupSelection()
    {
        _vm.SelectedBackup = null;
        if (_lastHighlightedBackup is System.Windows.Controls.Border prevBorder)
        {
            prevBorder.Background = System.Windows.Media.Brushes.Transparent;
            _lastHighlightedBackup = null;
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedBackup != null)
        {
            OpenAndClose(_vm.SelectedBackup.FilePath);
        }
        else if (_vm.SelectedWorld != null && !_vm.SelectedWorld.IsMissing)
        {
            OpenAndClose(_vm.SelectedWorld.FilePath);
        }
    }

    private void PreviewWorld_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorldEntryViewModel entry } && !entry.IsMissing)
        {
            _ = _vm.GeneratePreviewAsync(entry.FilePath);
        }
    }

    private void PreviewBackup_Click2(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BackupEntryViewModel backup })
        {
            _ = _vm.GeneratePreviewAsync(backup.FilePath);
        }
    }

    private async void DeleteBackup_Click2(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BackupEntryViewModel backup })
        {
            var messageBox = new MessageBox
            {
                Title = Properties.Language.dialog_confirm_delete_title,
                Content = string.Format(Properties.Language.dialog_delete_backup_prompt, backup.DisplayText),
                PrimaryButtonText = Properties.Language.common_delete,
                CloseButtonText = Properties.Language.common_cancel,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this
            };

            var result = await messageBox.ShowDialogAsync();
            if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
            {
                _vm.DeleteBackup(backup);
            }
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _ = _vm.RefreshAsync();
    }

    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        var stats = FileMaintenance.GetTEditCacheStats();
        var messageBox = new MessageBox
        {
            Title = Properties.Language.dialog_clear_cache_title,
            Content = string.Format(Properties.Language.dialog_clear_cache_prompt, stats.FileCount, FileMaintenance.FormatFileSize(stats.Bytes)),
            PrimaryButtonText = Properties.Language.dialog_clear_cache_button,
            CloseButtonText = Properties.Language.common_cancel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this
        };

        var confirmation = await messageBox.ShowDialogAsync();
        if (confirmation != Wpf.Ui.Controls.MessageBoxResult.Primary) return;

        var result = _wvm.ClearTEditCache();
        await _vm.RefreshAsync();

        var resultBox = new MessageBox
        {
            Title = Properties.Language.dialog_cache_cleared_title,
            Content = string.Format(Properties.Language.dialog_cache_cleared_result, result.DeletedFileCount, FileMaintenance.FormatFileSize(result.FreedBytes)) +
                      (result.FailedFileCount > 0
                          ? "\n\n" + string.Format(Properties.Language.dialog_cache_cleared_failed, result.FailedFileCount)
                          : string.Empty),
            PrimaryButtonText = Properties.Language.common_ok,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this
        };
        await resultBox.ShowDialogAsync();
    }

    private void NewWorld_Click(object sender, RoutedEventArgs e)
    {
        if (((ICommand)_wvm.NewWorldCommand).CanExecute(null))
        {
            Close();
            ((ICommand)_wvm.NewWorldCommand).Execute(null);
        }
    }

    private void ToggleFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorldEntryViewModel entry })
        {
            _vm.ToggleFavorite(entry);
        }
    }

    private void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorldEntryViewModel entry })
        {
            _vm.CreateBackupNow(entry);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorldEntryViewModel entry } && !entry.IsMissing && File.Exists(entry.FilePath))
        {
            Process.Start("explorer.exe", $"/select,\"{entry.FilePath}\"");
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BackupEntryViewModel backup } && File.Exists(backup.FilePath))
        {
            Process.Start("explorer.exe", $"/select,\"{backup.FilePath}\"");
        }
    }

    private void ClosePreview_Click(object sender, RoutedEventArgs e)
    {
        _vm.ClearPreview();
    }

    private void OpenAndClose(string path)
    {
        OpenedWorldPath = path;
        _vm.OpenWorld(path);
        DialogResult = true;
        Close();
    }
}
