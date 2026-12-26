// ============================================================================
// Meridian
// File: ToolLoop.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// The loop in which an agent's model asks for tools and gets their results,
// set up from MeridianAgentOptions: how many rounds it may take, what the
// model hears about a failed tool, and results sent as compact JSON.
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

using System.Text.Encodings.Web;
using System.Text.Json;
using Meridian.Agents.Agents;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Meridian.Agents.Tools;

/// <summary>
/// Builds the tool loop of an agent.
/// </summary>
internal static class ToolLoop {
    /// <summary>
    /// Where the tools of a request are kept while the loop handles it.
    /// </summary>
    private const string ToolsKey = "meridian:tools";

    /// <summary>
    /// Compact, and with accents and other alphabets written as they are, because the model is billed for every character.
    /// </summary>
    private static readonly JsonSerializerOptions s_compact = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Wraps a chat client in a tool loop of its own, so that agents sharing the client don't share limits.
    /// </summary>
    /// <param name="chat">The chat client the agent talks to.</param>
    /// <param name="options">The agent's settings.</param>
    /// <param name="loggerFactory">The logger factory, or <see langword="null" />.</param>
    /// <param name="services">The service provider that tools may ask for.</param>
    /// <returns>The wrapped chat client.</returns>
    public static IChatClient Around(IChatClient chat, MeridianAgentOptions options, ILoggerFactory? loggerFactory, IServiceProvider services) {
        var loop = new FunctionInvokingChatClient(new LastRound(chat), loggerFactory, services) {
            IncludeDetailedErrors = options.IncludeToolErrorDetails,
            FunctionInvoker = async (call, cancellationToken) =>
                Compact(await call.Function.InvokeAsync(call.Arguments, cancellationToken).ConfigureAwait(false)),
        };
        if (options.MaxToolRounds is { } rounds)
            loop.MaximumIterationsPerRequest = rounds;
        if (options.MaxConsecutiveToolErrors is { } errors)
            loop.MaximumConsecutiveErrorsPerRequest = errors;
        return new Request(loop);
    }

    /// <summary>
    /// Turns a JSON result into compact text. Otherwise it is sent indented, with every value on its own line.
    /// </summary>
    /// <param name="result">The tool's result.</param>
    /// <returns>The text for JSON; any other result unchanged.</returns>
    private static object? Compact(object? result) => result switch {
        JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => result,
        JsonElement { ValueKind: JsonValueKind.String } text => text.GetString(),
        JsonElement json => JsonSerializer.Serialize(json, s_compact),
        _ => result,
    };

    /// <summary>
    /// Notes a request's tools before the loop starts, for <see cref="LastRound" />.
    /// </summary>
    /// <param name="loop">The tool loop.</param>
    private sealed class Request(IChatClient loop) : DelegatingChatClient(loop) {
        /// <inheritdoc />
        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            base.GetResponseAsync(messages, WithNote(options), cancellationToken);

        /// <inheritdoc />
        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            base.GetStreamingResponseAsync(messages, WithNote(options), cancellationToken);

        /// <summary>
        /// Copies the options and notes their tools.
        /// </summary>
        /// <param name="options">The request's options.</param>
        /// <returns>The copy, or the options themselves when there are no tools.</returns>
        private static ChatOptions? WithNote(ChatOptions? options) {
            if (options?.Tools is not { Count: > 0 } tools)
                return options;
            var copy = options.Clone();
            (copy.AdditionalProperties ??= [])[ToolsKey] = tools;
            return copy;
        }
    }

    /// <summary>
    /// When the rounds are used up, the loop asks for the answer with the tools removed. That changes the start of the
    /// request, which throws away the provider's prompt cache, and some providers reject a conversation whose tools are
    /// gone. This sends the same tools and says not to use them.
    /// </summary>
    /// <param name="chat">The chat client the loop talks to.</param>
    private sealed class LastRound(IChatClient chat) : DelegatingChatClient(chat) {
        /// <inheritdoc />
        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            base.GetResponseAsync(messages, WithTools(options), cancellationToken);

        /// <inheritdoc />
        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            base.GetStreamingResponseAsync(messages, WithTools(options), cancellationToken);

        /// <summary>
        /// Removes the note, and puts the tools back if the loop took them away.
        /// </summary>
        /// <param name="options">The options the loop sends.</param>
        /// <returns>The options for the provider.</returns>
        private static ChatOptions? WithTools(ChatOptions? options) {
            if (options?.AdditionalProperties?.TryGetValue(ToolsKey, out var noted) is not true || noted is not IList<AITool> tools)
                return options;
            var copy = options.Clone();
            copy.AdditionalProperties!.Remove(ToolsKey);
            if (copy.AdditionalProperties.Count == 0)
                copy.AdditionalProperties = null;
            if ((copy.Tools?.Count ?? 0) < tools.Count) {
                copy.Tools = [.. tools];
                copy.ToolMode = ChatToolMode.None;
            }
            return copy;
        }
    }
}
