using System;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;

namespace TEdit5.ViewModels.WorldPanels;

public sealed class NewWorldViewModel : ReactiveObject
{
    public World Draft { get; } = WorldGenerator.CreateDraft([
        Language.newworld_cave_preset_normal, Language.newworld_cave_preset_large,
        Language.newworld_cave_preset_labyrinth
    ]);

    public int Preset
    {
        get => Draft.CavePresetIndex;
        set
        {
            if (value < 0 || value >= Draft.CavePresets.Count || value == Preset) return;
            Draft.CavePresetIndex = value;
            WorldGenerator.ApplyCavePreset(Draft);
            this.RaisePropertyChanged();
        }
    }

    // The generator writes to World. Keep its worker separate from the dialog's live bindings.
    public Task<World> CreateAsync(IProgress<int>? progress, CancellationToken token)
    {
        var target = WorldGenerator.CreateDraft(Draft.CavePresets);
        target.Title = Draft.Title;
        target.WorldId = Draft.WorldId;
        target.TilesWide = Draft.TilesWide;
        target.TilesHigh = Draft.TilesHigh;
        target.GroundLevel = Draft.GroundLevel;
        target.RockLevel = Draft.RockLevel;
        target.HillSize = Draft.HillSize;
        target.GenerateOres = Draft.GenerateOres;
        target.GenerateGrass = Draft.GenerateGrass;
        target.GenerateWalls = Draft.GenerateWalls;
        target.GenerateCaves = Draft.GenerateCaves;
        target.SurfaceCaves = Draft.SurfaceCaves;
        target.CaveNoise = Draft.CaveNoise;
        target.CaveMultiplier = Draft.CaveMultiplier;
        target.CaveDensity = Draft.CaveDensity;
        target.GenerateUnderworld = Draft.GenerateUnderworld;
        target.GenerateAsh = Draft.GenerateAsh;
        target.GenerateLava = Draft.GenerateLava;
        target.UnderworldRoofNoise = Draft.UnderworldRoofNoise;
        target.UnderworldFloorNoise = Draft.UnderworldFloorNoise;
        target.UnderworldLavaNoise = Draft.UnderworldLavaNoise;

        int last = -1;
        var generator = new WorldGenerator((value, _) =>
        {
            if (last == value) return;
            last = value;
            progress?.Report(value);
        }, token);
        return Task.Run(() => generator.Generate(target), token);
    }
}
