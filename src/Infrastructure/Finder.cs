using System.Diagnostics;
using LocalRag.Application;

namespace LocalRag.Infrastructure;

public sealed class Finder : IFinder
{
    public bool Reveal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.Exists(path)) return false;
        // "-R" only selects the item. Opening it could start a program.
        var start = new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-R", path } };
        using var process = Process.Start(start);
        return process is not null;
    }
}
