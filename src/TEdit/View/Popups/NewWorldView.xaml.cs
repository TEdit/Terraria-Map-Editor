using System.Windows;
using System.Windows.Controls;
using TEdit.Editor;
using TEdit.Terraria;
using Wpf.Ui.Controls;

namespace TEdit.View.Popups
{
    /// <summary>
    /// Interaction logic for NewWorldView.xaml
    /// </summary>
    public partial class NewWorldView : FluentWindow
    {
        private readonly World _newWorld;
        public NewWorldView()
        {
            InitializeComponent();
            _newWorld = WorldGenerator.CreateDraft([
                Properties.Language.newworld_cave_preset_normal,
                Properties.Language.newworld_cave_preset_large,
                Properties.Language.newworld_cave_preset_labyrinth
            ]);
            DataContext = NewWorld;
            TEdit.UI.WindowSizing.SizeFromContent(this, heightOnly: true);
        }

        private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            WorldGenerator.ApplyCavePreset(_newWorld);
        }

        public World NewWorld
        {
            get { return _newWorld; }
        }

        private void CancelClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OkClick(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
