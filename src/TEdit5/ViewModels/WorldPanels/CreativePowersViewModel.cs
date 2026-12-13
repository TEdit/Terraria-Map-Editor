using System;
using TEdit.Terraria;
using TEdit.Utility;

namespace TEdit5.ViewModels.WorldPanels;

public sealed partial class CreativePowersViewModel : ReactiveObject
{
    private readonly World _world;
    private readonly Action _modified;
    public bool CanSave => _world.Version >= 220;

    [Reactive] private bool _timeFrozen;
    [Reactive] private bool _rainFrozen;
    [Reactive] private bool _windFrozen;
    [Reactive] private bool _biomeSpreadFrozen;
    [Reactive] private bool _enableDifficulty;
    [Reactive] private bool _enableTimeSpeed;

    private float _difficulty, _timeSpeed;
    public float Difficulty
    {
        get => _difficulty;
        set
        {
            this.RaiseAndSetIfChanged(ref _difficulty, value);
            this.RaisePropertyChanged(nameof(DifficultyMultiplier));
        }
    }
    public float TimeSpeed
    {
        get => _timeSpeed;
        set
        {
            this.RaiseAndSetIfChanged(ref _timeSpeed, value);
            this.RaisePropertyChanged(nameof(TimeMultiplier));
        }
    }

    public double DifficultyMultiplier => Math.Round(20 * (Difficulty > 0.33f
        ? Calc.Remap(Difficulty, 0.33f, 1f, 1f, 3f)
        : Calc.Remap(Difficulty, 0f, 0.33f, 0.5f, 1f))) / 20;
    public double TimeMultiplier => Math.Round(Calc.Remap(TimeSpeed, 0f, 1f, 1f, 24f));

    public CreativePowersViewModel(World world, Action modified)
    {
        _world = world;
        _modified = modified;
        Load();
    }

    public void Load()
    {
        var powers = _world.CreativePowers;
        var difficulty = powers.GetPowerFloat(CreativePowerId.setdifficulty);
        var speed = powers.GetPowerFloat(CreativePowerId.time_setspeed);
        Difficulty = difficulty ?? 0;
        EnableDifficulty = difficulty.HasValue;
        TimeSpeed = speed ?? 0;
        EnableTimeSpeed = speed.HasValue;
        TimeFrozen = powers.GetPowerBool(CreativePowerId.time_setfrozen) ?? false;
        RainFrozen = powers.GetPowerBool(CreativePowerId.rain_setfrozen) ?? false;
        WindFrozen = powers.GetPowerBool(CreativePowerId.wind_setfrozen) ?? false;
        BiomeSpreadFrozen = powers.GetPowerBool(CreativePowerId.biomespread_setfrozen) ?? false;
    }

    public void Save()
    {
        if (!CanSave) return;
        var powers = _world.CreativePowers;
        powers.SetPowerStateSafe(CreativePowerId.setdifficulty, value: EnableDifficulty ? Difficulty : null);
        powers.SetPowerStateSafe(CreativePowerId.time_setspeed, value: EnableTimeSpeed ? TimeSpeed : null);
        powers.SetPowerStateSafe(CreativePowerId.time_setfrozen, isEnabled: TimeFrozen);
        powers.SetPowerStateSafe(CreativePowerId.rain_setfrozen, isEnabled: RainFrozen);
        powers.SetPowerStateSafe(CreativePowerId.wind_setfrozen, isEnabled: WindFrozen);
        powers.SetPowerStateSafe(CreativePowerId.biomespread_setfrozen, isEnabled: BiomeSpreadFrozen);
        _modified();
        Load();
    }
}
