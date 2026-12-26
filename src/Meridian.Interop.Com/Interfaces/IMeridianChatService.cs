// ============================================================================
// Meridian
// File: IMeridianChatService.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// COM-visible, dual-interface contract for stateless chat: one prompt in, one
// text reply out, either in one blocking call or in the background with waiting
// and cancelling. New members go at the end, with the next DispId, and into
// TypeLibrary/Meridian.Interop.Com.idl. No conversation history is kept across calls — use
// IMeridianAgentService for multi-turn, session-based conversations.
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

using System.Runtime.InteropServices;

namespace Meridian.Interop.Com.Interfaces;

/// <summary>
/// Stateless, single-turn chat, callable from VB6/VFP/Delphi/VBA.
/// </summary>
[ComVisible(true)]
[Guid("2D07154A-839F-4434-B531-F903730453A8")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IMeridianChatService {
    /// <summary>
    /// Sends <paramref name="prompt" /> to the configured default model and returns its text reply.
    /// </summary>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>The model's text reply.</returns>
    [DispId(1)]
    string Chat(string prompt);

    /// <summary>
    /// Sends <paramref name="prompt" /> with a system instruction and returns the model's text reply.
    /// </summary>
    /// <param name="instructions">The system instructions (persona, rules) to apply to this call.</param>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>The model's text reply.</returns>
    [DispId(2)]
    string ChatWithInstructions(string instructions, string prompt);

    /// <summary>
    /// Gets why the model stopped in the last <see cref="Chat" /> or <see cref="ChatWithInstructions" /> call on this object: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (the model declined), or another reason of the provider's.
    /// </summary>
    /// <value>The reason, or an empty string when there is none.</value>
    [DispId(3)]
    string LastFinishReason { get; }

    /// <summary>
    /// Starts a request in the background and returns at once, so that the program stays responsive and can cancel it.
    /// </summary>
    /// <param name="instructions">The system instructions, or an empty string for none.</param>
    /// <param name="prompt">The user prompt.</param>
    /// <returns>A chat id for the other methods. Pass it to <see cref="CloseChat" /> when done.</returns>
    [DispId(4)]
    string StartChat(string instructions, string prompt);

    /// <summary>
    /// Waits until a request started with <see cref="StartChat" /> ends, or until the time is up. Call it in a loop with a short time and let the program handle its events in between.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    /// <param name="milliseconds">The longest to wait. Zero returns at once, and a negative number waits without a limit.</param>
    /// <returns><c>running</c>, <c>completed</c>, <c>cancelled</c> or <c>failed</c>.</returns>
    [DispId(5)]
    string WaitForReply(string chatId, int milliseconds);

    /// <summary>
    /// Gets the reply of a completed request. Raises the request's own error if it failed.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    /// <returns>The model's text reply.</returns>
    [DispId(6)]
    string GetReply(string chatId);

    /// <summary>
    /// Gets why the model stopped: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (the model declined), or another reason of the provider's.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    /// <returns>The reason, or an empty string when there is none.</returns>
    [DispId(7)]
    string GetFinishReason(string chatId);

    /// <summary>
    /// Cancels a request. Does nothing when it has already ended.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    [DispId(8)]
    void CancelChat(string chatId);

    /// <summary>
    /// Forgets a request, cancelling it if it still runs. Safe to call on an unknown or already-closed id.
    /// </summary>
    /// <param name="chatId">The id returned by <see cref="StartChat" />.</param>
    [DispId(9)]
    void CloseChat(string chatId);
}
