// ============================================================================
// Meridian
// File: AnthropicChatClientTests.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Tests for the connection to Anthropic's own API: the address, prompt
// caching, effort, and the fallback for declined requests, checked on the
// requests that a stand-in service receives.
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

using System.Text.Json.Nodes;
using Anthropic.Models.Messages;
using Meridian.Models.Providers;
using Meridian.Tests.Support;
using Microsoft.Extensions.AI;
using Xunit;

namespace Meridian.Tests.Models;

/// <summary>
/// Tests for the requests Meridian sends to Anthropic.
/// </summary>
public class AnthropicChatClientTests {
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IChatClient Connect(StandInService service, Action<ModelOptions.AnthropicOptions>? configure = null) {
        var options = new ModelOptions { DefaultProvider = ModelProvider.Anthropic };
        options.Anthropic.ApiKey = "test-key";
        options.Anthropic.BaseUrl = service.Url + "/v1";
        configure?.Invoke(options.Anthropic);
        return ModelClientBuilder.Build(options).Chat;
    }

    private static async Task<JsonNode> SendAsync(Action<ModelOptions.AnthropicOptions>? configure = null, ChatOptions? options = null, params ChatMessage[] messages) {
        using var service = new StandInService(StandInService.Anthropic());
        await Connect(service, configure).GetResponseAsync(messages.Length > 0 ? messages : [new(ChatRole.User, "hi")], options, Token);
        return Assert.Single(service.Requests).Body;
    }

    /// <summary>
    /// Counts the cache markers in a request.
    /// </summary>
    private static int Markers(JsonNode body) => body.ToJsonString().Split("\"cache_control\"").Length - 1;

    [Fact]
    public async Task Uses_the_messages_api_with_the_defaults() {
        using var service = new StandInService(StandInService.Anthropic("hello"));

        var response = await Connect(service).GetResponseAsync("hi", cancellationToken: Token);

        var request = Assert.Single(service.Requests);
        Assert.Equal("hello", response.Text);
        Assert.Equal("/v1/messages", request.Path);
        Assert.Equal("Bearer test-key", request.Headers["Authorization"]);
        Assert.Equal(ModelDefaults.AnthropicDefaultChatModel, (string?)request.Body["model"]);
        Assert.Equal(ModelDefaults.AnthropicMaxOutputTokens, (int?)request.Body["max_tokens"]);
        Assert.Null(request.Body["output_config"]);
        Assert.Null(request.Body["fallbacks"]);
    }

    [Fact]
    public async Task Marks_the_instructions_and_the_conversation_for_caching() {
        var body = await SendAsync(options: new ChatOptions { Instructions = "Be brief." });

        Assert.Equal("ephemeral", (string?)body["cache_control"]!["type"]);
        var system = Assert.Single(body["system"]!.AsArray())!;
        Assert.Equal("Be brief.", (string?)system["text"]);
        Assert.Equal("ephemeral", (string?)system["cache_control"]!["type"]);
        Assert.Equal(2, Markers(body));
    }

    [Fact]
    public async Task Marks_only_the_last_of_several_instructions_and_keeps_their_order() {
        var body = await SendAsync(options: new ChatOptions { Instructions = "Third." },
            messages: [new(ChatRole.System, "First."), new(ChatRole.System, "Second."), new(ChatRole.User, "hi")]);

        Assert.Equal(["First.", "Second.", "Third."], body["system"]!.AsArray().Select(block => (string?)block!["text"]));
        Assert.NotNull(body["system"]![2]!["cache_control"]);
        Assert.Equal(2, Markers(body));
    }

    [Fact]
    public async Task Marks_the_conversation_alone_without_instructions() {
        var body = await SendAsync();

        Assert.NotNull(body["cache_control"]);
        Assert.Equal(1, Markers(body));
    }

    [Fact]
    public async Task Can_keep_the_cache_for_an_hour() {
        var body = await SendAsync(settings => settings.PromptCaching = AnthropicPromptCaching.OneHour, new ChatOptions { Instructions = "Be brief." });

        Assert.Equal("1h", (string?)body["cache_control"]!["ttl"]);
        Assert.Equal("1h", (string?)body["system"]![0]!["cache_control"]!["ttl"]);
    }

    [Fact]
    public async Task Can_turn_caching_off() {
        var body = await SendAsync(settings => settings.PromptCaching = AnthropicPromptCaching.Off, new ChatOptions { Instructions = "Be brief." });

        Assert.Equal(0, Markers(body));
        Assert.Equal("Be brief.", (string?)body["system"]![0]!["text"]);
    }

    [Fact]
    public async Task Leaves_caching_to_a_caller_that_marks_a_message() {
        var marked = new TextContent("A long document.").WithCacheControl(new CacheControlEphemeral());

        var body = await SendAsync(options: new ChatOptions { Instructions = "Be brief." }, messages: [new(ChatRole.User, [marked, new TextContent("Summarize it.")])]);

        Assert.Equal(1, Markers(body));
        Assert.NotNull(body["messages"]![0]!["content"]![0]!["cache_control"]);
    }

    [Fact]
    public async Task Leaves_caching_to_a_caller_that_marks_a_tool() {
        var tool = AIFunctionFactory.Create(() => "x", new AIFunctionFactoryOptions {
            Name = "marked",
            AdditionalProperties = new Dictionary<string, object?> { [nameof(Tool.CacheControl)] = new CacheControlEphemeral() },
        });

        var body = await SendAsync(options: new ChatOptions { Instructions = "Be brief.", Tools = [tool] });

        Assert.Equal(1, Markers(body));
        Assert.NotNull(body["tools"]![0]!["cache_control"]);
    }

    [Fact]
    public async Task Does_not_change_the_callers_messages_and_options() {
        var system = new ChatMessage(ChatRole.System, "First.");
        var options = new ChatOptions { Instructions = "Second." };

        await SendAsync(options: options, messages: [system, new(ChatRole.User, "hi")]);

        Assert.Equal("First.", system.Text);
        Assert.Null(system.Contents[0].AdditionalProperties);
        Assert.Equal("Second.", options.Instructions);
        Assert.Null(options.RawRepresentationFactory);
    }

    [Fact]
    public async Task Keeps_the_start_of_the_request_identical_between_turns() {
        var tool = AIFunctionFactory.Create((string city) => city, "lookup");
        var options = new ChatOptions { Instructions = "Be brief.", Tools = [tool] };

        var first = await SendAsync(options: options, messages: [new(ChatRole.User, "one")]);
        var second = await SendAsync(options: options, messages: [new(ChatRole.User, "one"), new(ChatRole.Assistant, "1"), new(ChatRole.User, "two")]);

        Assert.Equal(first["tools"]!.ToJsonString(), second["tools"]!.ToJsonString());
        Assert.Equal(first["system"]!.ToJsonString(), second["system"]!.ToJsonString());
        Assert.Equal(first["messages"]![0]!.ToJsonString(), second["messages"]![0]!.ToJsonString());
    }

    [Fact]
    public async Task Reports_the_reused_tokens() {
        using var service = new StandInService(StandInService.Anthropic());

        var response = await Connect(service).GetResponseAsync("hi", cancellationToken: Token);

        Assert.Equal(100, response.Usage!.CachedInputTokenCount);
    }

    [Theory]
    [InlineData(AnthropicEffort.Low, "low")]
    [InlineData(AnthropicEffort.Medium, "medium")]
    [InlineData(AnthropicEffort.High, "high")]
    [InlineData(AnthropicEffort.ExtraHigh, "xhigh")]
    [InlineData(AnthropicEffort.Max, "max")]
    public async Task Sends_the_effort(AnthropicEffort effort, string expected) {
        var stable = await SendAsync(settings => settings.Effort = effort);
        var beta = await SendAsync(settings => (settings.Effort, settings.EnableRefusalFallback) = (effort, true));

        Assert.Equal(expected, (string?)stable["output_config"]!["effort"]);
        Assert.Equal(expected, (string?)beta["output_config"]!["effort"]);
    }

    [Fact]
    public async Task Effort_on_the_call_wins() {
        var body = await SendAsync(settings => settings.Effort = AnthropicEffort.Max, new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } });

        Assert.Equal("low", (string?)body["output_config"]!["effort"]);
    }

    [Fact]
    public async Task Model_and_length_on_the_call_win() {
        var body = await SendAsync(options: new ChatOptions { ModelId = "another-model", MaxOutputTokens = 77 });

        Assert.Equal("another-model", (string?)body["model"]);
        Assert.Equal(77, (int?)body["max_tokens"]);
    }

    [Fact]
    public async Task Leaves_out_the_sampling_options_that_the_service_rejects() {
        var body = await SendAsync(options: new ChatOptions { Temperature = 0.5f, TopP = 0.5f, TopK = 5 });

        Assert.Null(body["temperature"]);
        Assert.Null(body["top_p"]);
        Assert.Null(body["top_k"]);
    }

    [Fact]
    public async Task Refusal_fallback_is_sent_with_its_beta_header_and_caching() {
        using var service = new StandInService(StandInService.Anthropic());

        await Connect(service, settings => settings.EnableRefusalFallback = true).GetResponseAsync("hi", new ChatOptions { Instructions = "Be brief." }, Token);

        var request = Assert.Single(service.Requests);
        Assert.Equal("default", (string?)request.Body["fallbacks"]);
        Assert.Contains("server-side-fallback-2026-07-01", request.Headers["anthropic-beta"]);
        Assert.Equal(2, Markers(request.Body));
        Assert.Equal(ModelDefaults.AnthropicMaxOutputTokens, (int?)request.Body["max_tokens"]);
    }

    [Theory]
    [InlineData("end_turn", "stop")]
    [InlineData("max_tokens", "length")]
    [InlineData("refusal", "content_filter")]
    public async Task Reports_why_the_model_stopped(string sent, string expected) {
        using var service = new StandInService(StandInService.Anthropic("partial", sent));

        var response = await Connect(service).GetResponseAsync("hi", cancellationToken: Token);

        Assert.Equal(expected, response.FinishReason?.Value);
    }

    [Fact]
    public async Task Can_still_use_the_compatible_endpoint() {
        using var service = new StandInService(StandInService.OpenAI());

        await Connect(service, settings => settings.UseOpenAICompatibleEndpoint = true).GetResponseAsync("hi", cancellationToken: Token);

        Assert.Equal("/v1/chat/completions", Assert.Single(service.Requests).Path);
    }
}
