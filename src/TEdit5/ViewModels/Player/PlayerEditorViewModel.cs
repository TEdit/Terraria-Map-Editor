using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Player;

namespace TEdit5.ViewModels.Player;

public sealed partial class PlayerEditorViewModel : ReactiveObject
{
    private byte[] _loadedHash;
    private int _loadoutIndex;
    private int _bankIndex;
    [Reactive] private bool _isModified;
    [Reactive] private string _status;
    [Reactive] private PlayerItem? _clipboard;
    internal (PlayerItem Item, PlayerItem Dye)? EquipmentClipboard { get; set; }
    public static string BuffFormat => Language.ResourceManager.GetString("player_buff_format", Language.Culture)!;
    [Reactive] private PlayerSlotsViewModel _equipment;
    [Reactive] private PlayerSlotsViewModel _bank;

    public PlayerCharacter Player { get; }
    public AppearanceChoice[] HairStyles { get; } = Enumerable.Range(0, PlayerConstants.MaxHairStyles)
        .Select(i => new AppearanceChoice(i, $"{Language.player_editor_hair} {i}", true)).ToArray();
    public AppearanceChoice[] SkinVariants { get; } = Enumerable.Range(0, 10)
        .Select(i => new AppearanceChoice(i, Language.ResourceManager.GetString($"player_skin_{i}", Language.Culture)
            ?? $"{Language.player_editor_skin} {i}", false)).ToArray();
    private bool _showArmorPreview = true;
    public bool ShowArmorPreview
    {
        get => _showArmorPreview;
        set
        {
            if (_showArmorPreview == value) return;
            this.RaiseAndSetIfChanged(ref _showArmorPreview, value);
            RefreshPortrait();
        }
    }
    internal event Action? PortraitChanged;
    internal void RefreshPortrait() => PortraitChanged?.Invoke();
    public PlayerColor[] Colors { get; }
    [Reactive] private PlayerBuff _selectedBuff;
    public string FilePath { get; private set; }
    public string FileDisplayName => Path.GetFileNameWithoutExtension(FilePath);
    public PlayerSlotsViewModel Inventory { get; }
    public IReadOnlyList<ItemChoice> Items { get; }
    public IReadOnlyList<ItemChoice> Heads { get; }
    public IReadOnlyList<ItemChoice> Bodies { get; }
    public IReadOnlyList<ItemChoice> Legs { get; }
    public IReadOnlyList<ItemChoice> Accessories { get; }
    public IReadOnlyList<ItemChoice> Dyes { get; }
    public IReadOnlyList<PrefixChoice> Prefixes { get; }
    public IReadOnlyList<ResearchEntry> Research { get; }
    public string ResearchTotal => string.Format(Language.player_journey_total_researched, Research.Count);
    public int[] Loadouts { get; } = Enumerable.Range(1, PlayerConstants.MaxLoadouts).ToArray();


    public int LoadoutIndex
    {
        get => _loadoutIndex;
        set
        {
            if (value == _loadoutIndex || value < 0 || value >= Loadouts.Length) return;
            this.RaiseAndSetIfChanged(ref _loadoutIndex, value);
            Equipment = PlayerSlotsViewModel.Equipment(this, value);
            RefreshPortrait();
        }
    }

    public int BankIndex
    {
        get => _bankIndex;
        set
        {
            if (value == _bankIndex || value < 0 || value >= 4) return;
            this.RaiseAndSetIfChanged(ref _bankIndex, value);
            Bank = CreateBank(value);
        }
    }

    public static PlayerEditorViewModel Load(string path)
    {
        using var input = File.OpenRead(path);
        return new PlayerEditorViewModel(PlayerFile.Load(path), path, SHA256.HashData(input));
    }

    private PlayerEditorViewModel(PlayerCharacter player, string path, byte[] hash)
    {
        _loadedHash = hash;
        Player = player;
        _selectedBuff = player.Buffs[0];
        var appearance = player.Appearance;
        Colors =
        [
            new(Language.player_editor_hair_color, appearance.HairColor, value => appearance.HairColor = value),
            new(Language.player_editor_skin_color, appearance.SkinColor, value => appearance.SkinColor = value),
            new(Language.player_editor_eye_color, appearance.EyeColor, value => appearance.EyeColor = value),
            new(Language.player_editor_shirt_color, appearance.ShirtColor, value => appearance.ShirtColor = value),
            new(Language.player_editor_undershirt_color, appearance.UnderShirtColor, value => appearance.UnderShirtColor = value),
            new(Language.player_editor_pants_color, appearance.PantsColor, value => appearance.PantsColor = value),
            new(Language.player_editor_shoe_color, appearance.ShoeColor, value => appearance.ShoeColor = value)
        ];
        FilePath = Path.GetFullPath(path);
        _status = string.Format(Language.player_editor_status_loaded, player.Name);
        _loadoutIndex = player.CurrentLoadoutIndex;
        _equipment = PlayerSlotsViewModel.Equipment(this, _loadoutIndex);
        Inventory = PlayerSlotsViewModel.Storage(this, player.Inventory, player.Version >= 114);
        _bank = CreateBank(0);
        Items = WorldConfiguration.ItemProperties.Where(i => i.Id > 0)
            .Select(i => new ItemChoice(i.Id, i.LocalizedName)).OrderBy(i => i.Name).ToArray();
        Heads = Items.Where(item => WorldConfiguration.ArmorHeadItems.ContainsKey(item.Id)).ToArray();
        Bodies = Items.Where(item => WorldConfiguration.ArmorBodyItems.ContainsKey(item.Id)).ToArray();
        Legs = Items.Where(item => WorldConfiguration.ArmorLegsItems.ContainsKey(item.Id)).ToArray();
        Accessories = Items.Where(item => WorldConfiguration.AccessoryItems.ContainsKey(item.Id)).ToArray();
        Dyes = Items.Where(item => WorldConfiguration.DyeItems.ContainsKey(item.Id)).ToArray();
        Prefixes = WorldConfiguration.ItemPrefix.Keys.Append((byte)0).Distinct().Order()
            .Select(id => new PrefixChoice(id, id == 0 ? Language.common_none : WorldConfiguration.ItemPrefix[id])).ToArray();
        Research = player.CreativeSacrifices.OrderBy(p => p.Key)
            .Select(p => new ResearchEntry(p.Key, p.Value)).ToArray();

        player.PropertyChanged += OnChanged;
        player.Appearance.PropertyChanged += OnChanged;
        foreach (var buff in player.Buffs) buff.PropertyChanged += OnChanged;
        foreach (var group in new[] { player.Inventory, player.Armor, player.Dye, player.MiscEquips,
                     player.MiscDyes, player.Bank1, player.Bank2, player.Bank3, player.Bank4 })
            foreach (var item in group) item.PropertyChanged += OnChanged;
        foreach (var loadout in player.Loadouts)
            foreach (var item in loadout.Armor.Concat(loadout.Dye)) item.PropertyChanged += OnChanged;
    }

    private PlayerSlotsViewModel CreateBank(int index) => PlayerSlotsViewModel.Storage(this, index switch
    {
        0 => Player.Bank1, 1 => Player.Bank2, 2 => Player.Bank3, _ => Player.Bank4
    }, index == 3 && Player.Version >= 255);

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is PlayerAppearance || sender is PlayerItem item && e.PropertyName == nameof(PlayerItem.NetId)
            && Equipment.Slots.Take(6).Any(s => s.Item == item || s.Dye == item))
            RefreshPortrait();

        // The serializer updates LastSaveTime. PlayerItem also notifies its labels on unchanged input.
        if (e.PropertyName is not (nameof(PlayerCharacter.LastSaveTime) or nameof(PlayerItem.PrefixName))
            && !(sender is PlayerItem && e.PropertyName == nameof(PlayerItem.Name)))
            IsModified = true;
    }

    public void SaveCopy(string path)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path) || string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
            throw new IOException(Language.ResourceManager.GetString("player_editor_file_exists"));

        Write(path, backup: null);
    }

    // Recheck the exact version that was shown to the user, including for Save As.
    // A deleted file must stay absent until the no-overwrite move completes.
    internal async Task<bool> SaveWithConfirmationAsync(string path, Func<string, string, Task<bool>> confirm)
    {
        path = Path.GetFullPath(path);
        bool current = string.Equals(path, FilePath, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        var expected = File.Exists(path) ? SHA256.HashData(File.ReadAllBytes(path)) : null;
        if (current && (expected == null || !CryptographicOperations.FixedTimeEquals(_loadedHash, expected)))
        {
            if (!await confirm(Language.dialog_player_modified_title, string.Format(Language.dialog_player_modified_prompt, path)))
                return false;
        }
        else if (expected != null)
        {
            var message = Language.ResourceManager.GetString("player_editor_confirm_save", Language.Culture)!;
            if (!await confirm(Language.player_editor_save, string.Format(message, path))) return false;
        }

        if (expected == null) Write(path, backup: null);
        else ReplaceWithBackup(path, expected);
        return true;
    }

    public string Save() => ReplaceWithBackup(FilePath, _loadedHash);

    private string ReplaceWithBackup(string path, byte[] expected)
    {
        var backup = path + ".bak";
        if (File.Exists(backup)) backup = $"{path}.{Guid.NewGuid():N}.bak";
        Write(path, backup, expected);
        return backup;
    }

    private void Write(string path, string? backup, byte[]? expected = null)
    {
        // The path overload is encrypted. Verify that its result can be read before publishing it.
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        try
        {
            PlayerFile.Save(temp, Player);
            var restored = PlayerFile.Load(temp);
            if (restored.Name != Player.Name || restored.Version != Player.Version ||
                restored.FileRevision != Player.FileRevision + 1 && Player.Version >= 135)
                throw new InvalidDataException(Language.common_error);
            var hash = SHA256.HashData(File.ReadAllBytes(temp));
            if (backup == null)
                File.Move(temp, path, overwrite: false);
            else
            {
                if (expected == null || !File.Exists(path) ||
                    !CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(File.ReadAllBytes(path))))
                    throw new IOException(Language.player_editor_save_canceled);
                File.Replace(temp, path, backup);
            }
            _loadedHash = hash;
            Player.FileRevision = restored.FileRevision;
        }
        finally
        {
            File.Delete(temp);
        }

        FilePath = path;
        this.RaisePropertyChanged(nameof(FilePath));
        this.RaisePropertyChanged(nameof(FileDisplayName));
        IsModified = false;
        Status = string.Format(Language.player_editor_status_saved, Player.Name);
    }
}

public sealed record AppearanceChoice(int Index, string Name, bool IsHair);

public sealed record ResearchEntry(string Name, int Count);

public sealed record PrefixChoice(byte Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record ItemChoice(int Id, string Name)
{
    public override string ToString() => $"{Name} ({Id})";
}
