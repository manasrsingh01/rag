using Microsoft.JSInterop;

namespace LocalRag.Web;

/// <summary>Calls the helpers in app.js. A closed tab is normal, so calls that no longer reach it are ignored.</summary>
public sealed class Browser(IJSRuntime js)
{
    public async Task RunAsync(string name, params object?[] args)
    {
        try { await js.InvokeVoidAsync("localrag." + name, args); }
        catch (Exception e) when (e is JSDisconnectedException or OperationCanceledException) { }
    }

    public async Task<string?> RememberAsync(string key, string? value = null)
    {
        try { return await js.InvokeAsync<string?>("localrag.remember", key, value); }
        catch (Exception e) when (e is JSDisconnectedException or OperationCanceledException) { return null; }
    }
}
