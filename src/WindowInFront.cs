using System.Collections.Concurrent;
using System.Numerics;
using Endless.Designer;
using Endless.Designer.WithRaylib;
using EndlessCore.Client;
using Raylib_cs;
using Size = Endless.Designer.Size;
using Textures = Endless.Designer.Textures;

namespace Endless.Web;

/// <summary>Shows a <see cref="ServerWindow"/> over the game, each pixel a whole number of times as large, as nothing in between looks right.</summary>
internal sealed class WindowInFront : IFront
{
    // As large as the game's title is, which has this size.
    private const int TitleWidth = 640, TitleHeight = 480, MostTimes = 4;

    /// <summary>How dark the game behind it gets, of 255.</summary>
    private const int Dark = 90;

    private readonly Textures _textures;
    private readonly CardCanvas _card;
    private RenderTexture2D _picture;
    private int _times = 1;
    private bool _shows;

    /// <param name="write">Writes running text, with the font of the textures.</param>
    public WindowInFront(Textures textures, Func<Text, Bitmap> write)
    {
        _textures = textures;
        var kept = new ConcurrentDictionary<string, Bitmap>();
        _card = new CardCanvas(name => kept.GetOrAdd(name, textures.Read), write);
    }

    /// <summary>As it was before the player did anything, or the click that closes the window would also be one on the title.</summary>
    public bool TakesInput { get; private set; }

    /// <summary>To be called before each frame of the game: what the player did goes into the window, if it is open, and it gets its new look.</summary>
    public ServerWindow Frame(ServerWindow window, int width, int height)
    {
        TakesInput = window.IsOpen;
        if (!window.IsOpen)
        {
            _shows = false;
            return window;
        }
        _times = Math.Clamp(Math.Min(height / TitleHeight, width / TitleWidth), 1, MostTimes);
        window = window with { Room = new(Math.Max(width / _times, 1), Math.Max(height / _times, 1)) };
        if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.KpEnter))
            window = window.Enter();
        else
            foreach (var input in RaylibInput.Read())
                if (window.IsOpen)
                    window = window.Handle(input is PointerMoved { To: var to } ? new PointerMoved(new(to.X / _times, to.Y / _times)) : input, _textures);
        _shows = window.IsOpen;
        if (_shows)
            Paint(window.Draw(_textures), window.Room);
        return window;
    }

    private void Paint(IEnumerable<Mark> marks, Size size)
    {
        if (_picture.Texture.Width != size.Width || _picture.Texture.Height != size.Height)
        {
            if (_picture.Id != 0)
                Raylib.UnloadRenderTexture(_picture);
            _picture = Raylib.LoadRenderTexture(size.Width, size.Height);
        }
        Raylib.BeginTextureMode(_picture);
        Raylib.ClearBackground(Color.Blank);
        _card.Draw(marks, size);
        Raylib.EndTextureMode();
    }

    public void Draw()
    {
        if (!_shows)
            return;
        var (width, height) = (_picture.Texture.Width, _picture.Texture.Height);
        Raylib.DrawRectangle(0, 0, Raylib.GetScreenWidth(), Raylib.GetScreenHeight(), new Color(0, 0, 0, Dark));
        // The colors have their alpha in them already.
        Raylib.BeginBlendMode(BlendMode.AlphaPremultiply);
        // OpenGL counts rows from below.
        Raylib.DrawTexturePro(_picture.Texture, new(0, 0, width, -height), new(0, 0, width * _times, height * _times), Vector2.Zero, 0, Color.White);
        Raylib.EndBlendMode();
    }
}
