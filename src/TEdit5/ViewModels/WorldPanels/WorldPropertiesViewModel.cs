using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TEdit.Helper;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;

namespace TEdit5.ViewModels.WorldPanels;

// Preserve byte and int identities for SelectedValue. Several background IDs are non-contiguous.
public sealed record WorldChoice(object Id, string Name)
{
    public BackgroundStyle? Background { get; init; }
    public int TreeTop { get; init; } = -1;
    public bool Underworld { get; init; }
    public override string ToString() => Name;
}

public sealed class TeamSpawn(string name, Vector2Int32Observable position, World world, Action modified)
{
    public string Name => name;
    public int MaxX => Math.Max(0, world.TilesWide - 1);
    public int MaxY => Math.Max(0, world.TilesHigh - 1);

    public int X
    {
        get => position.X;
        set
        {
            if (position.X == value || value < 0 || value > MaxX) return;
            position.X = value;
            modified();
        }
    }

    public int Y
    {
        get => position.Y;
        set
        {
            if (position.Y == value || value < 0 || value > MaxY) return;
            position.Y = value;
            modified();
        }
    }
}

public sealed class WorldPropertiesViewModel(World world, Action modified) : ReactiveObject
{
    public World World => world;
    public string SecondBoss => World.IsCrimson ? Language.tool_wp_boss_brainofcthulhu : Language.tool_wp_boss_eaterofworlds;
    public string WindMph => string.Format(Language.ResourceManager.GetString("wind_speed_mph_format", Language.Culture)!,
        (int)(World.WindSpeedSet * 50));
    // A two-way range control writes a coerced value back when its view first loads.
    // Preserve low layer heights in custom worlds while retaining the normal editor limits.
    public double MinimumGroundLevel { get; } = Math.Min(6, world.GroundLevel);
    public double MinimumRockLevel { get; } = Math.Min(12, world.RockLevel);
    public IEnumerable<TeamSpawn> TeamSpawns => World.TeamSpawns.Select((point, i) =>
        new TeamSpawn(i switch
        {
            0 => Language.player_stats_team_white,
            1 => Language.player_stats_team_red,
            2 => Language.player_stats_team_green,
            3 => Language.player_stats_team_blue,
            4 => Language.player_stats_team_yellow,
            5 => Language.player_stats_team_pink,
            _ => i.ToString()
        }, point, World, modified));

    public void Refresh(string? property = null)
    {
        if (property is null or nameof(World.Time) or nameof(World.DayTime))
        {
            this.RaisePropertyChanged(nameof(CycleTime));
            this.RaisePropertyChanged(nameof(Clock));
        }
        if (property is null or nameof(World.TempRainTime))
        {
            this.RaisePropertyChanged(nameof(RainSlider));
            this.RaisePropertyChanged(nameof(PermanentRain));
            this.RaisePropertyChanged(nameof(RainDuration));
        }
        if (property is null or nameof(World.TeamSpawns) or nameof(World.TeamBasedSpawnsSeed))
            this.RaisePropertyChanged(nameof(TeamSpawns));
        if (property is null or nameof(World.WindSpeedSet)) this.RaisePropertyChanged(nameof(WindMph));
        if (property is null or nameof(World.IsCrimson)) this.RaisePropertyChanged(nameof(SecondBoss));
    }

    // Terraria stores the offset from dawn or dusk. The full-cycle slider starts at 4:30 AM.
    private const int DayLength = 54000;
    private const int Dawn = 16200;
    public double CycleTime
    {
        get => World.Time + (World.DayTime ? 0 : DayLength);
        set
        {
            World.DayTime = value < DayLength;
            World.Time = World.DayTime ? value : value - DayLength;
        }
    }

    public string Clock
    {
        get => TimeOnly.MinValue.Add(TimeSpan.FromSeconds(CycleTime + Dawn)).ToString("t", CultureInfo.CurrentCulture);
        set
        {
            if (TimeOnly.TryParse(value, CultureInfo.CurrentCulture, out var time) ||
                TimeOnly.TryParse(value, CultureInfo.InvariantCulture, out time))
                CycleTime = (time.ToTimeSpan().TotalSeconds + 86400 - Dawn) % 86400;
            else
                this.RaisePropertyChanged();
        }
    }

    // WPF gives half of the slider to the first hour, with a logarithmic scale up to a year.
    private const int Hour = 216000;
    private const int Permanent = 5184000;
    private const int Year = 1892160000;
    public double RainSlider
    {
        get => World.TempRainTime <= Hour
            ? 50.0 * Math.Max(0, World.TempRainTime) / Hour
            : 50 + 50 * Math.Log(Math.Min(World.TempRainTime, Year) / (double)Hour, Year / Hour);
        set => World.TempRainTime = value switch
        {
            >= 99.25 => Year,
            <= 50 => (int)Math.Round(Hour * value / 50),
            _ => (int)Math.Round(Hour * Math.Pow(Year / Hour, (value - 50) / 50))
        };
    }

    public bool PermanentRain
    {
        get => World.TempRainTime == Permanent;
        set => World.TempRainTime = value ? Permanent : Year;
    }

    public string RainDuration => World.TempRainTime switch
    {
        Permanent => Language.tool_wp_rain_duration_permanent,
        Year => Language.tool_wp_rain_duration_one_year,
        <= 0 => string.Format(Language.tool_wp_rain_duration_minutes, 0),
        < 3600 => string.Format(Language.tool_wp_rain_duration_seconds, World.TempRainTime / 60.0),
        < Hour => string.Format(Language.tool_wp_rain_duration_minutes, World.TempRainTime / 3600.0),
        < Permanent => string.Format(Language.tool_wp_rain_duration_hours, World.TempRainTime / (double)Hour),
        _ => string.Format(Language.tool_wp_rain_duration_days, World.TempRainTime / (double)Permanent)
    };

    public WorldChoice[] InvasionTypeList { get; } =
    [
        new(0, Language.common_none),
        new(1, Language.world_invasion_goblin),
        new(2, Language.tool_wp_invasion_frostlegion),
        new(3, Language.tool_wp_invasion_pirateinvasion),
        new(4, Language.tool_wp_invasion_martianmadness),
    ];

    public WorldChoice[] MoonTypeList { get; } =
    [
        new((byte)0, Language.world_moon_grey),
        new((byte)1, Language.world_moon_brown),
        new((byte)2, Language.world_moon_ringed),
        new((byte)3, Language.world_moon_blue_marble),
        new((byte)4, Language.world_moon_white_ice),
        new((byte)5, Language.world_moon_green_gas),
        new((byte)6, Language.world_moon_pink),
        new((byte)7, Language.world_moon_orange_venus),
        new((byte)8, Language.world_moon_triple_purple),
    ];

    public WorldChoice[] GameModeList { get; } =
    [
        new(0, Language.player_difficulty_classic),
        new(1, Language.world_gamemode_expert),
        new(2, Language.world_gamemode_master),
        new(3, Language.player_difficulty_journey),
    ];

    public WorldChoice[] OreTierCobaltList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(107, Language.plugin_ore_cobalt),
        new(221, Language.plugin_ore_palladium),
    ];

    public WorldChoice[] OreTierMythrilList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(108, Language.plugin_ore_mythril),
        new(222, Language.plugin_ore_orichalcum),
    ];

    public WorldChoice[] OreTierAdamantiteList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(111, Language.plugin_ore_adamantite),
        new(223, Language.plugin_ore_titanium),
    ];

    public WorldChoice[] OreTierCopperList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(7, Language.plugin_ore_copper),
        new(166, Language.plugin_ore_tin),
    ];

    public WorldChoice[] OreTierIronList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(6, Language.plugin_ore_iron),
        new(167, Language.plugin_ore_lead),
    ];

    public WorldChoice[] OreTierSilverList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(9, Language.plugin_ore_silver),
        new(168, Language.plugin_ore_tungsten),
    ];

    public WorldChoice[] OreTierGoldList { get; } =
    [
        new(-1, Language.common_not_determined),
        new(8, Language.plugin_ore_gold),
        new(169, Language.plugin_ore_platinum),
    ];

    public WorldChoice[] AnglerQuests { get; } = WorldConfiguration.AnglerQuests
        .Select(q => new WorldChoice(q.QuestId, q.LocalizedName)).ToArray();

    private static WorldChoice[] Styles(IEnumerable<BackgroundStyle> options, bool useByte = false,
        Func<int, int>? tree = null, bool treeOnly = false, bool underworld = false) =>
        options.Select(s => new WorldChoice(useByte ? (object)(byte)s.Id : s.Id, BackgroundNameLocalizer.Get(s))
        {
            Background = treeOnly ? null : s,
            TreeTop = treeOnly ? s.GetPreviewTextureIndex() : tree?.Invoke(s.Id) ?? -1,
            Underworld = underworld
        }).ToArray();

    public WorldChoice[] TreeStyles { get; } = Styles(WorldConfiguration.BackgroundStyles.TreeStyles, treeOnly: true);
    public WorldChoice[] CaveBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.CaveBackgrounds);
    public WorldChoice[] IceBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.IceBackgrounds);
    public WorldChoice[] JungleUndergroundBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.JungleUndergroundBackgrounds);
    public WorldChoice[] HellBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.HellBackgrounds);
    public WorldChoice[] ForestBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.ForestBackgrounds, useByte: true);
    public WorldChoice[] CorruptionBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.CorruptionBackgrounds, useByte: true, tree: _ => 1);
    public WorldChoice[] JungleBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.JungleBackgrounds, useByte: true, tree: id => id == 1 ? 11 : 2);
    public WorldChoice[] SnowBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.SnowBackgrounds, useByte: true,
        tree: id => id switch { 0 => 12, 2 or 3 or 4 or 32 or 42 => 16, _ => 4 });
    public WorldChoice[] HallowBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.HallowBackgrounds, useByte: true, tree: _ => 3);
    public WorldChoice[] CrimsonBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.CrimsonBackgrounds, useByte: true, tree: _ => 5);
    public WorldChoice[] DesertBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.DesertBackgrounds, useByte: true);
    public WorldChoice[] OceanBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.OceanBackgrounds, useByte: true);
    public WorldChoice[] MushroomBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.MushroomBackgrounds, useByte: true, tree: _ => 14);
    public WorldChoice[] UnderworldBackgrounds { get; } = Styles(WorldConfiguration.BackgroundStyles.UnderworldBackgrounds, useByte: true, underworld: true);
}
