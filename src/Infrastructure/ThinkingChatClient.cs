using Microsoft.Extensions.AI;

namespace LocalRag.Infrastructure;

/// <summary>
/// For an answering model that thinks before it writes. Thinking counts towards the output limit, so each call gets room for it
/// on top of the limit that the caller chose for the answer. The effort is kept low because someone is waiting.
/// </summary>
public sealed class ThinkingChatClient(IChatClient inner, int thinkingTokens) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(messages, WithRoom(options), cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, WithRoom(options), cancellationToken);

    private ChatOptions WithRoom(ChatOptions? options)
    {
        var copy = options?.Clone() ?? new ChatOptions();
        copy.MaxOutputTokens += thinkingTokens; // stays empty when the caller set no limit
        copy.Reasoning ??= new ReasoningOptions { Effort = ReasoningEffort.Low };
        // Some models (Cascade-3) ignore the effort and can think until the limit, leaving no answer. llama-server ends the thinking at this budget.
        copy.RawRepresentationFactory ??= _ =>
        {
            var request = new OpenAI.Chat.ChatCompletionOptions();
#pragma warning disable SCME0001 // the only way to add a field; ThinkingChatClientTests fails if a library update breaks it
            request.Patch.Set("$.thinking_budget_tokens"u8, thinkingTokens);
#pragma warning restore SCME0001
            return request;
        };
        return copy;
    }
}
