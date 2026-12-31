// The page: EndlessCore's client, with a window on its title that lists the servers that a relay leads to. The player's own copy of the original has the
// pictures. main.js reads it before this begins, and puts it where the client looks for files.
using System.Collections.Immutable;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Endless.Designer.Making;
using Endless.Designer.WithRaylib;
using Endless.Web;
using EndlessCore.Client;
using Raylib_cs;
using Textures = Endless.Designer.Textures;

internal static partial class Program
{
    private const string Home = "/home/endlesscore", KeptPath = Home + "/kept.toml", GameFolder = "/game", FontFolder = "/fonts", LetterFolder = "/letters", Instruments = "/instruments.sf2";

    // What the browser remembers. The first name is that of EndlessCore's own page.
    private const string KeptKey = "endlesscore.kept.toml", WarnedKey = "endlessweb.warned", ServerKey = "endlessweb.server";

    /// <summary>A game that stops sooner than this would do so over and over.</summary>
    private static readonly TimeSpan LeastTime = TimeSpan.FromSeconds(5);

    private static string _relay = "";
    private static Textures _textures = null!;
    private static ClientFont _font = null!;
    private static ServerWindow _servers = null!;
    private static WindowInFront _front = null!;
    private static Task _instruments = Task.CompletedTask;
    private static Game? _game;
    private static bool _isAsking;
    private static DateTime _begun, _saved, _nextTry;

    private static async Task Main()
    {
        try
        {
            _relay = Relay();
            Directory.CreateDirectory(Home);
            if (Kept(KeptKey) is { } kept)
                File.WriteAllText(KeptPath, kept);
            _saved = File.GetLastWriteTimeUtc(KeptPath);

            Say("Making the windows from your pictures…");
            // So that the page can show it.
            await Task.Delay(50);
            var made = MadeTextures.FromGame(GameFolder);
            _ = made.Made;
            _font = ClientFont.InFolder(FontFolder);
            _textures = new Textures(made.Open, name => File.Exists($"{LetterFolder}/{name}") ? File.OpenRead($"{LetterFolder}/{name}") : null) { Font = _font };
            var current = Remembered();
            _servers = new ServerWindow(current is null ? [] : [current], [.. (Kept(WarnedKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)]) { Current = current };
            _instruments = LoadInstruments();
            OpenWindow();
            _front = new WindowInFront(_textures, _font.Write);
            Begin(current);
            if (current is null)
                _servers = _servers.Opened();
            AskForServers();
            Say("");
        }
        catch (InvalidDataException)
        {
            Fail("The pictures in the folder gfx can't be used. They have to be those of the original client, version 28.");
        }
        catch (Exception e)
        {
            Fail(e is UserMistake ? e.Message : e.ToString());
        }
    }

    private static void OpenWindow()
    {
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        Raylib.SetConfigFlags(ConfigFlags.VSyncHint);
        Raylib.InitWindow(640, 480, "Endless Web");
        if (!Raylib.IsWindowReady())
            throw new UserMistake("The browser gives this page no WebGL, which the game draws with. Restart the browser, and see that graphics acceleration is on in its settings.");
        // Escape belongs to the game.
        Raylib.SetExitKey(KeyboardKey.Null);
    }

    /// <summary>The page calls it before each time it is painted.</summary>
    /// <returns>Whether to call it again.</returns>
    [JSExport]
    internal static bool Frame(int width, int height)
    {
        if (_game is null)
            return false;
        try
        {
            _game.FitInto(new(width, height));
            var before = _servers.Warned;
            _servers = _front.Frame(_servers, width, height);
            if (_servers.Warned != before)
                Keep(WarnedKey, string.Join('\n', _servers.Warned));
            if (_servers.Chosen is { } chosen)
                Follow(chosen);
            _game.Frame();
            Save();
        }
        catch (Exception e)
        {
            Close();
            if (DateTime.UtcNow - _begun < LeastTime)
                throw;
            Console.Error.WriteLine(e);
            Begin(_servers.Current);
            _servers = _servers.Saying("The game has stopped", e is UserMistake ? e.Message : "Something went wrong in it, so it began anew. The browser's console says more.");
        }
        return true;
    }

    private static void Follow(Choice chosen)
    {
        _servers = _servers.Done();
        switch (chosen)
        {
            case Choice.Play { Server: var server } when server != _servers.Current:
                Close();
                _servers = _servers with { Current = server };
                Keep(ServerKey, JsonSerializer.Serialize(server, JsonSerializerOptions.Web));
                Begin(server);
                break;
            case Choice.TryAgain:
                AskForServers();
                break;
        }
    }

    /// <summary>The server of the last time. The relay still decides whether anybody may go there.</summary>
    private static ListedServer? Remembered()
    {
        try
        {
            return Kept(ServerKey) is { } kept && JsonSerializer.Deserialize<ListedServer>(kept, JsonSerializerOptions.Web) is { Host.Length: > 0, Name.Length: > 0 } server ? server : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Asks the relay while the game goes on.</summary>
    private static async void AskForServers()
    {
        if (_isAsking)
            return;
        _isAsking = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var servers = await http.GetFromJsonAsync<ImmutableArray<ListedServer>>(new Uri($"{_relay.Replace("ws", "http")}/servers.json"), JsonSerializerOptions.Web);
            if (servers.IsDefaultOrEmpty)
                _servers = _servers.WithoutList("The relay leads to no server at the moment.");
            else
            {
                _servers = _servers.With(servers);
                // The one of the last time isn't there any more.
                if (_servers.Current is { } current && servers.All(server => server.Address != current.Address))
                    _servers = (_servers with { Current = null }).Opened();
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            _servers = _servers.WithoutList("The list of servers can't be loaded. Is there a connection to the internet?");
        }
        finally
        {
            _isAsking = false;
        }
    }

    /// <summary>The game with its title. It connects when the player wants to log in or make an account.</summary>
    /// <param name="server">Null until the player chose one. The window with the list is in front then.</param>
    private static void Begin(ListedServer? server)
    {
        var options = new ClientOptions
        {
            Home = Home, Host = server?.Host ?? "no server yet", Port = server?.Port ?? 0, Game = GameFolder, Fonts = FontFolder, SoundFont = Instruments,
        };
        _begun = DateTime.UtcNow;
        _game = new Game(options, new Hosting
        {
            Open = stop => server is null ? throw new SocketException((int)SocketError.HostNotFound) : Open(new Uri($"{_relay}/{server.Host}/{server.Port}"), stop),
            OpenAudio = () =>
            {
                NewAudio();
                return new PageAudio();
            },
            Repaint = new ServerButton(_textures, _font.Write).Repaint,
            Instruments = _instruments,
            Exit = () =>
            {
                _servers = _servers.Opened();
                AskForServers();
            },
            Front = _front,
            HasWindow = true,
        });
        // The files here are gone with the page.
        if (File.Exists(KeptFile.AsideOf(KeptPath)))
        {
            Keep($"{KeptKey}.unreadable", File.ReadAllText(KeptFile.AsideOf(KeptPath)));
            File.Delete(KeptFile.AsideOf(KeptPath));
            _saved = default;
        }
        _game.OpenWindow();
    }

    private static async Task<Stream> Open(Uri server, CancellationToken stop)
    {
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(server, stop);
            return new PageStream(socket);
        }
        catch (WebSocketException)
        {
            socket.Dispose();
            // The relay refuses when it can't reach the server. A page isn't told why.
            throw new SocketException((int)SocketError.ConnectionRefused);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Ends the game, above all its connection. Doing it again does nothing.</summary>
    private static void Close()
    {
        if (_game is not { } game)
            return;

        _game = null;
        try
        {
            game.Dispose();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
        }
        _nextTry = default;
        Save();
    }

    /// <summary>The browser keeps what the player set in the game.</summary>
    private static void Save()
    {
        if (File.Exists(KeptPath) && File.GetLastWriteTimeUtc(KeptPath) is var written && written != _saved && DateTime.UtcNow >= _nextTry)
        {
            if (Keep(KeptKey, File.ReadAllText(KeptPath)))
                _saved = written;
            else
                _nextTry = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        }
    }

    /// <returns>Where the relay is, as in wss://relay.example.org.</returns>
    [JSImport("relay", "main.js")]
    private static partial string Relay();

    [JSImport("say", "main.js")]
    private static partial void Say(string words);

    /// <summary>Says it, and lets the player choose the folder again.</summary>
    [JSImport("fail", "main.js")]
    private static partial void Fail(string words);

    /// <summary>Puts the instruments where the client looks for them. It never fails, but then they aren't there.</summary>
    [JSImport("loadInstruments", "main.js")]
    private static partial Task LoadInstruments();

    /// <summary>Each game has its own sound, as closing one ends it for good.</summary>
    [JSImport("newAudio", "main.js")]
    private static partial void NewAudio();

    [JSImport("kept", "main.js")]
    private static partial string? Kept(string key);

    /// <returns>Whether the browser took it.</returns>
    [JSImport("keep", "main.js")]
    private static partial bool Keep(string key, string value);
}
