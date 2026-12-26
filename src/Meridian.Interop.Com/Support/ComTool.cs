// ============================================================================
// Meridian
// File: ComTool.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// A tool that a COM client registered. The client's own code carries it out,
// between two calls to WaitForRun.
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
using Microsoft.Extensions.AI;

namespace Meridian.Interop.Com.Support;

/// <summary>
/// A tool that the COM client carries out.
/// </summary>
/// <param name="name">The tool's name.</param>
/// <param name="description">What the tool does, for the model.</param>
/// <param name="schema">The JSON Schema of its parameters.</param>
internal sealed class ComTool(string name, string description, JsonElement schema) : AIFunction {
    /// <summary>
    /// Leaves accents and other alphabets as they are, which is easier on clients without a JSON library.
    /// </summary>
    private static readonly JsonSerializerOptions s_json = new(AIJsonUtilities.DefaultOptions) { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <inheritdoc />
    public override string Name => name;

    /// <inheritdoc />
    public override string Description => description;

    /// <inheritdoc />
    public override JsonElement JsonSchema => schema;

    /// <summary>
    /// Creates a tool from what a COM client can pass.
    /// </summary>
    /// <param name="name">The tool's name.</param>
    /// <param name="description">What the tool does, for the model.</param>
    /// <param name="parametersJson">The JSON Schema of its parameters, or an empty string for a tool without any.</param>
    /// <returns>The tool.</returns>
    /// <exception cref="ArgumentException">The name is empty, or the schema isn't a JSON object.</exception>
    public static ComTool Create(string name, string description, string parametersJson) {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A tool needs a name.");
        try {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(parametersJson) ? """{"type":"object","properties":{}}""" : parametersJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return new ComTool(name.Trim(), description ?? string.Empty, document.RootElement.Clone());
        } catch (JsonException error) {
            throw new ArgumentException($"The parameters of the tool \"{name}\" aren't valid JSON: {error.Message}", error);
        }
        throw new ArgumentException($"The parameters of the tool \"{name}\" have to be a JSON Schema object, such as {{\"type\":\"object\",\"properties\":{{\"city\":{{\"type\":\"string\"}}}}}}.");
    }

    /// <inheritdoc />
    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        await ComRun.AskClientAsync(Name, JsonSerializer.Serialize(new Dictionary<string, object?>(arguments), s_json), cancellationToken).ConfigureAwait(false);
}
