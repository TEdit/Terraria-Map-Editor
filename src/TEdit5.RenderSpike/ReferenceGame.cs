using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using TEdit.Properties;

namespace TEdit5.RenderSpike;

// Standalone window to establish a real MonoGame reference without a bitmap bridge.
internal sealed class ReferenceGame : Game
{
    private const string Backend = "DesktopGL";
    private readonly GraphicsDeviceManager _graphics;
    private readonly Measurement _measurement = new();
    private readonly Scene _scene;
    private readonly MonoGameScene _renderer;

    public ReferenceGame(Scene scene, bool split, string? images)
    {
        _scene = scene;
        _renderer = new MonoGameScene(split, images);
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Scene.Width,
            PreferredBackBufferHeight = Scene.Height,
            SynchronizeWithVerticalRetrace = true
        };
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        Window.Title = string.Format(Language.ResourceManager.GetString("renderer_reference_title", Language.Culture)!, Backend);
    }

    protected override void LoadContent() => _renderer.Load(GraphicsDevice, _scene);

    protected override void Draw(GameTime gameTime)
    {
        var camera = _scene.Start.Pan(_measurement.Frame, 0);
        _renderer.Draw(GraphicsDevice, _scene, camera, _measurement, Backend);
        if (_measurement.Done || Keyboard.GetState().IsKeyDown(Keys.Escape)) Exit();
    }

    protected override void UnloadContent() => _renderer.Dispose();
}
