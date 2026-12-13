using System;
using Avalonia.Controls;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Views.WorldPanels;

public static class WorldPanelFactory
{
    public static Control Create(SidebarTab id, DocumentViewModel document) => id switch
    {
        SidebarTab.WorldProperties => new WorldPropertiesPanel
        {
            DataContext = new WorldPropertiesViewModel(document.World, document.MarkModified)
        },
        SidebarTab.Npc => new NpcPanel
        {
            DataContext = new NpcPanelViewModel(document.World, document.MarkModified, document.RequestFocus,
                () => document.CanFocus, document.ToolSelection)
        },
        SidebarTab.Creative => new CreativePowersPanel
        {
            DataContext = new CreativePowersViewModel(document.World, document.MarkModified)
        },
        SidebarTab.Bestiary => new BestiaryPanel
        {
            DataContext = new BestiaryViewModel(document.World, document.MarkModified)
        },
        SidebarTab.Banners => new BannersPanel
        {
            DataContext = new BannersViewModel(document.World, document.MarkModified)
        },
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
}
