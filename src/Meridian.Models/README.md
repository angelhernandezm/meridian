# Meridian.Models

> [!NOTE]
> Independent open-source project; not affiliated with or endorsed by Microsoft.

Multi-provider chat, embedding, and image model clients for .NET — one strongly-typed
`ModelOptions` configuration, the same `IChatClient`/`IEmbeddingGenerator`/`IImageGenerator`
surface from [Microsoft.Extensions.AI](https://www.nuget.org/packages/Microsoft.Extensions.AI)
regardless of which provider is behind it, with opt-in fallback, retry, and OpenTelemetry.

Part of [**Meridian**](https://github.com/angelhernandezm/meridian) — an opinionated .NET 10 AI
framework built on the Microsoft Agent Framework, reachable from modern .NET apps directly and
from COM-based applications (VB6, Visual FoxPro, Delphi, VBA) through a COM Callable Wrapper.

## Supported providers

| Provider | Chat | Embeddings | Images | Notes |
|---|---|---|---|---|
| Azure OpenAI | ✅ | ✅ | ✅ | API key or Azure AD (`UseAzureAD`) |
| OpenAI | ✅ | ✅ | ✅ | |
| Anthropic (Claude) | ✅ | — | — | Official SDK with prompt caching, effort and refusal fallback; pair with another provider for embeddings, or search by words |
| Google Gemini | ✅ | ✅ | — | OpenAI-compatible endpoint |
| Perplexity (`sonar`) | ✅ | — | — | OpenAI-compatible endpoint |
| Azure AI Inference (Foundry) | ✅ | ✅ | — | |

Switch providers — or add an ordered list of fallback providers — by changing `ModelOptions`; no
code elsewhere in your application changes.

### Anthropic (Claude)

```csharp
var model = new ModelOptions();
model.DefaultProvider = ModelProvider.Anthropic;                       // key from MERIDIAN_ANTHROPIC_API_KEY
model.Anthropic.ChatModel = "claude-sonnet-5-6";
model.Anthropic.Effort = AnthropicEffort.Medium;                       // how much the model thinks and writes
model.Anthropic.PromptCaching = AnthropicPromptCaching.FiveMinutes;    // the default; OneHour for slow conversations
model.Anthropic.EnableRefusalFallback = true;                          // another model answers what this one declines
```

**Prompt caching** lets Anthropic reuse the unchanged start of a request at a fraction of its price, which matters most in tool loops, where every round sends everything before it again. Meridian marks two places: the end of the tools and instructions, which all conversations share, and the end of the conversation so far. To benefit from it:

- Keep instructions and tools the same between requests. A date or a user's name in the instructions makes every request different, so put those in the message.
- Check `response.Usage.CachedInputTokenCount`. If it stays at zero, something at the start changes, or the start is too short to be cached (the minimum depends on the model).
- Choose `OneHour` when people often take more than five minutes to reply, and `Off` for one-off requests that share nothing.

## Install

```bash
dotnet add package Meridian.Models
```

## Example

```csharp
using Meridian.Models.Providers;

services.AddSingleton(new ModelOptions {
    DefaultProvider = ModelProvider.OpenAI,
    FallbackProviders = { ModelProvider.Anthropic },
    OpenAI = { ApiKey = "sk-..." },
    Anthropic = { ApiKey = "sk-ant-..." },
    Pipeline = { EnableRetry = true, EnableOpenTelemetry = true }
});

services.AddSingleton<IChatClient>(sp => {
    var options = sp.GetRequiredService<ModelOptions>();
    var (chat, _) = ModelClientBuilder.BuildChatWithFallback(options);
    return ModelClientBuilder.ApplyChatPipeline(chat, options, sp);
});
```

Most applications won't call `ModelClientBuilder` directly — reference
[`Meridian.Hosting`](https://www.nuget.org/packages/Meridian.Hosting) instead, and configure
everything through `services.AddMeridian(options => options.AddModel(...))`, which wires this up
for you alongside embeddings, retrieval, agents, and memory.

## What each piece does

| Type | Role |
|---|---|
| `ModelOptions` | Per-provider connection/model settings, default + fallback provider selection, opt-in pipeline (logging, caching, retry, OpenTelemetry) |
| `ModelClientBuilder` | Builds the `IChatClient` for the configured default provider, with automatic fallback through `FallbackProviders` in order |
| `IModelClientResolver` / `ModelClientResolver` | Resolves a specific named provider's clients on demand (used internally by embeddings/images/agents to pick a provider independent of the chat default) |
| `FallbackChatClient` | The `IChatClient` decorator that implements the try-next-provider-on-failure behavior |
| `RetryChatClient` | The `IChatClient` decorator implementing `Pipeline.EnableRetry`: exponential backoff for failures that can pass (no connection, timeouts, 408, 429, 5xx), waiting as long as the service asks |
| `ModelOptions.ChatClientFactory` | Uses a chat client of your own instead of the built-in one, such as a stand-in for tests |

## Full documentation

See the [Meridian repository](https://github.com/angelhernandezm/meridian) for the complete
framework — hybrid RAG, long-term agent memory, image generation, and the COM bridge for
VB6/Visual FoxPro/Delphi/VBA.

## License

MIT © Angel Hernandez
