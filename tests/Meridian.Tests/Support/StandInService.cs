// ============================================================================
// Meridian
// File: StandInService.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// A stand-in for a model provider's web service: it answers on this machine
// with scripted responses and keeps the requests, so that tests can check
// exactly what is sent.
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

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Meridian.Tests.Support;

/// <summary>
/// A request that a <see cref="StandInService" /> received.
/// </summary>
/// <param name="Path">The path, without the host.</param>
/// <param name="Headers">The headers.</param>
/// <param name="Text">The body as sent.</param>
internal sealed record ReceivedRequest(string Path, WebHeaderCollection Headers, string Text) {
    /// <summary>
    /// Gets the body as JSON.
    /// </summary>
    /// <value>The parsed body.</value>
    public JsonNode Body { get; } = JsonNode.Parse(Text)!;
}

/// <summary>
/// A scripted response.
/// </summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Body">The JSON body.</param>
/// <param name="RetryAfter">The Retry-After header, or <see langword="null" /> for none.</param>
/// <param name="Delay">How long to wait before answering.</param>
internal sealed record StandInResponse(int Status, string Body, string? RetryAfter = null, TimeSpan Delay = default);

/// <summary>
/// A web service on this machine that answers every request with the next scripted response, repeating the last one.
/// </summary>
internal sealed class StandInService : IDisposable {
    /// <summary>
    /// The listener
    /// </summary>
    private readonly HttpListener _listener = new();
    /// <summary>
    /// The responses, in order
    /// </summary>
    private readonly StandInResponse[] _responses;
    /// <summary>
    /// The requests, in order
    /// </summary>
    private readonly ConcurrentQueue<ReceivedRequest> _requests = new();

    /// <summary>
    /// Starts the service on a free port.
    /// </summary>
    /// <param name="responses">The responses, in order.</param>
    public StandInService(params StandInResponse[] responses) {
        _responses = responses;
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) {
            probe.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }
        _listener.Prefixes.Add(Url + "/");
        _listener.Start();
        _ = ListenAsync();
    }

    /// <summary>
    /// Gets the address, without a trailing slash.
    /// </summary>
    /// <value>The address.</value>
    public string Url { get; }

    /// <summary>
    /// Gets the requests received so far.
    /// </summary>
    /// <value>The requests, in order.</value>
    public ReceivedRequest[] Requests => [.. _requests];

    /// <summary>
    /// A reply from the Anthropic Messages API.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="stopReason">Why the model stopped.</param>
    /// <returns>The response.</returns>
    public static StandInResponse Anthropic(string text = "ok", string stopReason = "end_turn") => AnthropicContent(stopReason, new { type = "text", text });

    /// <summary>
    /// A request for a tool from the Anthropic Messages API.
    /// </summary>
    /// <param name="name">The tool's name.</param>
    /// <param name="input">The arguments.</param>
    /// <returns>The response.</returns>
    public static StandInResponse AnthropicTool(string name, object input) => AnthropicContent("tool_use", new { type = "tool_use", id = "toolu_1", name, input });

    /// <summary>
    /// Turns a response from the Anthropic Messages API into the stream of events that carries the same content.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <returns>The streamed response.</returns>
    public static StandInResponse Streamed(StandInResponse response) {
        var message = JsonNode.Parse(response.Body)!;
        var block = message["content"]![0]!.DeepClone();
        var delta = (string?)block["type"] == "tool_use"
            ? new JsonObject { ["type"] = "input_json_delta", ["partial_json"] = block["input"]!.ToJsonString() }
            : new JsonObject { ["type"] = "text_delta", ["text"] = (string?)block["text"] };
        if ((string?)block["type"] == "tool_use")
            block["input"] = new JsonObject();
        else
            block["text"] = "";
        var reason = (string?)message["stop_reason"];
        message["content"] = new JsonArray();
        message["stop_reason"] = null;

        JsonObject[] events = [
            new() { ["type"] = "message_start", ["message"] = message },
            new() { ["type"] = "content_block_start", ["index"] = 0, ["content_block"] = block },
            new() { ["type"] = "content_block_delta", ["index"] = 0, ["delta"] = delta },
            new() { ["type"] = "content_block_stop", ["index"] = 0 },
            new() { ["type"] = "message_delta", ["delta"] = new JsonObject { ["stop_reason"] = reason, ["stop_sequence"] = null }, ["usage"] = new JsonObject { ["output_tokens"] = 5 } },
            new() { ["type"] = "message_stop" },
        ];
        return response with { Body = string.Concat(events.Select(item => $"event: {item["type"]}\ndata: {item.ToJsonString()}\n\n")) };
    }

    /// <summary>
    /// A reply from the OpenAI chat API.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The response.</returns>
    public static StandInResponse OpenAI(string text = "ok") => new(200, JsonSerializer.Serialize(new {
        id = "chatcmpl-1", @object = "chat.completion", created = 1, model = "m",
        choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content = text } } },
        usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 },
    }));

    /// <summary>
    /// An error.
    /// </summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="retryAfter">The Retry-After header, or <see langword="null" /> for none.</param>
    /// <returns>The response.</returns>
    public static StandInResponse Error(int status, string? retryAfter = null) =>
        new(status, """{"type":"error","error":{"type":"some_error","message":"scripted error"}}""", retryAfter);

    /// <inheritdoc />
    public void Dispose() => _listener.Close();

    /// <summary>
    /// Builds an Anthropic response.
    /// </summary>
    /// <param name="stopReason">Why the model stopped.</param>
    /// <param name="content">The content block.</param>
    /// <returns>The response.</returns>
    private static StandInResponse AnthropicContent(string stopReason, object content) => new(200, JsonSerializer.Serialize(new {
        id = "msg_1", type = "message", role = "assistant", model = "m", content = new[] { content }, stop_reason = stopReason, stop_sequence = (string?)null,
        usage = new { input_tokens = 10, output_tokens = 5, cache_read_input_tokens = 100, cache_creation_input_tokens = 20 },
    }));

    /// <summary>
    /// Answers requests until the service is disposed.
    /// </summary>
    private async Task ListenAsync() {
        try {
            while (true)
                _ = AnswerAsync(await _listener.GetContextAsync().ConfigureAwait(false));
        } catch (Exception) when (!_listener.IsListening) {
            // Disposed.
        }
    }

    /// <summary>
    /// Answers one request.
    /// </summary>
    /// <param name="context">The request and its response.</param>
    private async Task AnswerAsync(HttpListenerContext context) {
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        StandInResponse response;
        var text = await reader.ReadToEndAsync().ConfigureAwait(false);
        lock (_requests) {
            response = _responses[Math.Min(_requests.Count, _responses.Length - 1)];
            _requests.Enqueue(new ReceivedRequest(context.Request.Url!.AbsolutePath, (WebHeaderCollection)context.Request.Headers, text));
        }
        try {
            await Task.Delay(response.Delay).ConfigureAwait(false);
            context.Response.StatusCode = response.Status;
            context.Response.ContentType = response.Body.StartsWith("event:", StringComparison.Ordinal) ? "text/event-stream" : "application/json";
            if (response.RetryAfter is not null)
                context.Response.Headers["Retry-After"] = response.RetryAfter;
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(response.Body)).ConfigureAwait(false);
            context.Response.Close();
        } catch (Exception) {
            // The client hung up, as the timeout and cancellation tests make it do.
        }
    }
}
