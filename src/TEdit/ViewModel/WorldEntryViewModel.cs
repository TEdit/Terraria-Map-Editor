using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Terraria;
using TEdit.Common;

namespace TEdit.ViewModel;

/// <summary>
/// Represents a single world file entry in the World Explorer grid.
/// </summary>
[IReactiveObject]
public partial class WorldEntryViewModel : IComparable<WorldEntryViewModel>
{
    public WorldEntryViewModel(WorldHeaderInfo header, bool isPinned = false, bool isRecent = false,
        bool isCloudSave = false, string cloudUserId = null)
    {
        Title = header.Title;
        FilePath = header.FilePath;
        Version = header.Version;
        TilesWide = header.TilesWide;
        TilesHigh = header.TilesHigh;
        LastModified = header.LastSave;
        FileSizeBytes = header.FileSizeBytes;
        IsFavorite = header.IsFavorite;
        IsTModLoader = header.IsTModLoader;
        IsCrimson = header.IsCrimson;
        GameMode = header.GameMode;
        IsHardMode = header.IsHardMode;
        Seed = header.Seed;
        FileName = Path.GetFileName(header.FilePath);
        SizeCategory = header.SizeCategory;
        EvilBiome = header.EvilBiome;
        GameModeText = header.GameModeText;
        TerrariaVersionText = header.TerrariaVersionText;
        IsCorrupt = header.IsCorrupt;
        CorruptReason = header.CorruptReason;
        IsPinned = isPinned;
        IsRecent = isRecent;
        IsMissing = false;
        IsCloudSave = isCloudSave;
        CloudUserId = cloudUserId;
        IsLoaded = true;
        Backups.CollectionChanged += OnBackupsChanged;
    }

    /// <summary>
    /// Creates a lightweight placeholder entry from file metadata only (no binary I/O).
    /// Header-derived properties will be populated later via <see cref="Hydrate"/>.
    /// </summary>
    public WorldEntryViewModel(FileInfo fi, bool isPinned = false, bool isRecent = false,
        bool isCloudSave = false, string cloudUserId = null)
    {
        Title = Path.GetFileNameWithoutExtension(fi.Name);
        FilePath = fi.FullName;
        FileName = fi.Name;
        FileSizeBytes = fi.Length;
        LastModified = fi.LastWriteTimeUtc;
        IsPinned = isPinned;
        IsRecent = isRecent;
        IsMissing = false;
        IsCloudSave = isCloudSave;
        CloudUserId = cloudUserId;
        IsLoaded = false;
        Backups.CollectionChanged += OnBackupsChanged;
    }

    /// <summary>
    /// Creates a missing/placeholder entry for a world that no longer exists on disk
    /// (recent world or orphan backups).
    /// </summary>
    public WorldEntryViewModel(string filePath)
    {
        Title = Path.GetFileNameWithoutExtension(filePath);
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        IsMissing = true;
        IsRecent = true;
        IsLoaded = true;
        Backups.CollectionChanged += OnBackupsChanged;
    }

    /// <summary>
    /// Creates a placeholder entry for orphan backups (world file missing, not a recent world).
    /// </summary>
    public WorldEntryViewModel(string worldName, bool isMissing)
    {
        Title = worldName;
        FilePath = "";
        FileName = "";
        IsMissing = isMissing;
        IsLoaded = true;
        Backups.CollectionChanged += OnBackupsChanged;
    }

    /// <summary>
    /// Updates all header-derived properties from a successfully read header.
    /// Must be called on the UI thread.
    /// </summary>
    public void Hydrate(WorldHeaderInfo header)
    {
        Title = header.Title;
        Version = header.Version;
        TilesWide = header.TilesWide;
        TilesHigh = header.TilesHigh;
        LastModified = header.LastSave;
        FileSizeBytes = header.FileSizeBytes;
        IsFavorite = header.IsFavorite;
        IsTModLoader = header.IsTModLoader;
        IsCrimson = header.IsCrimson;
        GameMode = header.GameMode;
        IsHardMode = header.IsHardMode;
        Seed = header.Seed;
        SizeCategory = header.SizeCategory;
        EvilBiome = header.EvilBiome;
        GameModeText = header.GameModeText;
        TerrariaVersionText = header.TerrariaVersionText;
        IsCorrupt = header.IsCorrupt;
        CorruptReason = header.CorruptReason;
        IsLoaded = true;

        // Raise change notifications for computed properties
        this.RaisePropertyChanged(nameof(DimensionText));
        this.RaisePropertyChanged(nameof(VersionText));
        this.RaisePropertyChanged(nameof(SizeText));
        this.RaisePropertyChanged(nameof(CloudLabel));
    }

    [Reactive]
    private string _title;
    public string FilePath { get; }
    [Reactive]
    private uint _version;
    [Reactive]
    private int _tilesWide;
    [Reactive]
    private int _tilesHigh;
    [Reactive]
    private DateTime _lastModified;
    [Reactive]
    private long _fileSizeBytes;
    [Reactive]
    private bool _isFavorite;
    [Reactive]
    private bool _isTModLoader;
    [Reactive]
    private bool _isCrimson;
    [Reactive]
    private int _gameMode;
    [Reactive]
    private bool _isHardMode;
    [Reactive]
    private string _seed;
    public string FileName { get; }
    [Reactive]
    private string _sizeCategory;
    [Reactive]
    private string _evilBiome;
    [Reactive]
    private string _gameModeText;
    [Reactive]
    private string _terrariaVersionText;
    public bool IsRecent { get; }
    public bool IsMissing { get; }
    [Reactive]
    private bool _isCorrupt;
    [Reactive]
    private string _corruptReason;
    public bool IsCloudSave { get; }
    public string CloudUserId { get; }

    [Reactive]
    private bool _isLoaded;

    [Reactive]
    private bool _isPinned;

    [Reactive]
    private bool _isExpanded;

    public ObservableCollection<BackupEntryViewModel> Backups { get; } = [];

    public bool HasBackups => Backups.Count > 0;

    public string BackupSummary
    {
        get
        {
            int backups = Backups.Count(e => !e.IsAutosave);
            int autosaves = Backups.Count(e => e.IsAutosave);
            var parts = new System.Collections.Generic.List<string>();
            if (backups > 0) parts.Add($"{backups} backup{(backups != 1 ? "s" : "")}");
            if (autosaves > 0) parts.Add($"{autosaves} autosave{(autosaves != 1 ? "s" : "")}");
            return string.Join(", ", parts);
        }
    }

    private void OnBackupsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        this.RaisePropertyChanged(nameof(HasBackups));
        this.RaisePropertyChanged(nameof(BackupSummary));
        this.RaisePropertyChanged(nameof(HasAnyBackup));
        this.RaisePropertyChanged(nameof(HasBakFile));
    }

    /// <summary>
    /// Whether the standard Terraria .bak file exists for this world (e.g. WorldName.wld.bak).
    /// </summary>
    public bool HasBakFile => !IsMissing && !string.IsNullOrEmpty(FilePath) && File.Exists(FilePath + ".bak");

    /// <summary>
    /// True if at least the Terraria .bak or a TEdit backup exists.
    /// </summary>
    public bool HasAnyBackup => HasBakFile || HasBackups;

    public void RefreshBackupState()
    {
        this.RaisePropertyChanged(nameof(HasBakFile));
        this.RaisePropertyChanged(nameof(HasAnyBackup));
    }

    public string? CustomSourceLabel { get; set; }
    public string? CustomDisplayPath { get; set; }
    public string DisplayPath => string.IsNullOrEmpty(CustomDisplayPath) ? FilePath : CustomDisplayPath;

    public string CloudLabel => !IsCloudSave ? "" : string.IsNullOrEmpty(CloudUserId)
        ? Properties.Language.ResourceManager.GetString("world_explorer_cloud", Properties.Language.Culture)
        : string.Format(Properties.Language.ResourceManager.GetString("world_explorer_cloud_user", Properties.Language.Culture), CloudUserId);
    public string SourceLabel => !string.IsNullOrEmpty(CustomSourceLabel) ? CustomSourceLabel
        : IsCloudSave ? CloudLabel
        : IsRecent && !IsMissing
            ? Properties.Language.ResourceManager.GetString("world_explorer_recent", Properties.Language.Culture) : "";

    public string LocalizedSizeCategory => SizeCategory switch
    {
        "Small" => Properties.Language.world_size_small,
        "Medium" => Properties.Language.world_size_medium,
        "Large" => Properties.Language.world_size_large,
        _ => Properties.Language.world_size_custom
    };

    public string DimensionText => IsMissing ? "" : IsLoaded ? $"{TilesWide}x{TilesHigh} - {LocalizedSizeCategory}" : "";
    public string VersionText => IsMissing ? "" : IsLoaded ? TerrariaVersionText ?? $"v{Version}" : "";
    public string SizeText => IsMissing ? "" : FilePathUtility.FormatFileSize(FileSizeBytes);

    public string LastModifiedText
    {
        get
        {
            if (IsMissing) return Properties.Language.world_explorer_modified_missing;
            var elapsed = DateTime.UtcNow - LastModified;
            if (elapsed.TotalMinutes < 1) return Properties.Language.world_explorer_modified_just_now;
            if (elapsed.TotalHours < 1) return string.Format(Properties.Language.world_explorer_modified_minutes_ago, (int)elapsed.TotalMinutes);
            if (elapsed.TotalDays < 1) return string.Format(Properties.Language.world_explorer_modified_hours_ago, (int)elapsed.TotalHours);
            if (elapsed.TotalDays < 30) return string.Format(Properties.Language.world_explorer_modified_days_ago, (int)elapsed.TotalDays);
            return LastModified.ToLocalTime().ToString("yyyy-MM-dd");
        }
    }

    public int CompareTo(WorldEntryViewModel other)
    {
        if (other == null) return -1;
        // Favorites first
        if (IsFavorite != other.IsFavorite) return IsFavorite ? -1 : 1;
        // Missing last
        if (IsMissing != other.IsMissing) return IsMissing ? 1 : -1;
        // Then by most recent
        return other.LastModified.CompareTo(LastModified);
    }
}
