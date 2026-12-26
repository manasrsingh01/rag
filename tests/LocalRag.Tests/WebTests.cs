extern alias Api;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LocalRag.Application;
using LocalRag.Domain;
using LocalRag.Infrastructure;
using LocalRag.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LocalRag.Tests;

/// <summary>The real web application with a real database and folder. Only the search store and models are replaced.</summary>
public sealed class WebTests : IAsyncLifetime
{
    private const string Key = "0123456789abcdef0123456789abcdef0123456789abcdef", Home = "http://127.0.0.1:5210";
    private readonly string _home = Path.GetFullPath(Directory.CreateTempSubdirectory("localrag-web-").FullName).Replace("/var/", "/private/var/");
    private readonly FakeChat _chat = new();
    private WebApplicationFactory<Api::Program> _app = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private string Documents => Path.Combine(_home, "documents");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_home, "library/secrets"));
        await File.WriteAllTextAsync(Path.Combine(_home, "library/secrets/api.key"), Key, Ct);
        foreach (var name in new[] { "services", "cookies" }) await File.WriteAllTextAsync(Path.Combine(_home, $"library/secrets/{name}.key"), Key, Ct);
        var options = new DbContextOptionsBuilder<RagDbContext>();
        ServiceRegistration.Configure(options, Path.Combine(_home, "library/rag.db"));
        await using (var db = new RagDbContext(options.Options)) await db.Database.MigrateAsync(Ct);
        _app = new WebApplicationFactory<Api::Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Rag:Home", Path.Combine(_home, "library")).UseSetting("Rag:KeyStore", "file").UseSetting("Rag:DocumentsPath", Documents).UseSetting("Rag:Reranker", "").UseSetting("Rag:ReviewAnswers", "false").UseSetting("Rag:Dimensions", "8").UseSetting("Rag:MaxFileBytes", "2000000");
            web.ConfigureServices(s =>
            {
                s.Replace(ServiceDescriptor.Singleton<IChatClient>(_chat));
                s.Replace(ServiceDescriptor.Singleton<IVectorIndex, MemoryIndex>());
                s.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator<string, Embedding<float>>, FlatEmbedder>());
                s.Replace(ServiceDescriptor.Singleton<ITokenCounter, Words>());
                s.Replace(ServiceDescriptor.Singleton<IDocumentParser, LineParser>());
                s.Replace(ServiceDescriptor.Singleton<IFinder, NoFinder>());
            });
        });
        _ = _app.Server;
    }
    public async ValueTask DisposeAsync() { await _app.DisposeAsync(); Directory.Delete(_home, true); }

    private HttpClient Client(bool key = true, bool follow = false)
    {
        var client = _app.CreateClient(new() { BaseAddress = new Uri(Home), AllowAutoRedirect = follow });
        if (key) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }
    private async Task<Guid> NewCollection(HttpClient client, string name = "work") =>
        (await (await client.PostAsJsonAsync("/api/v1/collections", new { name }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    private static async Task<HttpResponseMessage> Upload(HttpClient client, Guid id, string name, string text) =>
        await client.PostAsync($"/api/v1/collections/{id}/documents?name={Uri.EscapeDataString(name)}", new StringContent(text, Encoding.UTF8, "application/octet-stream"), Ct);
    private async Task Process() { while (await _app.Services.GetRequiredService<JobProcessor>().RunNextAsync(Ct)) { } }

    [Theory]
    [InlineData("/api/v1/collections")]
    [InlineData("/api/v1/conversations")]
    [InlineData("/api/v1/status")]
    [InlineData("/openapi/v1.json")]
    public async Task The_api_needs_a_sign_in(string path)
    {
        var refused = await Client(key: false).GetAsync(path, Ct);
        Assert.True(refused.StatusCode is HttpStatusCode.Unauthorized || refused.Headers.Location?.OriginalString == "/signed-out");
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync(path, Ct)).StatusCode);
        var wrong = Client(key: false);
        wrong.DefaultRequestHeaders.Authorization = new("Bearer", Key[..^1] + "x");
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync(path, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/library")]
    [InlineData("/settings")]
    public async Task Pages_and_their_connection_need_a_sign_in(string path)
    {
        var client = Client(key: false);
        Assert.Equal("/signed-out", (await client.GetAsync(path, Ct)).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/_blazor/negotiate?negotiateVersion=1", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_sign_in_code_works_once_and_only_for_the_key()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(key: false).PostAsync("/api/v1/sign-in-codes", null, Ct)).StatusCode);
        var code = (await (await Client().PostAsync("/api/v1/sign-in-codes", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
        var browser = Client(key: false);
        var signedIn = await browser.GetAsync($"/sign-in?code={code}", Ct);
        Assert.Equal("/", signedIn.Headers.Location?.OriginalString);
        var cookie = Assert.Single(signedIn.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/", Ct)).StatusCode);
        Assert.Equal("/signed-out", (await Client(key: false).GetAsync($"/sign-in?code={code}", Ct)).Headers.Location?.OriginalString);
        Assert.Equal("/signed-out", (await Client(key: false).GetAsync("/sign-in?code=guess", Ct)).Headers.Location?.OriginalString);
        // A signed-in browser cannot hand out codes for another one.
        Assert.NotEqual(HttpStatusCode.OK, (await browser.PostAsync("/api/v1/sign-in-codes", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session_in_every_browser()
    {
        async Task<HttpClient> SignIn()
        {
            var code = (await (await Client().PostAsync("/api/v1/sign-in-codes", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
            var browser = Client(key: false);
            await browser.GetAsync($"/sign-in?code={code}", Ct);
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/collections", Ct)).StatusCode);
            return browser;
        }
        var (first, second) = (await SignIn(), await SignIn());
        async Task<HttpResponseMessage> SignOut(string site)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/sign-out") { Headers = { { "Origin", "null" }, { "Sec-Fetch-Site", site }, { "Sec-Fetch-Mode", "navigate" } } };
            return await first.SendAsync(request, Ct);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await SignOut("cross-site")).StatusCode);
        Assert.Equal("/signed-out", (await SignOut("same-origin")).Headers.Location?.OriginalString); // what a browser sends for our own form
        foreach (var browser in new[] { first, second }) Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/collections", Ct)).StatusCode);
        await Task.Delay(1100, Ct); // sign-in times have no fractions of a second
        await SignIn();
    }

    [Theory]
    [InlineData("evil.example", null, null, 421)]               // DNS rebinding
    [InlineData("127.0.0.1:9999", null, null, 421)]
    [InlineData("127.0.0.1:5210", "https://evil.example", null, 403)]
    [InlineData("127.0.0.1:5210", "http://127.0.0.1:3000", null, 403)] // another program on this Mac
    [InlineData("127.0.0.1:5210", "null", null, 403)]
    [InlineData("127.0.0.1:5210", null, "cross-site", 403)]
    [InlineData("127.0.0.1:5210", null, "same-site", 403)]
    [InlineData("127.0.0.1:5210", "http://127.0.0.1:5210", "same-origin", 201)]
    [InlineData("localhost:5210", "http://localhost:5210", "same-origin", 201)]
    public async Task Requests_from_other_sites_are_refused(string host, string? origin, string? site, int expected)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/collections") { Content = JsonContent.Create(new { name = "x" }) };
        request.Headers.Host = host;
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (site is not null) request.Headers.Add("Sec-Fetch-Site", site);
        Assert.Equal(expected, (int)(await Client().SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Pages_forbid_outside_content()
    {
        var response = await Client().GetAsync("/", Ct);
        var policy = string.Join(' ', response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("img-src 'self';", policy);
        Assert.DoesNotContain("unsafe", policy);
        Assert.DoesNotContain("https:", policy);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        var html = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotMatch("(src|href)=\"(https?:)?//", html);
        Assert.DoesNotMatch("<script(?![^>]*src=)[^>]*>[^<]", html); // no inline script, which the policy would block
    }

    [Fact]
    public async Task Everything_the_page_loads_exists()
    {
        var client = Client();
        var html = await client.GetStringAsync("/", Ct);
        var files = System.Text.RegularExpressions.Regex.Matches(html, "<(?:script|link)[^>]*(?:src|href)=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains(files, f => f.Contains("blazor.web"));
        foreach (var file in files) Assert.Equal((file, HttpStatusCode.OK), (file, (await client.GetAsync("/" + file.TrimStart('/'), Ct)).StatusCode));
    }

    [Fact]
    public async Task An_added_file_is_saved_in_the_collections_folder_and_never_replaces_another()
    {
        var client = Client();
        var id = await NewCollection(client);
        var folder = Path.Combine(Documents, "work");
        Assert.Equal(folder, (await client.GetFromJsonAsync<JsonElement>($"/api/v1/collections/{id}/folder", Ct)).GetProperty("folder").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Upload(client, id, "notes.md", "first")).StatusCode);
        await Process();
        var same = await (await Upload(client, id, "notes.md", "first")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("unchanged", same.GetProperty("outcome").GetString());
        var other = await (await Upload(client, id, "notes.md", "second")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("notes 2.md", other.GetProperty("name").GetString());
        await Upload(client, id, "sub/deep/more.md", "third");

        Assert.Equal("first", await File.ReadAllTextAsync(Path.Combine(folder, "notes.md"), Ct));
        Assert.Equal("second", await File.ReadAllTextAsync(Path.Combine(folder, "notes 2.md"), Ct));
        Assert.True(File.Exists(Path.Combine(folder, "sub/deep/more.md")));
        Assert.Equal(3, Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Count()); // no leftovers
    }

    [Theory]
    [InlineData("../../escape.md", "escape.md")]
    [InlineData("..\\..\\escape.md", "escape.md")]
    [InlineData("/etc/x.md", "etc/x.md")]
    [InlineData("a/../../b.md", "a/b.md")]
    [InlineData(".hidden/.secret.md", "hidden/secret.md")]
    public async Task Unsafe_names_stay_inside_the_folder(string name, string expected)
    {
        var client = Client();
        var id = await NewCollection(client);
        Assert.Equal(HttpStatusCode.OK, (await Upload(client, id, name, "text")).StatusCode);
        Assert.True(File.Exists(Path.Combine(Documents, "work", expected)));
        Assert.Single(Directory.EnumerateFiles(_home, "*.md", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
    }

    [Fact]
    public async Task A_link_in_the_folder_cannot_redirect_an_upload()
    {
        var client = Client();
        var id = await NewCollection(client);
        var outside = Directory.CreateDirectory(Path.Combine(_home, "outside")).FullName;
        Directory.CreateDirectory(Path.Combine(Documents, "work"));
        Directory.CreateSymbolicLink(Path.Combine(Documents, "work/link"), outside);
        File.CreateSymbolicLink(Path.Combine(Documents, "work/file.md"), Path.Combine(outside, "target.md"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(client, id, "link/a.md", "text")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Upload(client, id, "file.md", "text")).StatusCode); // saved as "file 2.md"
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public async Task Questions_can_be_limited_by_type_and_tag()
    {
        var client = Client();
        var id = await NewCollection(client);
        await Upload(client, id, "a.md", "pump needs 40 bar"); await Upload(client, id, "b.csv", "pump needs 99 bar");
        await Process();
        var documents = await client.GetFromJsonAsync<JsonElement>($"/api/v1/collections/{id}/documents", Ct);
        var first = documents.GetProperty("items").EnumerateArray().Single(d => d.GetProperty("name").GetString() == "a.md").GetProperty("sourceId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/v1/sources/{first}/tags", new { tags = new[] { "Pumps" } }, Ct)).StatusCode);
        Assert.Equal("""{"types":["spreadsheet","text"],"tags":["pumps"]}""", await client.GetStringAsync($"/api/v1/collections/{id}/filters", Ct));

        async Task<string[]> Find(object? filter) => [.. (await (await client.PostAsJsonAsync("/api/v1/search", new { collectionId = id, question = "pump bar", filter }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().Select(p => Path.GetFileName(p.GetProperty("path").GetString()!)).Order()];
        Assert.Equal(["a.md", "b.csv"], await Find(null));
        Assert.Equal(["a.md"], await Find(new { tags = new[] { "pumps" } }));
        Assert.Equal(["b.csv"], await Find(new { types = new[] { "spreadsheet" } }));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/search", new { collectionId = id, question = "pump", filter = new { to = "2001-01-01" } }, Ct)).StatusCode);
    }

    [Fact]
    public async Task New_collections_follow_their_folder_and_can_stop()
    {
        var client = Client();
        var id = await NewCollection(client);
        async Task<bool> Watched() => (await client.GetFromJsonAsync<JsonElement>("/api/v1/collections", Ct))[0].GetProperty("watch").GetBoolean();
        Assert.True(await Watched());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/v1/collections/{id}/watch", new { on = false }, Ct)).StatusCode);
        Assert.False(await Watched());
    }

    [Theory]
    [InlineData("script.exe", "x", HttpStatusCode.BadRequest)]
    [InlineData("noextension", "x", HttpStatusCode.BadRequest)]
    [InlineData("...", "x", HttpStatusCode.BadRequest)]
    public async Task Unsupported_uploads_are_refused(string name, string text, HttpStatusCode expected)
    {
        var client = Client();
        Assert.Equal(expected, (await Upload(client, await NewCollection(client), name, text)).StatusCode);
    }

    [Fact]
    public async Task A_file_that_is_too_large_leaves_nothing_behind()
    {
        var client = Client();
        var response = await Upload(client, await NewCollection(client), "big.md", new string('x', 2_100_000));
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
        Assert.Empty(Directory.EnumerateFiles(Documents, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
    }

    [Theory]
    [InlineData("/", false)]
    [InlineData("relative/path", false)]
    [InlineData("~", false)]
    [InlineData("{above home}", false)]
    [InlineData("{library}", false)]
    [InlineData("{home}/mine", true)]
    public async Task Only_sensible_folders_can_be_chosen(string folder, bool allowed)
    {
        var client = Client();
        var id = await NewCollection(client);
        folder = folder.Replace("{above home}", Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))).Replace("{library}", Path.Combine(_home, "library/files")).Replace("{home}", _home);
        Assert.Equal(allowed ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/collections/{id}/folder", new { folder }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Files_put_into_the_folder_are_found()
    {
        var client = Client();
        var id = await NewCollection(client);
        Directory.CreateDirectory(Path.Combine(Documents, "work"));
        await File.WriteAllTextAsync(Path.Combine(Documents, "work/dropped.md"), "by hand", Ct);
        Assert.Equal(1, (await (await client.PostAsync($"/api/v1/collections/{id}/scan", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("queued").GetInt32());
        await Process();
        Assert.Equal(1, (await (await client.PostAsync($"/api/v1/collections/{id}/scan", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("unchanged").GetInt32());
    }

    private async Task<(Guid Conversation, string Events)> Ask(HttpClient client, Guid collection, string question, Guid? conversation = null)
    {
        var events = await (await client.PostAsJsonAsync("/api/v1/ask", new { collectionId = collection, question, conversationId = conversation }, Ct)).Content.ReadAsStringAsync(Ct);
        var start = events.Split('\n').First(l => l.StartsWith("data: ", StringComparison.Ordinal))[6..];
        return (JsonDocument.Parse(start).RootElement.GetProperty("conversationId").GetGuid(), events);
    }

    [Fact]
    public async Task Answers_are_streamed_saved_and_erased_with_their_document()
    {
        var client = Client();
        var id = await NewCollection(client);
        await Upload(client, id, "pump.md", "the pump needs 40 bar");
        await Upload(client, id, "other.md", "unrelated lunch menu");
        await Process();
        var (conversation, events) = await Ask(client, id, "pump bar");
        Assert.Contains("event: started", events);
        Assert.Contains("event: sources", events);
        Assert.Contains("event: done", events);

        var saved = await client.GetStringAsync($"/api/v1/conversations/{conversation}", Ct);
        Assert.Contains("40 bar", saved);
        var message = JsonDocument.Parse(saved).RootElement.GetProperty("messages")[0].GetProperty("message").GetProperty("id").GetGuid();
        var check = await (await client.PostAsync($"/api/v1/messages/{message}/check", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(check[0].GetProperty("supported").GetBoolean());
        Assert.Contains("the pump needs 40 bar", _chat.Asked[^1]);
        Assert.DoesNotContain("lunch menu", _chat.Asked[^1]); // only cited sources count
        var asked = _chat.Asked.Count;
        await client.PostAsync($"/api/v1/messages/{message}/check", null, Ct);
        Assert.Equal(asked, _chat.Asked.Count); // saved, so not checked twice
        Assert.Contains("claims", await client.GetStringAsync($"/api/v1/conversations/{conversation}", Ct));
        _chat.Asked.Clear();
        await Ask(client, id, "and then?", conversation);
        Assert.Contains(_chat.Asked, a => a.Contains("pump bar")); // the follow-up knew the earlier question

        var documents = await client.GetFromJsonAsync<JsonElement>($"/api/v1/collections/{id}/documents?search=pump", Ct);
        Assert.Equal(1, documents.GetProperty("total").GetInt32());
        var source = documents.GetProperty("items")[0];
        Assert.Equal("Ready", source.GetProperty("status").GetString());
        var file = await client.GetAsync($"/api/v1/documents/{source.GetProperty("documentId").GetGuid()}/file", Ct);
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition?.DispositionType); // only PDFs open in the browser
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/sources/{source.GetProperty("sourceId").GetGuid()}", Ct)).StatusCode);

        saved = await client.GetStringAsync($"/api/v1/conversations/{conversation}", Ct);
        Assert.DoesNotContain("40 bar", saved);
        Assert.Contains("\"erased\":true", saved);
        Assert.True(File.Exists(Path.Combine(Documents, "work/pump.md"))); // the file itself belongs to the user
        Assert.True(await Absent("40 bar"));
    }

    [Fact]
    public async Task Deleting_history_removes_it_from_the_disk()
    {
        var client = Client();
        var id = await NewCollection(client);
        await Upload(client, id, "a.md", "some facts");
        await Process();
        var (conversation, _) = await Ask(client, id, "zanzibar-secret facts");
        Assert.False(await Absent("zanzibar-secret"));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/conversations/{conversation}", Ct)).StatusCode);
        Assert.True(await Absent("zanzibar-secret"));
    }

    private async Task<bool> Absent(string text)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(_home, "library"), "rag.db*"))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes, Ct);
            if (bytes.ToArray().AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0) return false;
        }
        return true;
    }

    [Fact]
    public async Task A_stopped_answer_keeps_what_was_written()
    {
        var client = Client();
        var id = await NewCollection(client);
        await Upload(client, id, "a.md", "some facts");
        await Process();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        _chat.Endless = true;
        Guid conversation = default;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in _app.Services.GetRequiredService<ChatService>().AskAsync(id, null, "facts", stop.Token))
            {
                if (item is AnswerStarted s) conversation = s.ConversationId;
                if (item is AnswerText) await stop.CancelAsync();
            }
        });
        var saved = await _app.Services.GetRequiredService<ChatService>().GetAsync(conversation, Ct);
        var message = Assert.Single(saved!.Messages);
        Assert.Equal(MessageState.Stopped, message.Message.State);
        Assert.StartsWith("word", message.Message.Answer);
        Assert.NotEmpty(message.Sources);
    }

    [Fact]
    public async Task A_model_failure_is_explained_and_saved()
    {
        var client = Client();
        var id = await NewCollection(client);
        await Upload(client, id, "a.md", "some facts");
        await Process();
        _chat.Broken = true;
        var (conversation, events) = await Ask(client, id, "facts");
        Assert.Contains("event: failed", events);
        Assert.DoesNotContain("secret detail", events);
        Assert.Contains("\"state\":\"Failed\"", await client.GetStringAsync($"/api/v1/conversations/{conversation}", Ct));
        (_chat.Broken, _chat.Silent) = (false, true); // an empty answer is a failure too
        Assert.Contains("gave no answer", (await Ask(client, id, "facts")).Item2);
    }

    [Fact]
    public async Task The_model_sees_how_old_each_file_is_and_the_date_is_kept_with_the_answer()
    {
        using var client = Client();
        var id = await NewCollection(client);
        await Upload(client, id, "a.md", "pump needs 40 bar");
        await Process();
        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(Ct))
            await db.Sources.ExecuteUpdateAsync(s => s.SetProperty(x => x.ModifiedAt, new DateTimeOffset(new DateTime(2021, 5, 6, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds()), Ct);
        _chat.Reply = _ => "It needs 40 bar according to the file of 2021-05-06 [S1].";
        var (_, events) = await Ask(client, id, "pump");
        Assert.Contains("file date 2021-05-06", _chat.Asked[^1]);
        Assert.Contains("\"problems\":[]", events); // the date counts as part of the source
        await using var check = await _app.Services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(Ct);
        Assert.Equal(new DateOnly(2021, 5, 6), (await check.MessageSources.SingleAsync(Ct)).Changed);
    }

    [Fact]
    public async Task Before_refusing_the_model_sees_everything_that_was_found()
    {
        using var client = Client();
        var id = await NewCollection(client);
        for (var i = 0; i < 15; i++) await Upload(client, id, $"f{i}.md", $"pump fact number{i}");
        await Process();
        static int Sources(string prompt) => prompt.Split("<<<").Length - 1;

        _chat.Reply = prompt => Sources(prompt) > 12 ? "It needs 40 bar [S1]." : AskService.Refusal;
        var events = (await Ask(client, id, "pump")).Events;
        Assert.Equal([12, 15], _chat.Asked.Select(Sources));
        Assert.Contains("\"refused\":false", events);
        Assert.DoesNotContain("enough", events); // the first refusal is never shown
        Assert.Equal(["Searching", "LookingFurther"], Stages(events));
        static List<string> Stages(string events) => [.. System.Text.RegularExpressions.Regex.Matches(events, "\"stage\":\"(\\w+)\"").Select(m => m.Groups[1].Value)];

        (_chat.Asked, _chat.Reply) = ([], _ => AskService.Refusal);
        events = (await Ask(client, id, "pump")).Events;
        Assert.Equal(2, _chat.Asked.Count); // only one more attempt
        Assert.Contains("\"refused\":true", events);

        (_chat.Asked, _chat.Reply) = ([], _ => "I don't see a limit [S1].");
        (var conversation, events) = await Ask(client, id, "pump");
        Assert.Single(_chat.Asked); // an answer that only starts like a refusal is kept whole
        Assert.Contains("I don't see a limit [S1].", System.Text.RegularExpressions.Regex.Unescape(events));
        Assert.Equal(["Understanding", "Searching"], Stages((await Ask(client, id, "pump", conversation)).Events));
    }

    [Fact]
    public async Task Before_refusing_the_model_reads_short_documents_in_full_but_not_long_ones()
    {
        using var client = Client();
        var id = await NewCollection(client);
        var sections = string.Join("\n\n", Enumerable.Range(1, 30).Select(i => $"## Line {i}\nunit{i} holds value{i}"));
        await Upload(client, id, "short.md", $"Lines\n## Pump\npump overview\n\n{sections}");
        await Process();
        static bool Complete(string prompt) => Enumerable.Range(1, 30).All(i => prompt.Contains($"unit{i} holds"));
        _chat.Reply = prompt => Complete(prompt) ? "It holds value30 [S31]." : AskService.Refusal;
        var events = (await Ask(client, id, "pump")).Events;
        Assert.Equal(2, _chat.Asked.Count);
        Assert.Contains("\"refused\":false", events);
        Assert.True(_chat.Asked[1].IndexOf("unit2 holds", StringComparison.Ordinal) < _chat.Asked[1].IndexOf("unit10 holds", StringComparison.Ordinal)); // reading order

        var other = await NewCollection(client, "Long");
        await Upload(client, other, "long.md", $"Lines\n## Pump\npump overview\n\n{sections}\n\n## Rest\n{string.Join(' ', Enumerable.Repeat("filler", 6000))}");
        await Process();
        _chat.Asked = [];
        events = (await Ask(client, other, "pump")).Events;
        Assert.NotEmpty(_chat.Asked);
        Assert.DoesNotContain(_chat.Asked, Complete);
        Assert.Contains("\"refused\":true", events);
    }

    [Fact]
    public void Answer_text_never_becomes_markup()
    {
        var blocks = TextFormat.Parse("""
            Limit is **5 bar** [S1][S2], see `x` [S3, S12].
            ![img](https://evil.example/x.png) <script>alert(1)</script> [link](https://evil.example)
            - one
            1. first
            | A | B |
            | --- | --- |
            | 1 | 2 [S4] |
            """);
        Assert.Equal([BlockKind.Paragraph, BlockKind.Paragraph, BlockKind.Bullet, BlockKind.Numbered, BlockKind.Table], blocks.Select(b => b.Kind));
        Assert.Equal([1, 2, 3, 12], blocks[0].Spans.Where(s => s.Kind == SpanKind.Citation).Select(s => s.Number));
        Assert.Equal("![img](https://evil.example/x.png) <script>alert(1)</script> [link](https://evil.example)", Assert.Single(blocks[1].Spans).Text); // shown literally
        Assert.Equal("40 bar.", TextFormat.Parse("40 bar [S1].")[0].Spans[0].Text);
        Assert.Equal(2, blocks[4].Rows.Count);
        Assert.Equal(4, blocks[4].Rows[1][1].Single(s => s.Kind == SpanKind.Citation).Number);
    }

    [Fact]
    public void Document_tables_with_two_columns_are_shown_as_tables()
    {
        var blocks = TextFormat.Parse("Use A | B here.\nText\n\nsite | average_cost\nOslo | 12.5\nBergen | 9", document: true);
        Assert.Equal([BlockKind.Paragraph, BlockKind.Paragraph, BlockKind.Table], blocks.Select(b => b.Kind));
        Assert.Equal(3, blocks[2].Rows.Count);
        Assert.Equal("average_\u200Bcost", blocks[2].Rows[0][1][0].Text);
    }

    [Theory]
    [InlineData("COMPLETE", "Asked?")]
    [InlineData("FOLLOW-UP: What does lunch cost for guests?\nMore text", "What does lunch cost for guests?")]
    [InlineData("I cannot rewrite this.", "Asked?")]
    [InlineData("", "Asked?")]
    public void Only_a_clear_rewrite_replaces_the_question(string reply, string expected) => Assert.Equal(expected, AskService.ReadRewrite(reply, "Asked?"));

    [Theory]
    [InlineData("1. How long?\n2. The lamp shows E-207. What now?\n\n3. And for guests? *(same conversation)*", "How long?|The lamp shows E-207. What now?|And for guests? *(same conversation)*")]
    [InlineData("How long?\r\nWho pays?", "How long?|Who pays?")]
    [InlineData("1) Explain the delay\n2) Compare the costs", "Explain the delay|Compare the costs")]
    [InlineData("About line L1:\n- Who runs it?\n- How fast is it?", "About line L1: Who runs it?|About line L1: How fast is it?")]
    [InlineData("Choose the **eval** collection first:\n\n1. How long?\n2. Who pays?", "How long?|Who pays?")]
    [InlineData("Which is faster?\n- L1\n- L6", null)]
    [InlineData("Compare these:\n1. L1\n2. L6", null)]
    [InlineData("The lamp is red.\nWhat does that mean?", null)]
    [InlineData("Who runs L1? And L2?", null)]
    public void A_list_of_questions_is_asked_one_by_one(string text, string? expected) => Assert.Equal((expected ?? text).Split('|'), QuestionList.Split(text));

    [Theory]
    [InlineData("/a/b/c", "/a/b/d", "/a/b")]
    [InlineData("/a/b", "/a/b/d", "/a/b")]
    [InlineData("/a/bc", "/a/bd", "/a")]
    [InlineData("/x", "/y", null)]
    public void Finds_the_folder_that_documents_share(string a, string b, string? expected) => Assert.Equal(expected, CollectionFolders.Shared([a, b]));

    private sealed class NoFinder : IFinder { public bool Reveal(string path) => true; }
    private sealed class Words : ITokenCounter { public Task<int[]> CountAsync(IReadOnlyList<string> texts, CancellationToken ct) => Task.FromResult(texts.Select(t => t.Split(' ').Length).ToArray()); }
    private sealed class LineParser(FileStore files) : IDocumentParser
    {
        public async Task<ParsedDocument> ParseAsync(Document d, CancellationToken ct) => new("1.0", "fake", "", d.Sha256, "succeeded", new(d.MediaType, null, null),
            [.. (await File.ReadAllTextAsync(files.PathOf(d.Sha256), ct)).Split("\n## ").Select((part, i) => i == 0
                ? new ParsedBlock(0, "paragraph", part, [], null, new(null, null, null), null)
                : new ParsedBlock(i, "paragraph", part[(part.IndexOf('\n') + 1)..], [part.Split('\n')[0]], null, new(null, null, null), null))], [], []);
    }
    private sealed class FlatEmbedder : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken ct = default) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(values.Select(_ => new Embedding<float>(new float[] { 1, 0, 0, 0, 0, 0, 0, 0 }))));
        public object? GetService(Type type, object? key = null) => null;
        public void Dispose() { }
    }
    /// <summary>Finds passages by shared words, and respects collections like the real one.</summary>
    private sealed class MemoryIndex : IVectorIndex
    {
        private readonly Dictionary<Guid, VectorPoint> _points = [];
        public Task EnsureCollectionAsync(IndexVersion index, CancellationToken ct) => Task.CompletedTask;
        public Task DropAsync(IndexVersion index, CancellationToken ct) => Task.CompletedTask;
        public Task UpsertAsync(IndexVersion index, IReadOnlyList<VectorPoint> points, CancellationToken ct) { foreach (var p in points) _points[p.Id] = p; return Task.CompletedTask; }
        public Task<SearchHits> SearchAsync(IndexVersion index, ReadOnlyMemory<float> query, KeywordVector words, IReadOnlyCollection<Guid> collections, IReadOnlyCollection<Guid>? documents, int limit, CancellationToken ct) =>
            Task.FromResult(new SearchHits([.. _points.Values.Where(p => p.Collections.Intersect(collections).Any() && (documents is null || documents.Contains(p.DocumentId)) && p.Words.Words.Intersect(words.Words).Any()).Select(p => new VectorHit(p.Id, 0.9f))], []));
        public Task SetCollectionsAsync(IndexVersion index, Guid documentId, IReadOnlyCollection<Guid> collections, CancellationToken ct) { foreach (var p in _points.Values.Where(p => p.DocumentId == documentId).ToList()) _points[p.Id] = p with { Collections = collections }; return Task.CompletedTask; }
        public Task DeleteGenerationAsync(IndexVersion index, Guid id, CancellationToken ct) => Remove(p => p.GenerationId == id);
        public Task DeleteDocumentAsync(IndexVersion index, Guid id, CancellationToken ct) => Remove(p => p.DocumentId == id);
        public Task<long> CountAsync(IndexVersion index, Guid? documentId, CancellationToken ct) => Task.FromResult((long)_points.Values.Count(p => documentId is null || p.DocumentId == documentId));
        private Task Remove(Func<VectorPoint, bool> which) { foreach (var p in _points.Values.Where(which).ToList()) _points.Remove(p.Id); return Task.CompletedTask; }
    }
    private sealed class FakeChat : IChatClient
    {
        public bool Endless, Broken, Silent;
        public Func<string, string>? Reply;
        public List<string> Asked = [];
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
        {
            Asked.Add(messages.Last().Text);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, options?.ResponseFormat is ChatResponseFormatJson ? """{"items":[{"text":"It needs 40 bar","supportingWords":"needs 40 bar","supported":true}]}""" : "pump bar then")));
        }
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
        {
            if (Broken) throw new HttpRequestException("secret detail");
            if (Silent) yield break;
            if (Reply is not null)
            {
                Asked.Add(messages.Last().Text);
                foreach (var part in Reply(messages.Last().Text).Split(' ').Select((w, i) => i == 0 ? w : " " + w)) yield return new(ChatRole.Assistant, part);
                yield break;
            }
            if (!Endless) { yield return new(ChatRole.Assistant, "It needs 40 bar"); yield return new(ChatRole.Assistant, " [S1]."); yield break; }
            while (true) { yield return new(ChatRole.Assistant, "word "); await Task.Delay(5, ct); }
        }
        public object? GetService(Type type, object? key = null) => null;
        public void Dispose() { }
    }
}
