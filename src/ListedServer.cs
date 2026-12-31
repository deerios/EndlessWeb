namespace Endless.Web;

/// <summary>A server that the relay leads to, as its servers.json has it.</summary>
/// <param name="Name">The relay gives the host where there is no name.</param>
internal sealed record ListedServer(string Name, string Host, int Port)
{
    public string Address => $"{Host}:{Port}";
}
