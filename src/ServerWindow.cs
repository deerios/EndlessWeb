using System.Collections.Immutable;
using Endless.Designer;
using Endless.Designer.Show;

namespace Endless.Web;

/// <summary>What the player chose in the <see cref="ServerWindow"/>.</summary>
internal abstract record Choice
{
    public sealed record Play(ListedServer Server) : Choice;

    /// <summary>Ask the relay for its list again.</summary>
    public sealed record TryAgain : Choice;
}

/// <summary>
/// The list of servers in front of the title, and a window in front of that if there is one. It does nothing by itself: it says what was chosen. Until there is a
/// server it can't be closed, as the game would have nowhere to go.
/// </summary>
/// <param name="Warned">The addresses that the player went to after the warning.</param>
internal sealed record ServerWindow(ImmutableArray<ListedServer> Servers, ImmutableHashSet<string> Warned)
{
    private const string Choose = "Choose", Cancel = "Cancel", Back = "Back", Ok = "Ok", Again = "Try again";

    public static readonly Size ListSize = new(360, 320);

    private ListBox _rows = new ListBox(default, [.. Servers.Select(server => new ListRow(server.Name, server.Name == server.Host ? $"Port {server.Port}" : server.Address))])
    {
        CanChoose = true, Chosen = Servers.IsEmpty ? null : 0, RowHeight = 34, Gap = 1, TitleAt = new(8, 4), DetailAt = new(8, 18),
    };

    private NoticeWindow? _notice;
    private ListedServer? _asked;
    private Spot? _pointer;

    public Choice? Chosen { get; private init; }

    public bool IsOpen { get; private init; }

    /// <summary>The server that the game goes to now.</summary>
    public ListedServer? Current { get; init; }

    /// <summary>The room that it has. The windows are in its middle.</summary>
    public Size Room { get; init; } = ListSize;

    private ListWindow List => new(Middle(ListSize), "Servers", _rows, Current is null ? [Choose] : [Choose, Cancel], []);

    /// <summary>With a window that says something. It has one button, which closes it.</summary>
    public ServerWindow Saying(string title, string words) => this with { IsOpen = true, _notice = new(default, title, words, [], [Ok]), _asked = null };

    /// <summary>Without a list there is nothing to choose, only to ask for it again.</summary>
    public ServerWindow WithoutList(string words) => this with { _notice = new(default, "Servers", words, [], Current is null ? [Again] : [Again, Cancel]), _asked = null };

    public ServerWindow Opened() => this with { IsOpen = true, Chosen = null, _pointer = null, _notice = null, _asked = null };

    /// <summary>Whoever saw to the choice says so.</summary>
    public ServerWindow Done() => this with { Chosen = null };

    /// <summary>With a new list. What was chosen stays, where it is still there.</summary>
    public ServerWindow With(ImmutableArray<ListedServer> servers)
    {
        var before = _rows.Chosen is { } row ? Servers[row] : Current;
        // What is in front stays there, but for the words that there is no list.
        var next = new ServerWindow(servers, Warned) { Room = Room, Current = Current, IsOpen = IsOpen, _pointer = _pointer, _asked = _asked, _notice = _notice is { Buttons: [Again, ..] } ? null : _notice };
        return before is not null && servers.IndexOf(before) is >= 0 and var at ? next with { _rows = (next.List.Placed with { Chosen = at }).GoTo(at) } : next;
    }

    public ServerWindow Handle(HostInput input, Textures textures)
    {
        var next = input is PointerMoved { To: var to } ? this with { _pointer = to } : this;
        if (NoticeIn(textures) is { } notice)
            return input is KeyPressed { Key: Key.Escape } ? next.WithoutNotice()
                : notice.Pressed(input, next._pointer) switch
                {
                    "choose" or "try again" => next.Enter(),
                    not null => next.WithoutNotice(),
                    _ => next,
                };
        return List.Pressed(input, next._pointer) switch
        {
            "choose" => next.Enter(),
            "cancel" => next with { IsOpen = false },
            _ when input is KeyPressed { Key: Key.Escape } => next with { IsOpen = Current is null },
            _ => List.Handle(input, next._pointer) is { } list ? next with { _rows = list.List } : next,
        };
    }

    /// <summary>What Enter does.</summary>
    public ServerWindow Enter() =>
        _asked is { } asked ? this with { IsOpen = false, _notice = null, _asked = null, Warned = Warned.Add(asked.Address), Chosen = new Choice.Play(asked) }
        : _notice is { Buttons: [Again, ..] } ? this with { _notice = null, Chosen = new Choice.TryAgain() }
        : _notice is not null ? WithoutNotice()
        : _rows.Chosen is not { } row ? this
        : Warned.Contains(Servers[row].Address) ? this with { IsOpen = false, Chosen = new Choice.Play(Servers[row]) }
        : this with
        {
            _asked = Servers[row],
            _notice = new(default, "Unofficial server", "Who runs this server gets the password you type there. Never use one that you use anywhere else.",
                [("Server", Servers[row].Name), ("Address", Servers[row].Address)], [Choose, Back]),
        };

    public IEnumerable<Mark> Draw(Textures textures)
    {
        var notice = NoticeIn(textures);
        return [.. List.Draw(textures, notice is null ? _pointer : null, default), .. notice?.Draw(textures, _pointer, default) ?? []];
    }

    // Without a list and without a server there is nothing to go back to, so that asks again. With a server the title is behind it.
    private ServerWindow WithoutNotice() => _notice is { Buttons: [Again, ..] }
        ? Current is null ? this with { _notice = null, Chosen = new Choice.TryAgain() } : this with { _notice = null, IsOpen = false }
        : this with { _notice = null, _asked = null };

    private NoticeWindow? NoticeIn(Textures textures) => _notice is { } notice ? notice with { Area = Middle(notice.Least(textures)) } : null;

    private Box Middle(Size size) => new(new(Math.Max(0, (Room.Width - size.Width) / 2), Math.Max(0, (Room.Height - size.Height) / 2)), size);
}
