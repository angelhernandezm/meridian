// ============================================================================
// Meridian
// File: MeridianAgentTests.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Tests for the agents that Meridian builds: chat options, tools and their
// results, the limits on the tool loop, and fallback providers, checked on the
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

using System.Text.Json;
using System.Text.Json.Serialization;
using Meridian.Agents.Agents;
using Meridian.Hosting;
using Meridian.Models.Providers;
using Meridian.Tests.Support;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Meridian.Tests.Agents;

/// <summary>
/// Tests for agents registered with <c>AddAgent</c>.
/// </summary>
public class MeridianAgentTests {
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed record City(string Name, int? Population, string[] Languages);

    private static AIAgent Agent(StandInService service, Action<MeridianAgentOptions> configure, Action<MeridianBuilder>? more = null, Action<ModelOptions>? model = null) {
        var services = new ServiceCollection();
        services.AddMeridian(options => {
            options.AddModel(settings => {
                settings.DefaultProvider = ModelProvider.Anthropic;
                settings.Anthropic.ApiKey = settings.OpenAI.ApiKey = "test-key";
                settings.Anthropic.BaseUrl = settings.OpenAI.BaseUrl = service.Url + "/v1";
                model?.Invoke(settings);
            });
            options.AddTool("lookup", (string city) => new City(city, null, ["español"]), "Looks up a city.");
            options.AddTool("broken", string () => throw new InvalidOperationException("The file is locked."));
            more?.Invoke(options);
            options.AddAgent("test", agent => {
                agent.Instructions = "Be brief.";
                configure(agent);
            });
        });
        return services.BuildServiceProvider().GetRequiredService<IMeridianAgentRegistry>().Get("test");
    }

    private static string ToolResult(ReceivedRequest request) {
        var content = request.Body["messages"]!.AsArray()[^1]!["content"]![0]!["content"]!;
        return content is System.Text.Json.Nodes.JsonArray blocks ? (string)blocks[0]!["text"]! : (string)content!;
    }

    [Fact]
    public async Task Chat_options_are_applied_and_merged() {
        using var service = new StandInService(StandInService.Anthropic());
        var extra = AIFunctionFactory.Create(() => "x", "extra");
        var agent = Agent(service, options => {
            options.ToolNames.Add("lookup");
            options.ChatOptions = new ChatOptions { MaxOutputTokens = 321, ModelId = "chosen", Instructions = "Be kind.", Tools = [extra] };
        });

        await agent.RunAsync("hi", cancellationToken: Token);

        var body = Assert.Single(service.Requests).Body;
        Assert.Equal(321, (int?)body["max_tokens"]);
        Assert.Equal("chosen", (string?)body["model"]);
        Assert.Equal("Be brief.\nBe kind.", (string?)body["system"]![0]!["text"]);
        Assert.Equal(["extra", "lookup"], body["tools"]!.AsArray().Select(tool => (string?)tool!["name"]));
    }

    [Fact]
    public async Task Agents_use_the_fallback_provider() {
        using var service = new StandInService(StandInService.Error(500), StandInService.OpenAI("from the second"));
        var agent = Agent(service, _ => { }, model: settings => {
            settings.FallbackProviders.Add(ModelProvider.OpenAI);
            settings.Pipeline.EnableRetry = true; // turns off the SDK's own retries, so the second request is the fallback
        });

        Assert.Equal("from the second", (await agent.RunAsync("hi", cancellationToken: Token)).Text);
    }

    [Fact]
    public async Task Tool_results_are_compact_json() {
        using var service = new StandInService(StandInService.AnthropicTool("lookup", new { city = "Málaga" }), StandInService.Anthropic("done"));

        var response = await Agent(service, options => options.ToolNames.Add("lookup")).RunAsync("hi", cancellationToken: Token);

        Assert.Equal("done", response.Text);
        Assert.Equal("""{"name":"Málaga","languages":["español"]}""", ToolResult(service.Requests[1]));
    }

    [Fact]
    public async Task Tool_json_options_are_used() {
        using var service = new StandInService(StandInService.AnthropicTool("custom", new { city = "Lima" }), StandInService.Anthropic("done"));
        var json = new JsonSerializerOptions(AIJsonUtilities.DefaultOptions) { PropertyNamingPolicy = JsonNamingPolicy.KebabCaseUpper, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        await Agent(service, options => options.ToolNames.Add("custom"),
            more: options => options.AddTool("custom", (string city) => new City(city, null, []), "Looks up a city.", json)).RunAsync("hi", cancellationToken: Token);

        Assert.Equal("""{"NAME":"Lima","LANGUAGES":[]}""", ToolResult(service.Requests[1]));
    }

    [Fact]
    public async Task Text_results_are_sent_as_they_are() {
        using var service = new StandInService(StandInService.AnthropicTool("say", new { }), StandInService.Anthropic("done"));

        await Agent(service, options => options.ToolNames.Add("say"), more: options => options.AddTool("say", () => "a \"quoted\" word")).RunAsync("hi", cancellationToken: Token);

        Assert.Equal("a \"quoted\" word", ToolResult(service.Requests[1]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Last_round_keeps_the_tools_but_forbids_them(int rounds) {
        // This model never stops asking for tools by itself.
        using var service = new StandInService(StandInService.AnthropicTool("lookup", new { city = "Lima" }));

        await Agent(service, options => {
            options.ToolNames.Add("lookup");
            options.MaxToolRounds = rounds;
        }).RunAsync("hi", cancellationToken: Token);

        var requests = service.Requests;
        Assert.Equal(rounds + 1, requests.Length);
        Assert.Equal("none", (string?)requests[^1].Body["tool_choice"]!["type"]);
        Assert.NotEqual("none", (string?)requests[^2].Body["tool_choice"]?["type"]);
        Assert.All(requests, request => Assert.Equal(requests[0].Body["tools"]!.ToJsonString(), request.Body["tools"]!.ToJsonString()));
    }

    [Fact]
    public async Task Streaming_has_the_same_limits_caching_and_results() {
        using var service = new StandInService(
            StandInService.Streamed(StandInService.AnthropicTool("lookup", new { city = "Lima" })),
            StandInService.Streamed(StandInService.Anthropic("done")));
        var agent = Agent(service, options => {
            options.ToolNames.Add("lookup");
            options.MaxToolRounds = 1;
        });

        var text = "";
        await foreach (var update in agent.RunStreamingAsync("hi", cancellationToken: Token))
            text += update.Text;

        var requests = service.Requests;
        Assert.Equal("done", text);
        Assert.Equal(2, requests.Length);
        Assert.Contains("\"name\":\"Lima\"", ToolResult(requests[1]));
        Assert.Equal("none", (string?)requests[1].Body["tool_choice"]!["type"]);
        Assert.All(requests, request => {
            Assert.True((bool?)request.Body["stream"]);
            Assert.NotNull(request.Body["cache_control"]);
            Assert.NotNull(request.Body["system"]![0]!["cache_control"]);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_tools_say_why_only_when_asked_to(bool details) {
        using var service = new StandInService(StandInService.AnthropicTool("broken", new { }), StandInService.Anthropic("done"));

        await Agent(service, options => {
            options.ToolNames.Add("broken");
            options.IncludeToolErrorDetails = details;
        }).RunAsync("hi", cancellationToken: Token);

        Assert.Equal(details, ToolResult(service.Requests[1]).Contains("The file is locked."));
    }

    [Fact]
    public async Task Stops_after_too_many_failures_in_a_row() {
        using var service = new StandInService(StandInService.AnthropicTool("broken", new { }));
        var agent = Agent(service, options => {
            options.ToolNames.Add("broken");
            options.MaxConsecutiveToolErrors = 1;
        });

        await Assert.ThrowsAnyAsync<Exception>(() => agent.RunAsync("hi", cancellationToken: Token));

        Assert.Equal(2, service.Requests.Length);
    }

    [Fact]
    public async Task Callers_can_still_reach_the_tool_loop() {
        using var service = new StandInService(StandInService.AnthropicTool("lookup", new { city = "Lima" }), StandInService.Anthropic("done"));
        var agent = Agent(service, options => options.ToolNames.Add("lookup"));
        var loop = agent.GetService<FunctionInvokingChatClient>();

        Assert.NotNull(loop);
        loop.FunctionInvoker = (_, _) => ValueTask.FromResult<object?>("replaced");
        await agent.RunAsync("hi", cancellationToken: Token);

        Assert.Equal("replaced", ToolResult(service.Requests[1]));
    }

    [Fact]
    public async Task Remembers_the_session() {
        using var service = new StandInService(StandInService.Anthropic("first"), StandInService.Anthropic("second"));
        var agent = Agent(service, options => options.ToolNames.Add("lookup"));
        var session = await agent.CreateSessionAsync(Token);

        await agent.RunAsync("one", session, cancellationToken: Token);
        await agent.RunAsync("two", session, cancellationToken: Token);

        Assert.Equal(3, service.Requests[1].Body["messages"]!.AsArray().Count);
    }

    [Fact]
    public async Task Search_tool_works_without_embeddings() {
        using var service = new StandInService(StandInService.AnthropicTool("search", new { query = "refunds", topK = 5 }), StandInService.Anthropic("done"));
        var agent = Agent(service, options => options.EnableSearchTool = true, more: options => options
            .AddSemanticStore(_ => {
                var store = new Meridian.Knowledge.SemanticStore.InMemorySemanticStore();
                store.UpsertAsync(new("1", [], "Refunds take five days."), Token).GetAwaiter().GetResult();
                return store;
            })
            .AddKeywordRetrieval());

        await agent.RunAsync("hi", cancellationToken: Token);

        Assert.Contains("Refunds take five days.", ToolResult(service.Requests[1]));
    }
}
