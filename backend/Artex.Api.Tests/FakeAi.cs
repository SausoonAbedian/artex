using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Artex.Api.Tests;

// Stands in for Anthropic: no test needs a key or costs money.
public class FakeAi : IChatClient
{
    public const string Haiku = "claude-haiku-5-5", Sonnet = "claude-sonnet-5-6";

    public List<(string Message, ChatOptions Options)> Calls { get; } = [];
    public Func<ChatOptions, CancellationToken, Task<ChatResponse>> Answer { get; set; } = null!;

    public void Reset()
    {
        Calls.Clear();
        Answer = (options, _) => Task.FromResult(Text(options.ModelId == Haiku ? """{"hasRequirements":true}"""
            : """{"tasks":[{"number":1,"parent":null,"title":"Build the shop","description":"","line":1,"blockedBy":[],"relatedTo":[]}]}"""));
    }

    public static ChatResponse Text(string text, string reason = "stop") => new(new ChatMessage(ChatRole.Assistant, text)) { FinishReason = new(reason) };

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancel = default)
    {
        lock (Calls) Calls.Add((Assert.Single(messages).Text, options!));
        foreach (var update in (await Answer(options!, cancel)).ToChatResponseUpdates()) yield return update;
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancel = default) => throw new NotSupportedException();
    public object? GetService(Type type, object? key = null) => null;
    public void Dispose() { }
}
