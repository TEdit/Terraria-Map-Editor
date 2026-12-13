using System;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.ViewModel;

/// <summary>
/// Editable frame entry in the sprite sheet editor.
/// Wraps FrameProperty data for two-way binding.
/// </summary>
public partial class EditableFrame : ReactiveObject
{
    // Frame names are persisted to shareable override JSON, so defaults stay invariant (not localized).
    [Reactive] private string _name = "Default";
    [Reactive] private string? _variety;
    [Reactive] private short _uvX;
    [Reactive] private short _uvY;
    [Reactive] private short _sizeX = 1;
    [Reactive] private short _sizeY = 1;
    [Reactive] private FrameAnchor _anchor = FrameAnchor.None;
    [Reactive] private bool _isSelected;

    private string? _loadedLocalizedName;
    private string? _loadedName;
    private string? _loadedVariety;

    public EditableFrame()
    {
        // The displayed name tracks edits: once Name/Variety change, the loaded localized name no longer applies.
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(Name) or nameof(Variety))
                this.RaisePropertyChanged(nameof(LocalizedName));
        };
    }

    /// <summary>
    /// Localized display name for the frame (resolves base name / item / style). Not persisted.
    /// Falls back to <see cref="Name"/> for new frames or after the name or variety is edited.
    /// </summary>
    public string LocalizedName
    {
        get => !string.IsNullOrEmpty(_loadedLocalizedName) && Name == _loadedName && Variety == _loadedVariety
            ? _loadedLocalizedName!
            : Name;
        set
        {
            _loadedLocalizedName = value;
            _loadedName = Name;
            _loadedVariety = Variety;
            this.RaisePropertyChanged();
        }
    }

    /// <summary>Pixel X position on texture.</summary>
    public int PixelX { get; set; }
    /// <summary>Pixel Y position on texture.</summary>
    public int PixelY { get; set; }
    /// <summary>Pixel width on texture.</summary>
    public int PixelWidth { get; set; }
    /// <summary>Pixel height on texture.</summary>
    public int PixelHeight { get; set; }

    public static EditableFrame FromFrameProperty(FrameProperty fp, TileProperty tile, Vector2Short textureGrid, Vector2Short frameGap, Vector2Short defaultSize)
    {
        var size = (fp.Size.X > 0 && fp.Size.Y > 0) ? fp.Size : defaultSize;
        var ef = new EditableFrame
        {
            Name = fp.Name,
            Variety = fp.Variety,
            LocalizedName = WorldConfiguration.GetLocalizedFrameName(tile, fp),
            UvX = fp.UV.X,
            UvY = fp.UV.Y,
            SizeX = size.X,
            SizeY = size.Y,
            Anchor = fp.Anchor,
        };

        // Calculate pixel position from UV and grid
        ef.PixelX = fp.UV.X;
        ef.PixelY = fp.UV.Y;
        ef.PixelWidth = size.X * textureGrid.X + (size.X - 1) * frameGap.X;
        ef.PixelHeight = size.Y * textureGrid.Y + (size.Y - 1) * frameGap.Y;

        return ef;
    }

    public FrameProperty ToFrameProperty() => new()
    {
        Name = Name,
        Variety = Variety,
        UV = new Vector2Short(UvX, UvY),
        Size = new Vector2Short(SizeX, SizeY),
        Anchor = Anchor,
    };
}
