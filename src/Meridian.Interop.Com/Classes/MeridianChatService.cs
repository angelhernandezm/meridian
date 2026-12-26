// ============================================================================
// Meridian
// File: MeridianChatService.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// COM-creatable implementation of IMeridianChatService (ProgId
// "Meridian.ChatService"). Resolves the shared IChatClient from
// MeridianComHost on construction and bridges each call to a synchronous,
// COM-friendly method via ComSync.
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
using System.Runtime.InteropServices;
using Meridian.Interop.Com.Configuration;
using Meridian.Interop.Com.Interfaces;
using Meridian.Interop.Com.Support;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Meridian.Interop.Com.Classes;

/// <summary>
/// Class MeridianChatService. This class cannot be inherited.
/// Implements the <see cref="IMeridianChatService" />
/// </summary>
/// <seealso cref="IMeridianChatService" />
[ComVisible(true)]
[Guid("C9F8EF7E-3E31-477F-86AE-87C87E132CD6")]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IMeridianChatService))]
[ProgId("Meridian.ChatService")]
public sealed class MeridianChatService : IMeridianChatService {
    /// <summary>
    /// The requests started and not closed, shared by every instance in the process
    /// </summary>
    private static readonly ConcurrentDictionary<string, ComRun> s_chats = new(StringComparer.Ordinal);

    /// <summary>
    /// COM clients create this type via <c>CreateObject("Meridian.ChatService")</c>, which requires a public parameterless constructor.
    /// It does nothing, because COM reports an error in here without its message.
    /// </summary>
    public MeridianChatService() { }

    /// <summary>
    /// Adds the type library to what regsvr32 registers.
    /// </summary>
    /// <param name="type">This class.</param>
    [ComRegisterFunction]
    internal static void Register(Type type) => TypeLibrary.Register();

    /// <summary>
    /// Adds the type library to what regsvr32 /u removes.
    /// </summary>
    /// <param name="type">This class.</param>
    [ComUnregisterFunction]
    internal static void Unregister(Type type) => TypeLibrary.Unregister();

    /// <summary>
    /// Sends <paramref name="prompt" /> to the configured default model and returns its text reply.
    /// </summary>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>The model's text reply.</returns>
    public string Chat(string prompt) => Ask(string.Empty, prompt);

    /// <summary>
    /// Sends <paramref name="prompt" /> with a system instruction and returns the model's text reply.
    /// </summary>
    /// <param name="instructions">The system instructions (persona, rules) to apply to this call.</param>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>The model's text reply.</returns>
    public string ChatWithInstructions(string instructions, string prompt) => Ask(instructions, prompt);

    /// <summary>
    /// Gets why the model stopped in the last <see cref="Chat" /> or <see cref="ChatWithInstructions" /> call on this object: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (the model declined), or another reason of the provider's.
    /// </summary>
    /// <value>The reason, or an empty string when there is none.</value>
    public string LastFinishReason { get; private set; } = string.Empty;

    /// <summary>
    /// Starts a request in the background and returns at once, so that the program stays responsive and can cancel it.
    /// </summary>
    /// <param name="instructions">The system instructions, or an empty string for none.</param>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>A chat id for the other methods. Pass it to <see cref="CloseChat" /> when done.</returns>
    public string StartChat(string instructions, string prompt) {
        var chatId = Guid.NewGuid().ToString("n");
        s_chats[chatId] = Send(instructions, prompt);
        return chatId;
    }

    /// <summary>
    /// Waits until a request started with <see cref="StartChat" /> ends, or until the time is up. Call it in a loop with a short time and let the program handle its events in between.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    /// <param name="milliseconds">The longest to wait. Zero returns at once, and a negative number waits without a limit.</param>
    /// <returns><c>running</c>, <c>completed</c>, <c>cancelled</c> or <c>failed</c>.</returns>
    public string WaitForReply(string chatId, int milliseconds) => Find(chatId).Wait(milliseconds);

    /// <summary>
    /// Gets the reply of a completed request. Raises the request's own error if it failed.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    /// <returns>The model's text reply.</returns>
    public string GetReply(string chatId) => Find(chatId).GetReply();

    /// <summary>
    /// Gets why the model stopped: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (the model declined), or another reason of the provider's.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    /// <returns>The reason, or an empty string when there is none.</returns>
    public string GetFinishReason(string chatId) => Find(chatId).GetFinishReason();

    /// <summary>
    /// Cancels a request. Does nothing when it has already ended.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    public void CancelChat(string chatId) => Find(chatId).Cancel();

    /// <summary>
    /// Forgets a request, cancelling it if it still runs. Safe to call on an unknown or already-closed id.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    public void CloseChat(string chatId) {
        if (s_chats.TryRemove(chatId ?? string.Empty, out var chat))
            chat.Cancel();
    }

    /// <summary>
    /// Sends a request and waits for the reply.
    /// </summary>
    /// <param name="instructions">The system instructions, or an empty string for none.</param>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>The model's text reply.</returns>
    private string Ask(string instructions, string prompt) {
        LastFinishReason = string.Empty;
        var chat = Send(instructions, prompt);
        chat.Wait(Timeout.Infinite);
        LastFinishReason = chat.GetFinishReason();
        return chat.GetReply();
    }

    /// <summary>
    /// Sends a request in the background.
    /// </summary>
    /// <param name="instructions">The system instructions, or an empty string for none.</param>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>The running request.</returns>
    private static ComRun Send(string instructions, string prompt) => ComRun.Start(async cancellationToken => {
        var client = MeridianComHost.Services.GetRequiredService<IChatClient>();
        List<ChatMessage> messages = [new(ChatRole.User, prompt)];
        if (!string.IsNullOrWhiteSpace(instructions))
            messages.Insert(0, new(ChatRole.System, instructions));
        var response = await client.GetResponseAsync(messages, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (response.Text, response.FinishReason);
    });

    /// <summary>
    /// Finds a request started with <see cref="StartChat" />.
    /// </summary>
    /// <param name="chatId">The id to look up.</param>
    /// <returns>The request.</returns>
    /// <exception cref="InvalidOperationException">There is no such request.</exception>
    private static ComRun Find(string chatId) => s_chats.TryGetValue(chatId ?? string.Empty, out var chat)
        ? chat
        : throw new InvalidOperationException($"Unknown or closed chat \"{chatId}\". Call StartChat first.");
}
