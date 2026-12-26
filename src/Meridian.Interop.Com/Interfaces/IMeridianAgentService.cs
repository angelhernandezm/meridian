// ============================================================================
// Meridian
// File: IMeridianAgentService.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// COM-visible, dual-interface contract for multi-turn conversations with a
// named agent (one configured via options.AddAgent("name", ...) at startup).
// A session id returned by CreateSession must be passed to Run and, when the
// caller is done, to CloseSession to release it. Callers can also register tools
// and agents of their own. New members go at the end, with the next DispId, and
// into TypeLibrary/Meridian.Interop.Com.idl.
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
/// Multi-turn, session-based conversations with a named agent, callable from VB6/VFP/Delphi/VBA.
/// </summary>
[ComVisible(true)]
[Guid("3E8C3BBC-341A-459A-AC73-F8B093F17854")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IMeridianAgentService {
    /// <summary>
    /// Starts a new conversation with the agent named <paramref name="agentName" /> ("assistant", or one
    /// registered with <see cref="RegisterAgent" />) and returns a session id to pass to <see cref="Run" />.
    /// </summary>
    /// <param name="agentName">The name of the registered agent to start a conversation with.</param>
    /// <returns>A session id to pass to <see cref="Run" /> and <see cref="CloseSession" />.</returns>
    [DispId(1)]
    string CreateSession(string agentName);

    /// <summary>
    /// Sends <paramref name="message" /> in the conversation identified by <paramref name="sessionId" /> and returns the agent's reply.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="message">The message to send.</param>
    /// <returns>The agent's text reply.</returns>
    [DispId(2)]
    string Run(string sessionId, string message);

    /// <summary>
    /// Releases a session created by <see cref="CreateSession" />. Safe to call on an unknown or already-closed id.
    /// </summary>
    /// <param name="sessionId">The session id to close.</param>
    [DispId(3)]
    void CloseSession(string sessionId);

    /// <summary>
    /// Registers a tool that the calling program carries out. Registering a name again replaces the tool for agents registered afterwards.
    /// </summary>
    /// <param name="name">The tool's name: letters, digits, hyphens and underscores.</param>
    /// <param name="description">What the tool does and when to use it. The model decides by this text.</param>
    /// <param name="parametersJson">The parameters as a JSON Schema object, or an empty string for a tool without any.</param>
    [DispId(4)]
    void RegisterTool(string name, string description, string parametersJson);

    /// <summary>
    /// Registers an agent, for <see cref="CreateSession" />. Registering a name again replaces the agent for sessions created afterwards.
    /// </summary>
    /// <param name="name">The agent's name.</param>
    /// <param name="instructions">The agent's system instructions.</param>
    /// <param name="toolNames">The names of its tools, separated by commas, or an empty string for none. Besides the registered tools there is <c>search</c>, which searches what <c>Meridian.MemoryService</c> remembers.</param>
    [DispId(5)]
    void RegisterAgent(string name, string instructions, string toolNames);

    /// <summary>
    /// Sends a message in the background and returns at once. Needed for agents with registered tools, and for programs that want to stay responsive or be able to cancel.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="message">The message to send.</param>
    [DispId(6)]
    void StartRun(string sessionId, string message);

    /// <summary>
    /// Waits until the run ends or needs a tool, or until the time is up. On <c>tool</c>, read <see cref="GetToolName" /> and <see cref="GetToolArguments" />, do the work, call <see cref="SubmitToolResult" />, and wait again.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="milliseconds">The longest to wait. Zero returns at once, and a negative number waits without a limit.</param>
    /// <returns><c>running</c>, <c>tool</c>, <c>completed</c>, <c>cancelled</c> or <c>failed</c>.</returns>
    [DispId(7)]
    string WaitForRun(string sessionId, int milliseconds);

    /// <summary>
    /// Gets the name of the tool that the model asked for.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The tool's name.</returns>
    [DispId(8)]
    string GetToolName(string sessionId);

    /// <summary>
    /// Gets the arguments of the tool that the model asked for.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The arguments, as a JSON object.</returns>
    [DispId(9)]
    string GetToolArguments(string sessionId);

    /// <summary>
    /// Gives the model the result of the tool it asked for. When the tool failed, say so in the result, and the model can try something else.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="result">The result, as text or JSON.</param>
    [DispId(10)]
    void SubmitToolResult(string sessionId, string result);

    /// <summary>
    /// Gets the reply of the last run. Raises the run's own error if it failed.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The agent's text reply.</returns>
    [DispId(11)]
    string GetReply(string sessionId);

    /// <summary>
    /// Gets why the model stopped in the last run, <see cref="Run" /> included: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (the model declined), or another reason of the provider's.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The reason, or an empty string when there is none.</returns>
    [DispId(12)]
    string GetFinishReason(string sessionId);

    /// <summary>
    /// Cancels the run. The session stays usable. Does nothing when no run is in progress.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    [DispId(13)]
    void CancelRun(string sessionId);
}
