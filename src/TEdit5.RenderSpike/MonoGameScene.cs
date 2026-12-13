using System;
using Microsoft.Xna.Framework.Graphics;
using TEdit.View;
using TEdit5.Controls.WorldRenderEngine;

namespace TEdit5.RenderSpike;

internal sealed class MonoGameScene(bool split, string? images) : IDisposable
{
    private WorldTextures? _textures;
    private WorldRenderXna? _layers;
    private Texture2D? _atlas, _alternate;
    private SpriteBatch _batch = null!;

    public void Load(GraphicsDevice device, Scene scene)
    {
        _batch = new SpriteBatch(device, 2048);
        if (images != null)
        {
            _textures = new WorldTextures(device);
            _textures.Open(images);
            _textures.Preload();
            _layers = new WorldRenderXna(scene.World!, _textures, _batch);
            return;
        }

        _atlas = new Texture2D(device, Scene.AtlasSize, Scene.AtlasSize);
        _atlas.SetData(Scene.MakeAtlas());
        if (split)
        {
            _alternate = new Texture2D(device, Scene.AtlasSize, Scene.AtlasSize);
            _alternate.SetData(Scene.MakeAtlas());
        }
    }

    public void Draw(GraphicsDevice device, Scene scene, Camera camera, Measurement? measurement, string backend)
    {
        var vp = device.Viewport;
        measurement?.Begin();
        device.Clear(Scene.Background);
        var before = device.Metrics;
        if (_layers != null)
            _layers.Draw(camera.X, camera.Y, camera.Zoom);
        else
            scene.DrawSynthetic(_batch, _atlas!, _alternate ?? _atlas!, camera, vp.Width, vp.Height);
        var after = device.Metrics;
        measurement?.End(backend, vp.Width, vp.Height, (int)(after.SpriteCount - before.SpriteCount),
            (int)(after.DrawCount - before.DrawCount));
    }

    public void Dispose()
    {
        _atlas?.Dispose();
        _alternate?.Dispose();
        _layers?.Dispose();
        _textures?.Dispose();
        _batch?.Dispose();
    }
}
