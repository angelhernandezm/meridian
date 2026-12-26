// ============================================================================
// Meridian
// File: ComInteropConfigurator.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Configures ModelOptions for the COM host entirely from environment variables,
// since a VB6/VFP/Delphi/VBA caller has no way to run the C# fluent builder
// itself. API keys already fall back to Meridian.Models' own MERIDIAN_* env vars
// (see ModelOptions); this adds the non-secret selection knobs (which provider,
// which deployment/model) a COM host still needs to set before anything works.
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

using System.Globalization;
using Meridian.Models.Providers;

namespace Meridian.Interop.Com.Configuration;

/// <summary>
/// Applies environment-variable configuration to <see cref="ModelOptions" /> for the COM host. See
/// <c>COM-INTEROP.md</c> for the full variable list and how to set them (e.g. via <c>setx</c>).
/// </summary>
internal static class ComInteropConfigurator {
    /// <summary>
    /// Applies the <c>MERIDIAN_*</c> environment variables to <paramref name="options" />. Variables that
    /// aren't set are left at their existing (default) value.
    /// </summary>
    /// <param name="options">The options to apply environment-variable configuration to.</param>
    public static void Apply(ModelOptions options) {
        ApplyIfSet("MERIDIAN_DEFAULT_PROVIDER", v => options.DefaultProvider = Parse<ModelProvider>("MERIDIAN_DEFAULT_PROVIDER", v));
        ApplyIfSet("MERIDIAN_TIMEOUT_SECONDS", v => options.DefaultTimeout = TimeSpan.FromSeconds(ParseNumber("MERIDIAN_TIMEOUT_SECONDS", v)));

        ApplyIfSet("MERIDIAN_AZURE_OPENAI_RESOURCE_NAME", v => options.AzureOpenAI.ResourceName = v);
        ApplyIfSet("MERIDIAN_AZURE_OPENAI_CHAT_DEPLOYMENT", v => options.AzureOpenAI.ChatDeploymentName = v);
        ApplyIfSet("MERIDIAN_AZURE_OPENAI_EMBEDDING_DEPLOYMENT", v => options.AzureOpenAI.EmbeddingDeploymentName = v);
        ApplyIfSet("MERIDIAN_AZURE_OPENAI_IMAGE_DEPLOYMENT", v => options.AzureOpenAI.ImageDeploymentName = v);
        ApplyIfSet("MERIDIAN_AZURE_OPENAI_USE_AAD", v => options.AzureOpenAI.UseAzureAD = bool.TryParse(v, out var b) && b);

        ApplyIfSet("MERIDIAN_OPENAI_BASE_URL", v => options.OpenAI.BaseUrl = v);
        ApplyIfSet("MERIDIAN_OPENAI_CHAT_MODEL", v => options.OpenAI.ChatModel = v);
        ApplyIfSet("MERIDIAN_OPENAI_EMBEDDING_MODEL", v => options.OpenAI.EmbeddingModel = v);
        ApplyIfSet("MERIDIAN_OPENAI_IMAGE_MODEL", v => options.OpenAI.ImageModel = v);

        ApplyIfSet("MERIDIAN_ANTHROPIC_BASE_URL", v => options.Anthropic.BaseUrl = v);
        ApplyIfSet("MERIDIAN_ANTHROPIC_CHAT_MODEL", v => options.Anthropic.ChatModel = v);
        ApplyIfSet("MERIDIAN_ANTHROPIC_MAX_OUTPUT_TOKENS", v => options.Anthropic.MaxOutputTokens = ParseNumber("MERIDIAN_ANTHROPIC_MAX_OUTPUT_TOKENS", v));
        ApplyIfSet("MERIDIAN_ANTHROPIC_EFFORT", v => options.Anthropic.Effort = Parse<AnthropicEffort>("MERIDIAN_ANTHROPIC_EFFORT", v));
        ApplyIfSet("MERIDIAN_ANTHROPIC_PROMPT_CACHING", v => options.Anthropic.PromptCaching = Parse<AnthropicPromptCaching>("MERIDIAN_ANTHROPIC_PROMPT_CACHING", v));

        ApplyIfSet("MERIDIAN_GEMINI_CHAT_MODEL", v => options.Gemini.ChatModel = v);
        ApplyIfSet("MERIDIAN_GEMINI_EMBEDDING_MODEL", v => options.Gemini.EmbeddingModel = v);

        ApplyIfSet("MERIDIAN_PERPLEXITY_CHAT_MODEL", v => options.Perplexity.ChatModel = v);

        ApplyIfSet("MERIDIAN_AZURE_AI_INFERENCE_ENDPOINT", v => options.AzureAIInference.Endpoint = v);
        ApplyIfSet("MERIDIAN_AZURE_AI_INFERENCE_CHAT_MODEL", v => options.AzureAIInference.ChatModel = v);
        ApplyIfSet("MERIDIAN_AZURE_AI_INFERENCE_EMBEDDING_MODEL", v => options.AzureAIInference.EmbeddingModel = v);
    }

    /// <summary>
    /// Finds the provider for embeddings: the one in <c>MERIDIAN_EMBEDDINGS_PROVIDER</c>, or else the chat provider if it has them.
    /// </summary>
    /// <param name="options">The options, with the environment variables applied.</param>
    /// <param name="provider">The provider to get embeddings from.</param>
    /// <returns><see langword="false" /> when no provider was chosen and the chat provider has no embeddings.</returns>
    /// <exception cref="InvalidOperationException">The chosen provider has no embeddings.</exception>
    public static bool TryGetEmbeddingsProvider(ModelOptions options, out ModelProvider provider) {
        ModelProvider? chosen = null;
        ApplyIfSet("MERIDIAN_EMBEDDINGS_PROVIDER", v => chosen = Parse<ModelProvider>("MERIDIAN_EMBEDDINGS_PROVIDER", v));
        if (chosen is ModelProvider.Auto)
            chosen = null;

        provider = chosen ?? options.DefaultProvider;
        var hasEmbeddings = provider switch {
            ModelProvider.OpenAI or ModelProvider.Gemini => true,
            ModelProvider.Anthropic or ModelProvider.Perplexity => false,
            ModelProvider.AzureAIInference => !string.IsNullOrWhiteSpace(options.AzureAIInference.EmbeddingModel),
            _ => !string.IsNullOrWhiteSpace(options.AzureOpenAI.EmbeddingDeploymentName),
        };
        return hasEmbeddings || chosen is null
            ? hasEmbeddings
            : throw new InvalidOperationException($"MERIDIAN_EMBEDDINGS_PROVIDER is \"{provider}\", which has no embeddings. Use OpenAI, Gemini, AzureOpenAI (with MERIDIAN_AZURE_OPENAI_EMBEDDING_DEPLOYMENT) or AzureAIInference (with MERIDIAN_AZURE_AI_INFERENCE_EMBEDDING_MODEL), or remove it to search by words.");
    }

    /// <summary>
    /// Reads one of a fixed set of values.
    /// </summary>
    /// <typeparam name="T">The set of values.</typeparam>
    /// <param name="variable">The environment variable's name, for the error message.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The matching member.</returns>
    /// <exception cref="InvalidOperationException">The value isn't one of the set.</exception>
    private static T Parse<T>(string variable, string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var result) && Enum.IsDefined(result)
            ? result
            : throw new InvalidOperationException($"{variable} is \"{value}\". Use one of: {string.Join(", ", Enum.GetNames<T>())}.");

    /// <summary>
    /// Reads a whole number above zero.
    /// </summary>
    /// <param name="variable">The environment variable's name, for the error message.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The number.</returns>
    /// <exception cref="InvalidOperationException">The value isn't a whole number above zero.</exception>
    private static int ParseNumber(string variable, string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number
            : throw new InvalidOperationException($"{variable} is \"{value}\". Use a whole number above zero.");

    /// <summary>
    /// Invokes <paramref name="apply" /> with the value of <paramref name="variable" /> when it's set to a non-blank value.
    /// </summary>
    /// <param name="variable">The environment variable name to read.</param>
    /// <param name="apply">The callback to invoke with the variable's value, if set.</param>
    private static void ApplyIfSet(string variable, Action<string> apply) {
        var value = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(value))
            apply(value);
    }
}
