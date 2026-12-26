// ============================================================================
// Meridian
// File: AnthropicChatClient.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// The chat client for Anthropic models: the official SDK's IChatClient plus
// the settings in ModelOptions.Anthropic that Microsoft.Extensions.AI has no
// option for (prompt caching, effort, and the fallback for declined requests).
//
// License: MIT
// ============================================================================
//
// MIT License
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
// ============================================================================

using Anthropic;
using Anthropic.Models.Beta;
using Microsoft.Extensions.AI;
using Beta = Anthropic.Models.Beta.Messages;
using Stable = Anthropic.Models.Messages;

namespace Meridian.Models.Providers;

/// <summary>
/// Adds Meridian's Anthropic settings to every request. A caller that supplies its own request through
/// <see cref="ChatOptions.RawRepresentationFactory" /> keeps whatever it set there.
/// </summary>
/// <param name="client">The connected SDK client.</param>
/// <param name="settings">The Anthropic settings to apply.</param>
internal sealed class AnthropicChatClient(IAnthropicClient client, ModelOptions.AnthropicOptions settings)
    : DelegatingChatClient(Connect(client, settings)) {
    /// <summary>
    /// Where the SDK's WithCacheControl keeps a marker on a content. The SDK has no public way to read it.
    /// </summary>
    private const string MarkerKey = "anthropic:cache_control";

    /// <inheritdoc />
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) {
        (messages, options) = WithSettings(messages, options);
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    /// <inheritdoc />
    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) {
        (messages, options) = WithSettings(messages, options);
        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }

    /// <summary>
    /// Picks the SDK's stable client, or its beta client when a beta feature is on.
    /// </summary>
    /// <param name="client">The connected SDK client.</param>
    /// <param name="settings">The Anthropic settings to apply.</param>
    /// <returns>The SDK's chat client.</returns>
    private static IChatClient Connect(IAnthropicClient client, ModelOptions.AnthropicOptions settings) => settings.EnableRefusalFallback
        ? client.Beta.AsIChatClient(settings.ChatModel, settings.MaxOutputTokens)
        : client.AsIChatClient(settings.ChatModel, settings.MaxOutputTokens);

    /// <summary>
    /// Returns the request with Meridian's settings. The caller's own objects aren't changed.
    /// </summary>
    /// <param name="messages">The caller's messages.</param>
    /// <param name="options">The caller's options.</param>
    /// <returns>The messages and options to pass to the SDK's chat client.</returns>
    private (IEnumerable<ChatMessage> Messages, ChatOptions Options) WithSettings(IEnumerable<ChatMessage> messages, ChatOptions? options) {
        var copy = options?.Clone() ?? new ChatOptions();

        // Two markers, as Anthropic recommends for agents: one after the tools and instructions, which every conversation
        // shares, and an automatic one that moves along with the conversation. A caller that places its own markers
        // decides alone, because a request can hold only a few.
        Stable.CacheControlEphemeral? cache = null;
        if (settings.PromptCaching != AnthropicPromptCaching.Off) {
            var list = messages as IReadOnlyList<ChatMessage> ?? messages.ToList();
            messages = list;
            if (!HasMarkers(list, copy)) {
                cache = settings.PromptCaching == AnthropicPromptCaching.OneHour
                    ? new Stable.CacheControlEphemeral { Ttl = Stable.Ttl.Ttl1h }
                    : new Stable.CacheControlEphemeral();
                messages = MarkInstructions(list, copy, cache);
            }
        }

        var callerFactory = copy.RawRepresentationFactory;
        // The effort on the call itself wins, and the SDK applies that one.
        var effort = copy.Reasoning?.Effort is null ? settings.Effort : null;
        var model = copy.ModelId ?? settings.ChatModel;
        long maxTokens = copy.MaxOutputTokens ?? settings.MaxOutputTokens;

        copy.RawRepresentationFactory = settings.EnableRefusalFallback
            ? chat => {
                var request = callerFactory?.Invoke(chat) as Beta.MessageCreateParams
                    ?? new Beta.MessageCreateParams { Model = model, MaxTokens = maxTokens, Messages = [] };
                if (cache is not null && request.CacheControl is null)
                    request = request with { CacheControl = cache.Ttl is null ? new Beta.BetaCacheControlEphemeral() : new Beta.BetaCacheControlEphemeral { Ttl = Beta.Ttl.Ttl1h } };
                if (effort is { } level && request.OutputConfig?.Effort is null)
                    request = request with { OutputConfig = (request.OutputConfig ?? new Beta.BetaOutputConfig()) with { Effort = ToBeta(level) } };
                if (request.Fallbacks is null)
                    request = request with { Fallbacks = new Beta.Default(), Betas = [.. request.Betas ?? [], AnthropicBeta.ServerSideFallback2026_07_01] };
                return request;
            }
            : chat => {
                var request = callerFactory?.Invoke(chat) as Stable.MessageCreateParams
                    ?? new Stable.MessageCreateParams { Model = model, MaxTokens = maxTokens, Messages = [] };
                if (cache is not null && request.CacheControl is null)
                    request = request with { CacheControl = cache };
                if (effort is { } level && request.OutputConfig?.Effort is null)
                    request = request with { OutputConfig = (request.OutputConfig ?? new Stable.OutputConfig()) with { Effort = ToStable(level) } };
                return request;
            };
        return (messages, copy);
    }

    /// <summary>
    /// Whether the caller has placed cache markers of its own.
    /// </summary>
    /// <param name="messages">The caller's messages.</param>
    /// <param name="options">The caller's options.</param>
    /// <returns><see langword="true" /> when a message or a tool carries a marker.</returns>
    private static bool HasMarkers(IReadOnlyList<ChatMessage> messages, ChatOptions options) =>
        messages.Any(message => message.Contents.Any(content => content.AdditionalProperties?.ContainsKey(MarkerKey) is true))
        || (options.Tools?.Any(tool => tool.AdditionalProperties.ContainsKey(nameof(Stable.Tool.CacheControl))) ?? false);

    /// <summary>
    /// Puts a cache marker at the end of the instructions. The service places tools before them, so it covers both.
    /// </summary>
    /// <param name="messages">The caller's messages.</param>
    /// <param name="options">A copy of the caller's options, whose instructions move into the messages.</param>
    /// <param name="cache">The marker.</param>
    /// <returns>The messages, starting with the marked instructions when there are any.</returns>
    private static IEnumerable<ChatMessage> MarkInstructions(IReadOnlyList<ChatMessage> messages, ChatOptions options, Stable.CacheControlEphemeral cache) {
        var leading = messages.TakeWhile(message => message.Role == ChatRole.System).ToList();
        var contents = leading.SelectMany(message => message.Contents).ToList();
        if (!string.IsNullOrWhiteSpace(options.Instructions)) {
            contents.Add(new TextContent(options.Instructions));
            options.Instructions = null;
        }

        // Only plain text is replaced. Anything else came from the caller in the SDK's own form.
        if (contents.LastOrDefault() is not TextContent { RawRepresentation: null } last || string.IsNullOrWhiteSpace(last.Text))
            return contents.Count == 0 ? messages : [new ChatMessage(ChatRole.System, contents), .. messages.Skip(leading.Count)];

        contents[^1] = new TextContent(last.Text) { AdditionalProperties = last.AdditionalProperties?.Clone() }.WithCacheControl(cache);
        return [new ChatMessage(ChatRole.System, contents), .. messages.Skip(leading.Count)];
    }

    /// <summary>
    /// Converts an effort level to the stable API's.
    /// </summary>
    /// <param name="effort">The level to convert.</param>
    /// <returns>The SDK's level.</returns>
    private static Stable.Effort ToStable(AnthropicEffort effort) => effort switch {
        AnthropicEffort.Low => Stable.Effort.Low,
        AnthropicEffort.Medium => Stable.Effort.Medium,
        AnthropicEffort.High => Stable.Effort.High,
        AnthropicEffort.ExtraHigh => Stable.Effort.Xhigh,
        AnthropicEffort.Max => Stable.Effort.Max,
        _ => throw new ArgumentOutOfRangeException(nameof(effort), effort, "Unknown effort."),
    };

    /// <summary>
    /// Converts an effort level to the beta API's.
    /// </summary>
    /// <param name="effort">The level to convert.</param>
    /// <returns>The SDK's level.</returns>
    private static Beta.Effort ToBeta(AnthropicEffort effort) => effort switch {
        AnthropicEffort.Low => Beta.Effort.Low,
        AnthropicEffort.Medium => Beta.Effort.Medium,
        AnthropicEffort.High => Beta.Effort.High,
        AnthropicEffort.ExtraHigh => Beta.Effort.Xhigh,
        AnthropicEffort.Max => Beta.Effort.Max,
        _ => throw new ArgumentOutOfRangeException(nameof(effort), effort, "Unknown effort."),
    };
}
