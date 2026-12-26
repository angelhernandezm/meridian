// ============================================================================
// Meridian
// File: MeridianAgentService.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// COM-creatable implementation of IMeridianAgentService (ProgId
// "Meridian.AgentService"). Looks agents up by name from IMeridianAgentRegistry
// and keeps their MAF AgentSession alive in a process-wide table keyed by a
// generated session id, since COM clients cannot hold a .NET object reference
// across calls the way managed code can.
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
using Meridian.Agents.Agents;
using Meridian.Agents.Tools;
using Meridian.Interop.Com.Configuration;
using Meridian.Interop.Com.Interfaces;
using Meridian.Interop.Com.Support;
using Meridian.Models.Providers;
using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Meridian.Interop.Com.Classes;

/// <summary>
/// Class MeridianAgentService. This class cannot be inherited.
/// Implements the <see cref="IMeridianAgentService" />
/// </summary>
/// <seealso cref="IMeridianAgentService" />
/// <inheritdoc cref="IMeridianAgentService" />
[ComVisible(true)]
[Guid("30774F81-7357-478F-A161-D040B16B72E9")]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IMeridianAgentService))]
[ProgId("Meridian.AgentService")]
public sealed class MeridianAgentService : IMeridianAgentService {
    // Shared across every MeridianAgentService instance in the process, since each COM call may land on
    // a freshly CoCreateInstance'd object but must still find what a previous call left.
    /// <summary>
    /// The open sessions
    /// </summary>
    private static readonly ConcurrentDictionary<string, Conversation> s_sessions = new(StringComparer.Ordinal);
    /// <summary>
    /// The tools registered by the client
    /// </summary>
    private static readonly ConcurrentDictionary<string, ComTool> s_tools = new(StringComparer.Ordinal);
    /// <summary>
    /// The agents registered by the client
    /// </summary>
    private static readonly ConcurrentDictionary<string, MeridianAgentOptions> s_agents = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// COM clients create this type via <c>CreateObject("Meridian.AgentService")</c>, which requires a public parameterless constructor.
    /// It does nothing, because COM reports an error in here without its message.
    /// </summary>
    public MeridianAgentService() { }

    /// <summary>
    /// Starts a new conversation with the agent named <paramref name="agentName" /> ("assistant", or one
    /// registered with <see cref="RegisterAgent" />) and returns a session id to pass to <see cref="Run" />.
    /// </summary>
    /// <param name="agentName">The name of the registered agent to start a conversation with.</param>
    /// <returns>A session id to pass to <see cref="Run" /> and <see cref="CloseSession" />.</returns>
    public string CreateSession(string agentName) => ComSync.Run(async () => {
        var services = MeridianComHost.Services;
        var registered = s_agents.GetValueOrDefault(agentName ?? string.Empty);
        var agent = registered is null
            ? services.GetRequiredService<IMeridianAgentRegistry>().Get(agentName ?? string.Empty)
            : new MeridianAgentFactory(services.GetRequiredService<IModelClientResolver>(), services.GetRequiredService<IMeridianToolCatalog>(), services).Create(registered);

        var sessionId = Guid.NewGuid().ToString("n");
        s_sessions[sessionId] = new Conversation(agent, await agent.CreateSessionAsync().ConfigureAwait(false), HasTools: registered?.Tools.Count > 0);
        return sessionId;
    });

    /// <summary>
    /// Sends <paramref name="message" /> in the conversation identified by <paramref name="sessionId" /> and returns the agent's reply.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="message">The message to send.</param>
    /// <returns>The agent's text reply.</returns>
    public string Run(string sessionId, string message) {
        var session = Find(sessionId);
        if (session.HasTools)
            throw new InvalidOperationException("This agent has tools that your program carries out, which can't happen while Run blocks it. Use StartRun and WaitForRun.");
        var run = Start(session, message);
        run.Wait(Timeout.Infinite);
        return run.GetReply();
    }

    /// <summary>
    /// Releases a session created by <see cref="CreateSession" />, cancelling its run if there is one. Safe to call on an unknown or already-closed id.
    /// </summary>
    /// <param name="sessionId">The session id to close.</param>
    public void CloseSession(string sessionId) {
        if (s_sessions.TryRemove(sessionId ?? string.Empty, out var session))
            session.Run?.Cancel();
    }

    /// <summary>
    /// Registers a tool that the calling program carries out. Registering a name again replaces the tool for agents registered afterwards.
    /// </summary>
    /// <param name="name">The tool's name: letters, digits, hyphens and underscores.</param>
    /// <param name="description">What the tool does and when to use it. The model decides by this text.</param>
    /// <param name="parametersJson">The parameters as a JSON Schema object, or an empty string for a tool without any.</param>
    public void RegisterTool(string name, string description, string parametersJson) {
        var tool = ComTool.Create(name, description, parametersJson);
        s_tools[tool.Name] = tool;
    }

    /// <summary>
    /// Registers an agent, for <see cref="CreateSession" />. Registering a name again replaces the agent for sessions created afterwards.
    /// </summary>
    /// <param name="name">The agent's name.</param>
    /// <param name="instructions">The agent's system instructions.</param>
    /// <param name="toolNames">The names of its tools, separated by commas, or an empty string for none. Besides the registered tools there is <c>search</c>, which searches what <c>Meridian.MemoryService</c> remembers.</param>
    public void RegisterAgent(string name, string instructions, string toolNames) {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("An agent needs a name.");
        var options = new MeridianAgentOptions { Name = name.Trim(), Instructions = instructions ?? string.Empty };
        foreach (var toolName in (toolNames ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            if (s_tools.TryGetValue(toolName, out var tool))
                options.Tools.Add(tool);
            else if (toolName == options.SearchToolName)
                options.EnableSearchTool = true;
            else
                throw new InvalidOperationException($"The agent \"{name}\" uses the unknown tool \"{toolName}\". Call RegisterTool first.");
        }
        s_agents[options.Name] = options;
    }

    /// <summary>
    /// Sends a message in the background and returns at once. Needed for agents with registered tools, and for programs that want to stay responsive or be able to cancel.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="message">The message to send.</param>
    public void StartRun(string sessionId, string message) => Start(Find(sessionId), message);

    /// <summary>
    /// Waits until the run ends or needs a tool, or until the time is up. On <c>tool</c>, read <see cref="GetToolName" /> and <see cref="GetToolArguments" />, do the work, call <see cref="SubmitToolResult" />, and wait again.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="milliseconds">The longest to wait. Zero returns at once, and a negative number waits without a limit.</param>
    /// <returns><c>running</c>, <c>tool</c>, <c>completed</c>, <c>cancelled</c> or <c>failed</c>.</returns>
    public string WaitForRun(string sessionId, int milliseconds) => LastRun(sessionId).Wait(milliseconds);

    /// <summary>
    /// Gets the name of the tool that the model asked for.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The tool's name.</returns>
    public string GetToolName(string sessionId) => LastRun(sessionId).GetToolCall().Name;

    /// <summary>
    /// Gets the arguments of the tool that the model asked for.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The arguments, as a JSON object.</returns>
    public string GetToolArguments(string sessionId) => LastRun(sessionId).GetToolCall().Arguments;

    /// <summary>
    /// Gives the model the result of the tool it asked for. When the tool failed, say so in the result, and the model can try something else.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <param name="result">The result, as text or JSON.</param>
    public void SubmitToolResult(string sessionId, string result) => LastRun(sessionId).SubmitToolResult(result);

    /// <summary>
    /// Gets the reply of the last run. Raises the run's own error if it failed.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The agent's text reply.</returns>
    public string GetReply(string sessionId) => LastRun(sessionId).GetReply();

    /// <summary>
    /// Gets why the model stopped in the last run, <see cref="Run" /> included: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (the model declined), or another reason of the provider's.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    /// <returns>The reason, or an empty string when there is none.</returns>
    public string GetFinishReason(string sessionId) => LastRun(sessionId).GetFinishReason();

    /// <summary>
    /// Cancels the run. The session stays usable. Does nothing when no run is in progress.
    /// </summary>
    /// <param name="sessionId">The session id returned by <see cref="CreateSession" />.</param>
    public void CancelRun(string sessionId) => Find(sessionId).Run?.Cancel();

    /// <summary>
    /// Sends a message in the background.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="message">The message to send.</param>
    /// <returns>The run.</returns>
    /// <exception cref="InvalidOperationException">The session's last run hasn't ended.</exception>
    private static ComRun Start(Conversation session, string message) {
        lock (session) {
            if (session.Run is { HasEnded: false })
                throw new InvalidOperationException("This session is still busy with the previous message. Wait for it with WaitForRun, or stop it with CancelRun.");
            return session.Run = ComRun.Start(async cancellationToken => {
                var response = await session.Agent.RunAsync(message, session.Session, cancellationToken: cancellationToken).ConfigureAwait(false);
                return (response.Text, response.FinishReason);
            });
        }
    }

    /// <summary>
    /// Finds an open session.
    /// </summary>
    /// <param name="sessionId">The id to look up.</param>
    /// <returns>The session.</returns>
    /// <exception cref="InvalidOperationException">There is no such session.</exception>
    private static Conversation Find(string sessionId) => s_sessions.TryGetValue(sessionId ?? string.Empty, out var session)
        ? session
        : throw new InvalidOperationException($"Unknown or closed session \"{sessionId}\". Call CreateSession first.");

    /// <summary>
    /// Finds the last run of an open session.
    /// </summary>
    /// <param name="sessionId">The session id to look up.</param>
    /// <returns>The run.</returns>
    /// <exception cref="InvalidOperationException">There is no such session, or nothing has been sent in it.</exception>
    private static ComRun LastRun(string sessionId) => Find(sessionId).Run
        ?? throw new InvalidOperationException("Nothing has been sent in this session. Call StartRun first.");

    /// <summary>
    /// An open session.
    /// </summary>
    /// <param name="Agent">The agent.</param>
    /// <param name="Session">The agent's session, which holds the conversation.</param>
    /// <param name="HasTools">Whether the agent has tools that the client carries out.</param>
    private sealed record Conversation(AIAgent Agent, AgentSession Session, bool HasTools) {
        /// <summary>
        /// Gets or sets the last run.
        /// </summary>
        /// <value>The run, or <see langword="null" /> when nothing has been sent.</value>
        public ComRun? Run { get; set; }
    }
}
