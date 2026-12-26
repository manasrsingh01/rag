using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using LocalRag.Application;
using LocalRag.Infrastructure;
using Microsoft.Extensions.AI;
using OpenAI;
using Xunit;

namespace LocalRag.Tests;

public class ThinkingChatClientTests
{
    private sealed class Recorder(string content, string finish) : HttpMessageHandler
    {
        public JsonElement Sent;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            var reply = JsonSerializer.Serialize(new { id = "1", @object = "chat.completion", created = 1, model = "glimmer", choices = new[] { new { index = 0, finish_reason = finish, message = new { role = "assistant", content, reasoning_content = "thoughts" } } } });
            return new(HttpStatusCode.OK) { Content = new StringContent(reply, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    private static ThinkingChatClient Client(Recorder recorder) => new(new OpenAIClient(new ApiKeyCredential("none"), new OpenAIClientOptions
        { Endpoint = new Uri("http://127.0.0.1:1/v1"), Transport = new HttpClientPipelineTransport(new HttpClient(recorder)) }).GetChatClient("glimmer").AsIChatClient(), 3000);

    private static int Limit(JsonElement sent) => (sent.TryGetProperty("max_completion_tokens", out var limit) ? limit : sent.GetProperty("max_tokens")).GetInt32();

    [Fact]
    public async Task Thinking_gets_room_on_top_of_the_answer_and_stays_out_of_it()
    {
        var recorder = new Recorder("42", "stop");
        var options = new ChatOptions { MaxOutputTokens = 150 };
        var response = await Client(recorder).GetResponseAsync("q", options, TestContext.Current.CancellationToken);
        Assert.Equal("42", response.Text);
        Assert.Equal("low", recorder.Sent.GetProperty("reasoning_effort").GetString());
        Assert.Equal(3000, recorder.Sent.GetProperty("thinking_budget_tokens").GetInt32()); // the answer's 150 stay free
        Assert.Equal(3150, Limit(recorder.Sent));
        Assert.Equal(150, options.MaxOutputTokens); // the caller's options are not changed
    }

    [Fact]
    public async Task An_answer_check_lost_to_thinking_is_no_result()
    {
        var verifier = new AnswerVerifier(Client(new Recorder("", "length")), Microsoft.Extensions.Options.Options.Create(new RagOptions()));
        Assert.Null(await verifier.CheckAsync("a", [("S1", "t", "h", "x")], TestContext.Current.CancellationToken));
    }
}
