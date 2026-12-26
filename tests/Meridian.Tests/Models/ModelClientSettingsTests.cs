// ============================================================================
// Meridian
// File: ModelClientSettingsTests.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Tests for the settings every provider shares: the address, the timeout,
// retries, fallback providers and a client of the caller's own.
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
using Meridian.Models.Providers;
using Meridian.Tests.Support;
using Microsoft.Extensions.AI;
using Xunit;

namespace Meridian.Tests.Models;

/// <summary>
/// Tests for how <see cref="ModelOptions" /> reaches the clients.
/// </summary>
public class ModelClientSettingsTests {
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ModelOptions Options(ModelProvider provider, StandInService service) {
        var options = new ModelOptions { DefaultProvider = provider };
        options.OpenAI.ApiKey = options.Anthropic.ApiKey = "test-key";
        options.OpenAI.BaseUrl = options.Anthropic.BaseUrl = service.Url + "/v1";
        options.Pipeline.EnableRetry = true;
        options.Pipeline.MaxRetries = 2;
        options.Pipeline.RetryBaseDelay = TimeSpan.FromMilliseconds(1);
        return options;
    }

    private static StandInResponse Ok(ModelProvider provider) => provider == ModelProvider.OpenAI ? StandInService.OpenAI() : StandInService.Anthropic();

    [Fact]
    public async Task OpenAI_base_url_is_used() {
        using var service = new StandInService(StandInService.OpenAI("hello"));

        var response = await new ModelClientResolver(Options(ModelProvider.OpenAI, service)).Resolve(ModelProvider.Auto).Chat.GetResponseAsync("hi", cancellationToken: Token);

        Assert.Equal("hello", response.Text);
        Assert.Equal("/v1/chat/completions", Assert.Single(service.Requests).Path);
    }

    [Theory]
    [InlineData(ModelProvider.OpenAI, 400)]
    [InlineData(ModelProvider.OpenAI, 401)]
    [InlineData(ModelProvider.Anthropic, 400)]
    [InlineData(ModelProvider.Anthropic, 401)]
    [InlineData(ModelProvider.Anthropic, 404)]
    public async Task Hopeless_errors_are_not_retried(ModelProvider provider, int status) {
        using var service = new StandInService(StandInService.Error(status));
        var chat = new ModelClientResolver(Options(provider, service)).Resolve(ModelProvider.Auto).Chat;

        await Assert.ThrowsAnyAsync<Exception>(() => chat.GetResponseAsync("hi", cancellationToken: Token));

        Assert.Single(service.Requests);
    }

    [Theory]
    [InlineData(ModelProvider.OpenAI, 408)]
    [InlineData(ModelProvider.OpenAI, 429)]
    [InlineData(ModelProvider.OpenAI, 503)]
    [InlineData(ModelProvider.Anthropic, 408)]
    [InlineData(ModelProvider.Anthropic, 429)]
    [InlineData(ModelProvider.Anthropic, 529)]
    public async Task Transient_errors_are_retried_by_one_layer_only(ModelProvider provider, int status) {
        using var service = new StandInService(StandInService.Error(status));
        var chat = new ModelClientResolver(Options(provider, service)).Resolve(ModelProvider.Auto).Chat;

        await Assert.ThrowsAnyAsync<Exception>(() => chat.GetResponseAsync("hi", cancellationToken: Token));

        Assert.Equal(3, service.Requests.Length);
    }

    [Theory]
    [InlineData(ModelProvider.OpenAI)]
    [InlineData(ModelProvider.Anthropic)]
    public async Task Waits_as_long_as_the_service_asks(ModelProvider provider) {
        using var service = new StandInService(StandInService.Error(429, retryAfter: "1"), Ok(provider));
        var chat = new ModelClientResolver(Options(provider, service)).Resolve(ModelProvider.Auto).Chat;

        var watch = Stopwatch.StartNew();
        await chat.GetResponseAsync("hi", cancellationToken: Token);

        Assert.InRange(watch.ElapsedMilliseconds, 950, 20_000);
        Assert.Equal(2, service.Requests.Length);
    }

    [Theory]
    [InlineData(ModelProvider.OpenAI)]
    [InlineData(ModelProvider.Anthropic)]
    public async Task Gives_up_when_the_service_asks_for_too_long_a_wait(ModelProvider provider) {
        using var service = new StandInService(StandInService.Error(429, retryAfter: "3600"));
        var chat = new ModelClientResolver(Options(provider, service)).Resolve(ModelProvider.Auto).Chat;

        await Assert.ThrowsAnyAsync<Exception>(() => chat.GetResponseAsync("hi", cancellationToken: Token));

        Assert.Single(service.Requests);
    }

    [Theory]
    [InlineData(ModelProvider.OpenAI)]
    [InlineData(ModelProvider.Anthropic)]
    public async Task Timeout_is_applied(ModelProvider provider) {
        using var service = new StandInService(Ok(provider) with { Delay = TimeSpan.FromSeconds(30) });
        var options = Options(provider, service);
        options.DefaultTimeout = TimeSpan.FromMilliseconds(300);
        options.Pipeline.MaxRetries = 0;
        var chat = new ModelClientResolver(options).Resolve(ModelProvider.Auto).Chat;

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<Exception>(() => chat.GetResponseAsync("hi", cancellationToken: Token));

        Assert.InRange(watch.ElapsedMilliseconds, 0, 10_000);
    }

    [Fact]
    public async Task Cancellation_is_not_retried() {
        using var service = new StandInService(StandInService.Anthropic() with { Delay = TimeSpan.FromSeconds(30) });
        var chat = new ModelClientResolver(Options(ModelProvider.Anthropic, service)).Resolve(ModelProvider.Auto).Chat;
        using var cancellation = new CancellationTokenSource(500);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => chat.GetResponseAsync("hi", cancellationToken: cancellation.Token));

        Assert.Single(service.Requests);
    }

    [Fact]
    public async Task Resolver_falls_back_to_the_next_provider() {
        using var service = new StandInService(StandInService.Error(401), StandInService.Anthropic("from the second"));
        var options = Options(ModelProvider.OpenAI, service);
        options.FallbackProviders.Add(ModelProvider.Anthropic);

        var response = await new ModelClientResolver(options).Resolve(ModelProvider.Auto).Chat
            .GetResponseAsync("hi", new ChatOptions { ModelId = "only-at-openai" }, Token);

        Assert.Equal("from the second", response.Text);
        Assert.Equal(["/v1/chat/completions", "/v1/messages"], service.Requests.Select(request => request.Path));
        Assert.Equal(ModelDefaults.AnthropicDefaultChatModel, (string?)service.Requests[1].Body["model"]);
    }

    [Fact]
    public async Task Own_chat_client_needs_no_key() {
        var options = new ModelOptions { DefaultProvider = ModelProvider.Anthropic, ChatClientFactory = _ => new StubChatClient("stand-in") };
        options.Anthropic.ApiKey = null;

        var clients = new ModelClientResolver(options).Resolve(ModelProvider.Auto);

        Assert.Equal("stand-in", (await clients.Chat.GetResponseAsync("hi", cancellationToken: Token)).Text);
        Assert.Equal("Anthropic", clients.ProviderName);
    }

    [Fact]
    public async Task Own_chat_client_is_optional_per_provider() {
        using var service = new StandInService(StandInService.OpenAI("built in"));
        var options = Options(ModelProvider.OpenAI, service);
        options.ChatClientFactory = provider => provider == ModelProvider.Anthropic ? new StubChatClient("stand-in") : null;
        var resolver = new ModelClientResolver(options);

        Assert.Equal("built in", (await resolver.Resolve(ModelProvider.OpenAI).Chat.GetResponseAsync("hi", cancellationToken: Token)).Text);
        Assert.Equal("stand-in", (await resolver.Resolve(ModelProvider.Anthropic).Chat.GetResponseAsync("hi", cancellationToken: Token)).Text);
    }

    [Fact]
    public void Azure_clients_can_be_built() {
        var options = new ModelOptions { DefaultProvider = ModelProvider.AzureOpenAI };
        options.AzureOpenAI.ApiKey = "test-key";
        options.AzureOpenAI.ResourceName = "resource";
        options.AzureOpenAI.ChatDeploymentName = options.AzureOpenAI.EmbeddingDeploymentName = options.AzureOpenAI.ImageDeploymentName = "deployment";
        options.AzureAIInference.ApiKey = "test-key";
        options.AzureAIInference.Endpoint = "https://example.invalid";
        options.AzureAIInference.ChatModel = options.AzureAIInference.EmbeddingModel = "model";

        var azure = ModelClientBuilder.BuildFor(ModelProvider.AzureOpenAI, options);
        var foundry = ModelClientBuilder.BuildFor(ModelProvider.AzureAIInference, options);

        Assert.NotNull(azure.Embeddings);
        Assert.NotNull(azure.Images);
        Assert.NotNull(foundry.Embeddings);
    }
}
