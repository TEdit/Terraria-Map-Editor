using ReactiveUI.SourceGenerators;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using TEdit.Terraria;
using Wpf.Ui.Controls;

namespace TEdit.UI.Xaml
{
    /// <summary>
    /// Interaction logic for SaveAsVersionGUI.xaml
    /// </summary>
    ///
    public partial class SaveAsVersionGUI : FluentWindow
    {
        // Using a DependencyProperty as the backing store for WorldVersion. This enables animation, styling, binding, etc...
        public static readonly DependencyProperty WorldVersionProperty =
            DependencyProperty.Register("WorldVersion", typeof(uint), typeof(SaveAsVersionGUI), new PropertyMetadata((uint)0));

        public static readonly DependencyProperty PreserveAllProperty =
            DependencyProperty.Register("PreserveAll", typeof(bool), typeof(SaveAsVersionGUI), new PropertyMetadata(false));

        public SaveAsVersionGUI()
        {
            InitializeComponent();
            DataContext = this;
        }

        public uint WorldVersion
        {
            get { return (uint)GetValue(WorldVersionProperty); }
            set { SetValue(WorldVersionProperty, value); }
        }

        /// <summary>
        /// When true, tiles/walls/items/NPCs exceeding the target version's limits are preserved.
        /// </summary>
        public bool PreserveAll
        {
            get { return (bool)GetValue(PreserveAllProperty); }
            set { SetValue(PreserveAllProperty, value); }
        }

        public IEnumerable<string> SortedVersions =>
            WorldConfiguration.SaveConfiguration.GameVersionToSaveVersion.Keys
                .OrderByDescending(v => v, DottedVersionComparer.Instance);

        [ReactiveCommand]
        private void SaveAsVersion(string gameVersion)
        {
            try
            {
                var data = WorldConfiguration.SaveConfiguration.GetDataForGameVersion(gameVersion);
                WorldVersion = (uint)data.SaveVersion;
                this.DialogResult = true;
                this.Close();
            }
            catch
            {
                WorldVersion = WorldConfiguration.CompatibleVersion;
                this.DialogResult = false;
                this.Close();
            }
        }

    }
}
