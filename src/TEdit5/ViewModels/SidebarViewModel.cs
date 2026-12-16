using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.ViewModel;
using TEdit5.Services;

namespace TEdit5.ViewModels;

public class SidebarViewModel(EditorPreferences preferences)
{
    public EditorPreferences Preferences { get; } = preferences;
    public SidebarTab Selected { get; private set; } = SidebarTab.WorldProperties;
    public bool IsCollapsed { get; private set; }
    public bool Picking { get; private set; }
    public DocumentViewModel? Document { get; private set; }
    public event Action? Changed;
    public IEnumerable<SidebarDefinition> Panels => SidebarDefinition.Ordered(Preferences.PanelOrder);
    public IEnumerable<SidebarDefinition> Shortcuts => Panels.Where(panel =>
        Available(panel.Id) && !Preferences.Hidden.Contains(panel.Id));

    public bool Available(SidebarTab id) => id switch
    {
        SidebarTab.NbtExplorer => Document?.World.TwldData != null,
        // Player files need AES, and scripts need a second thread that can interrupt them. Browsers provide neither.
        SidebarTab.PlayerEditor => Preferences.EnablePlayerEditor && !OperatingSystem.IsBrowser(),
        SidebarTab.Scripting => !OperatingSystem.IsBrowser(),
        _ => Enum.IsDefined(id)
    };

    public void SetWorld(DocumentViewModel? document)
    {
        Document = document;
        if (!Available(Selected)) Selected = SidebarTab.WorldProperties;
        Changed?.Invoke();
    }

    public void Open(SidebarTab id)
    {
        if (!Available(id)) return;
        Selected = id;
        IsCollapsed = Picking = false;
        Changed?.Invoke();
    }

    public void Click(SidebarTab id)
    {
        if (Selected != id || Picking || IsCollapsed) Open(id);
        else
        {
            IsCollapsed = true;
            Changed?.Invoke();
        }
    }

    public void TogglePicker()
    {
        IsCollapsed = false;
        Picking = !Picking;
        Changed?.Invoke();
    }

    public void Show(SidebarTab id, bool visible)
    {
        if (!SidebarDefinition.CanHide(id)) return;
        if (visible) Preferences.Hidden.Remove(id);
        else Preferences.Hidden.Add(id);
        Changed?.Invoke();
    }

    public void Move(SidebarTab id, int target)
    {
        var order = Panels.Select(panel => panel.Id).ToList();
        if (target < 0 || target >= order.Count || !order.Remove(id)) return;
        order.Insert(target, id);
        Preferences.PanelOrder = order.ToArray();
        Changed?.Invoke();
    }

    public void Reset()
    {
        Preferences.PanelOrder = [];
        Changed?.Invoke();
    }
}
