using Microsoft.Xna.Framework;

namespace TEdit.Editor.Plugins;

public static class PerlinNoiseVectors
{
    public static float Noise(this PerlinNoise noise, Vector2 value) => noise.Noise(value.X, value.Y);
    public static float Noise(this PerlinNoise noise, Vector3 value) => noise.Noise(value.X, value.Y, value.Z);
}
