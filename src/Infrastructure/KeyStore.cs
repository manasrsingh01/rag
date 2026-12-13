using System.Collections.Concurrent;
using System.Diagnostics;
using LocalRag.Application;
using Microsoft.Extensions.Options;

namespace LocalRag.Infrastructure;

/// <summary>Reads the keys that "./rag start" created, from the macOS Keychain or from files.</summary>
public sealed class KeyStore(IOptions<RagOptions> options)
{
    public const string Services = "services", Api = "api", Cookies = "cookies";
    private readonly ConcurrentDictionary<string, string> _keys = new();

    public string Get(string name) => _keys.GetOrAdd(name, _ =>
    {
        var key = options.Value.KeyStore == "file" ? FromFile(name) : FromKeychain(name);
        return key.Length >= 32 ? key : throw new RagException("key_missing");
    });

    private string FromFile(string name)
    {
        try { return File.ReadAllText(Path.Combine(options.Value.Home, "secrets", $"{name}.key")).Trim(); }
        catch (IOException) { return ""; }
    }

    private string FromKeychain(string name)
    {
        // Apple's own tool made the entry, so it may read it without asking the user.
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/security", ["find-generic-password", "-a", options.Value.Home, "-s", $"LocalRag {name} key", "-w"])
            { RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var key = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return process.ExitCode == 0 ? key : "";
    }
}
