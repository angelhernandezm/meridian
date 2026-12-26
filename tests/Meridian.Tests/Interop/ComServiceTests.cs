// ============================================================================
// Meridian
// File: ComServiceTests.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Tests for the COM classes, called as ordinary .NET objects against a stand-
// in service: background requests, cancelling, tools and agents registered by
// the caller, and settings from environment variables.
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

using System.Diagnostics;
using Meridian.Interop.Com.Classes;
using Meridian.Interop.Com.Configuration;
using Meridian.Models.Providers;
using Meridian.Tests.Support;
using Xunit;

namespace Meridian.Tests.Interop;

/// <summary>
/// Tests for the COM surface. They share the process's environment variables, so they run one after another.
/// </summary>
public sealed class ComServiceTests : IDisposable {
    private const string WeatherSchema = """{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""";

    private static readonly TimeSpan s_slow = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, string?> _before = [];
    private StandInService? _service;

    /// <inheritdoc />
    public void Dispose() {
        _service?.Dispose();
        foreach (var (name, value) in _before)
            Environment.SetEnvironmentVariable(name, value);
        MeridianComHost.Reset();
    }

    private void Set(string name, string? value) {
        _before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
        MeridianComHost.Reset();
    }

    private StandInService Serve(params StandInResponse[] responses) {
        _service = new StandInService(responses);
        Set("MERIDIAN_DEFAULT_PROVIDER", "Anthropic");
        Set("MERIDIAN_ANTHROPIC_API_KEY", "test-key");
        Set("MERIDIAN_ANTHROPIC_BASE_URL", _service.Url);
        return _service;
    }

    [Fact]
    public void Chat_replies_and_reports_a_cut_off_reply() {
        var service = Serve(StandInService.Anthropic("hello"), StandInService.Anthropic("hel", "max_tokens"));
        var chat = new MeridianChatService();

        Assert.Equal("hello", chat.Chat("hi"));
        Assert.Equal("stop", chat.LastFinishReason);
        Assert.Equal("hel", chat.ChatWithInstructions("Be brief.", "hi"));
        Assert.Equal("length", chat.LastFinishReason);
        Assert.Null(service.Requests[0].Body["system"]);
        Assert.Equal("Be brief.", (string?)service.Requests[1].Body["system"]![0]!["text"]);
    }

    [Fact]
    public void Chat_in_the_background() {
        Serve(StandInService.Anthropic("hello") with { Delay = TimeSpan.FromMilliseconds(400) });
        var chat = new MeridianChatService();

        var id = chat.StartChat("", "hi");

        Assert.Equal("running", chat.WaitForReply(id, 0));
        Assert.Contains("still running", Assert.Throws<InvalidOperationException>(() => chat.GetReply(id)).Message);
        Assert.Equal("completed", new MeridianChatService().WaitForReply(id, -1));
        Assert.Equal("hello", chat.GetReply(id));
        Assert.Equal("stop", chat.GetFinishReason(id));
        chat.CloseChat(id);
        chat.CloseChat(id);
        Assert.Throws<InvalidOperationException>(() => chat.GetReply(id));
    }

    [Fact]
    public void Chat_can_be_cancelled() {
        Serve(StandInService.Anthropic() with { Delay = s_slow });
        var chat = new MeridianChatService();
        var watch = Stopwatch.StartNew();
        var id = chat.StartChat("", "hi");
        Assert.Equal("running", chat.WaitForReply(id, 300));

        chat.CancelChat(id);

        Assert.Equal("cancelled", chat.WaitForReply(id, 0));
        Assert.Contains("cancelled", Assert.Throws<InvalidOperationException>(() => chat.GetReply(id)).Message);
        Assert.True(watch.Elapsed < s_slow);
    }

    [Fact]
    public void Errors_keep_their_message() {
        Serve(StandInService.Error(401));
        var chat = new MeridianChatService();

        Assert.Contains("scripted error", Assert.ThrowsAny<Exception>(() => chat.Chat("hi")).Message);
        var id = chat.StartChat("", "hi");
        Assert.Equal("failed", chat.WaitForReply(id, -1));
        Assert.Contains("scripted error", Assert.ThrowsAny<Exception>(() => chat.GetReply(id)).Message);
    }

    [Fact]
    public void Setup_errors_appear_on_use_and_not_on_creation() {
        Serve(StandInService.Anthropic());
        Set("MERIDIAN_ANTHROPIC_API_KEY", null);
        MeridianChatService chat = new();
        MeridianAgentService agents = new();
        MeridianEmbeddingService embeddings = new();
        Meridian.Interop.Com.Classes.MeridianImageService images = new();

        Assert.Contains("ApiKey", Assert.Throws<InvalidOperationException>(() => chat.Chat("hi")).Message);
        Assert.Contains("ApiKey", Assert.Throws<InvalidOperationException>(() => agents.CreateSession("assistant")).Message);
        Assert.Contains("ApiKey", Assert.Throws<InvalidOperationException>(() => embeddings.GetEmbedding("hi")).Message);
        Assert.Contains("ApiKey", Assert.Throws<InvalidOperationException>(() => images.Generate("hi", 1, 1)).Message);
    }

    [Fact]
    public void Memory_and_the_assistant_work_with_only_an_anthropic_key() {
        var service = Serve(StandInService.AnthropicTool("search", new { query = "office", topK = 5 }), StandInService.Anthropic("In Madrid."));
        var memory = new MeridianMemoryService();
        var id = memory.Remember("The office is in Madrid.");
        memory.Remember("The customer prefers email.");
        var agents = new MeridianAgentService();

        Assert.Equal(["The office is in Madrid."], memory.Recall("Which office?", 5));
        Assert.Equal("In Madrid.", agents.Run(agents.CreateSession("assistant"), "Where is the office?"));
        Assert.Contains("The office is in Madrid.", service.Requests[1].Text);
        memory.Forget(id);
        Assert.Empty(memory.Recall("Which office?", 5));
    }

    [Fact]
    public void Agent_uses_a_tool_of_the_caller() {
        var service = Serve(StandInService.AnthropicTool("get_weather", new { city = "Málaga" }), StandInService.Anthropic("It is sunny."));
        var agents = new MeridianAgentService();
        agents.RegisterTool("get_weather", "Gets the weather.", WeatherSchema);
        agents.RegisterAgent("weather", "Talk about the weather.", "get_weather");
        var session = agents.CreateSession("Weather");

        agents.StartRun(session, "Weather?");

        Assert.Equal("tool", agents.WaitForRun(session, -1));
        Assert.Equal("get_weather", agents.GetToolName(session));
        Assert.Equal("""{"city":"Málaga"}""", agents.GetToolArguments(session));
        Assert.Contains("get_weather", Assert.Throws<InvalidOperationException>(() => agents.GetReply(session)).Message);
        Assert.Throws<InvalidOperationException>(() => agents.StartRun(session, "Again?"));
        agents.SubmitToolResult(session, "Sunny");
        Assert.Equal("completed", agents.WaitForRun(session, -1));
        Assert.Equal("It is sunny.", agents.GetReply(session));
        Assert.Equal("stop", agents.GetFinishReason(session));
        Assert.Throws<InvalidOperationException>(() => agents.SubmitToolResult(session, "Late"));

        var body = service.Requests[1].Body;
        Assert.Equal("Talk about the weather.", (string?)body["system"]![0]!["text"]);
        Assert.Equal("city", (string?)body["tools"]![0]!["input_schema"]!["required"]![0]);
        Assert.Contains("Sunny", body["messages"]!.AsArray()[^1]!.ToJsonString());
    }

    [Fact]
    public void Run_waiting_for_a_tool_can_be_cancelled_and_the_session_goes_on() {
        Serve(StandInService.AnthropicTool("get_weather", new { city = "Lima" }), StandInService.Anthropic("Fine."));
        var agents = new MeridianAgentService();
        agents.RegisterTool("get_weather", "Gets the weather.", WeatherSchema);
        agents.RegisterAgent("weather", "", "get_weather");
        var session = agents.CreateSession("weather");
        agents.StartRun(session, "Weather?");
        Assert.Equal("tool", agents.WaitForRun(session, -1));

        agents.CancelRun(session);

        Assert.Equal("cancelled", agents.WaitForRun(session, 0));
        agents.StartRun(session, "Never mind.");
        Assert.Equal("completed", agents.WaitForRun(session, -1));
        Assert.Equal("Fine.", agents.GetReply(session));
    }

    [Fact]
    public void Blocking_run_refuses_agents_with_tools_of_the_caller() {
        Serve(StandInService.Anthropic());
        var agents = new MeridianAgentService();
        agents.RegisterTool("get_weather", "Gets the weather.", WeatherSchema);
        agents.RegisterAgent("weather", "", "get_weather");
        agents.RegisterAgent("plain", "", "");

        Assert.Contains("StartRun", Assert.Throws<InvalidOperationException>(() => agents.Run(agents.CreateSession("weather"), "hi")).Message);
        Assert.Equal("ok", agents.Run(agents.CreateSession("plain"), "hi"));
    }

    [Fact]
    public void Wrong_registrations_are_explained() {
        var agents = new MeridianAgentService();

        Assert.Contains("aren't valid JSON", Assert.Throws<ArgumentException>(() => agents.RegisterTool("t", "", "{oops")).Message);
        Assert.Contains("JSON Schema object", Assert.Throws<ArgumentException>(() => agents.RegisterTool("t", "", "[1]")).Message);
        Assert.Contains("needs a name", Assert.Throws<ArgumentException>(() => agents.RegisterTool("", "", "")).Message);
        Assert.Contains("unknown tool \"nothing\"", Assert.Throws<InvalidOperationException>(() => agents.RegisterAgent("a", "", "nothing")).Message);
    }

    [Theory]
    [InlineData("MERIDIAN_DEFAULT_PROVIDER", "Antropic")]
    [InlineData("MERIDIAN_EMBEDDINGS_PROVIDER", "Anthropic")]
    [InlineData("MERIDIAN_TIMEOUT_SECONDS", "soon")]
    [InlineData("MERIDIAN_ANTHROPIC_EFFORT", "huge")]
    public void Wrong_settings_are_named(string name, string value) {
        Serve(StandInService.Anthropic());
        Set(name, value);

        var error = Assert.Throws<InvalidOperationException>(() => new MeridianChatService().Chat("hi"));

        Assert.Contains(name, error.Message);
        Assert.Contains(value, error.Message);
    }

    [Fact]
    public void Settings_are_applied() {
        Set("MERIDIAN_EMBEDDINGS_PROVIDER", "openai");
        Set("MERIDIAN_TIMEOUT_SECONDS", "42");
        Set("MERIDIAN_DEFAULT_PROVIDER", "Anthropic");
        Set("MERIDIAN_OPENAI_BASE_URL", "http://localhost:1/v1");
        Set("MERIDIAN_ANTHROPIC_EFFORT", "medium");
        Set("MERIDIAN_ANTHROPIC_MAX_OUTPUT_TOKENS", "2000");
        Set("MERIDIAN_ANTHROPIC_PROMPT_CACHING", "OneHour");
        var options = new ModelOptions();

        ComInteropConfigurator.Apply(options);

        Assert.Equal(TimeSpan.FromSeconds(42), options.DefaultTimeout);
        Assert.Equal("http://localhost:1/v1", options.OpenAI.BaseUrl);
        Assert.Equal(AnthropicEffort.Medium, options.Anthropic.Effort);
        Assert.Equal(2000, options.Anthropic.MaxOutputTokens);
        Assert.Equal(AnthropicPromptCaching.OneHour, options.Anthropic.PromptCaching);
        Assert.True(ComInteropConfigurator.TryGetEmbeddingsProvider(options, out var provider));
        Assert.Equal(ModelProvider.OpenAI, provider);
        Set("MERIDIAN_EMBEDDINGS_PROVIDER", null);
        Assert.False(ComInteropConfigurator.TryGetEmbeddingsProvider(options, out _));
    }
}
