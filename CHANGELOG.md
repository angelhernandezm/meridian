# Changelog

## 1.1.0

Everything written for 1.0.0 still compiles, and no public member was removed. Some settings that 1.0.0 ignored now work, and Anthropic is reached through its own API, so read "Changes to check" before upgrading.

### Fixed

- Agents use `MeridianAgentOptions.ChatOptions`. It was ignored.
- Agents use `ModelOptions.FallbackProviders`. Only `IChatClient` did.
- `Pipeline.EnableRetry` retries only what can succeed: no connection, timeouts, and the statuses 408, 429 and 5xx. A rejected key is no longer tried four times. The provider's own retries are off while it is on, so a rate limit is no longer tried sixteen times. It waits as long as the service asks (`Retry-After`), and gives up when that is more than a minute.
- `OpenAI.BaseUrl` and `DefaultTimeout` are used. They were ignored.
- JSON tool results are sent to the model compactly instead of indented, which costs fewer tokens.
- Keyword scoring reads every alphabet, not only A to Z. That includes accented letters, so "corazón" is one word.

### Added

- **Anthropic through its own API**, on the official `Anthropic` package, with:
  - prompt caching, on by default (`Anthropic.PromptCaching`: `FiveMinutes`, `OneHour` or `Off`). The instructions and tools are cached separately from the conversation, so all conversations share them. A caller's own cache markers are respected.
  - `Anthropic.Effort` and `Anthropic.MaxOutputTokens`.
  - `Anthropic.EnableRefusalFallback`, which lets another model answer when a safety check declines a request.
- `ModelOptions.ChatClientFactory` to use a chat client of your own, such as a stand-in for tests.
- `MeridianAgentOptions.MaxToolRounds`, `MaxConsecutiveToolErrors` and `IncludeToolErrorDetails`. When the rounds are used up, the last request keeps the tools and forbids their use, so the prompt cache survives.
- Search and memory without embeddings: `AddKeywordRetrieval()` and `AddKeywordMemory()`. A store takes part by implementing `IKeywordSearchStore`; `InMemorySemanticStore` does.
- `AddTool` and `MeridianToolBuilder.FromDelegate` accept `JsonSerializerOptions`.
- COM (VB6, Visual FoxPro, Delphi, VBA):
  - `Meridian.MemoryService` and `Meridian.AgentService` work with only an Anthropic or Perplexity key. `MERIDIAN_EMBEDDINGS_PROVIDER` picks another provider for embeddings.
  - `RegisterTool` and `RegisterAgent`, so that a program can give the model its own functions.
  - Background requests that can be cancelled (`StartChat`, `StartRun`), so that a program stays responsive.
  - `LastFinishReason` and `GetFinishReason`, which tell when a reply was cut off.
  - A type library for early binding and IntelliSense, registered by `regsvr32`.
  - Setup errors reach the caller with their message, instead of a failure to create the object.
  - Settings for the timeout, the base URLs, and Anthropic's effort, reply length and caching.

### Changes to check

- **Anthropic errors have another type.** Code that catches `ClientResultException` for Anthropic should catch `AnthropicApiException` (namespace `Anthropic.Exceptions`). For the behavior of 1.0.0, set `Anthropic.UseOpenAICompatibleEndpoint = true`.
- **`Temperature`, `TopP` and `TopK` aren't sent to Anthropic**, whose API no longer accepts them. Use `Anthropic.Effort`.
- **The default Anthropic model is `claude-sonnet-5-6`** instead of `claude-sonnet-4-5`. Set `Anthropic.ChatModel` to keep another.
- **`DefaultTimeout` applies now**, and is 100 seconds unless you set it. Raise it for long answers that aren't streamed.
- `ChatOptions` and `FallbackProviders` that were set but had no effect on agents now have one.
- Microsoft.Extensions.AI moves from 10.4.0 to 10.5.1.
- COM: a misspelled `MERIDIAN_DEFAULT_PROVIDER` is now an error. It used to select Azure OpenAI.

## 1.0.0

First release.
