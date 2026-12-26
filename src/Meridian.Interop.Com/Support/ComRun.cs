// ============================================================================
// Meridian
// File: ComRun.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// One request running in the background on behalf of a COM client, which can
// wait for it in short steps, cancel it, and answer the tools the model asks
// for in between.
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
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.AI;

namespace Meridian.Interop.Com.Support;

/// <summary>
/// One request running in the background. Every member may be called from any thread.
/// </summary>
/// <remarks>
/// Tools are answered by the client asking for them, never by calling into the client: the request runs on a
/// thread-pool thread, and VB6, VFP and VBA code can only run on the thread that owns it.
/// </remarks>
internal sealed class ComRun {
    /// <summary>
    /// The request is being worked on.
    /// </summary>
    public const string Running = "running";
    /// <summary>
    /// The model asked for a tool, and the request waits for its result.
    /// </summary>
    public const string Tool = "tool";
    /// <summary>
    /// The reply is there.
    /// </summary>
    public const string Completed = "completed";
    /// <summary>
    /// The client cancelled the request.
    /// </summary>
    public const string Cancelled = "cancelled";
    /// <summary>
    /// The request ended with an error.
    /// </summary>
    public const string Failed = "failed";

    /// <summary>
    /// The longest <see cref="Cancel" /> waits for the request to end, in milliseconds.
    /// </summary>
    private const int CancelWait = 5000;

    /// <summary>
    /// The run that the current code works for, which is how a tool finds the client that answers it.
    /// </summary>
    private static readonly AsyncLocal<ComRun?> s_current = new();

    /// <summary>
    /// Guards the fields below. Pulsed whenever the state changes.
    /// </summary>
    private readonly object _gate = new();
    /// <summary>
    /// Cancels the request.
    /// </summary>
    private readonly CancellationTokenSource _cancellation = new();
    /// <summary>
    /// The state
    /// </summary>
    private string _state = Running;
    /// <summary>
    /// The reply, once completed
    /// </summary>
    private string _reply = string.Empty;
    /// <summary>
    /// Why the model stopped, once completed
    /// </summary>
    private string _finishReason = string.Empty;
    /// <summary>
    /// The error, once failed
    /// </summary>
    private ExceptionDispatchInfo? _error;
    /// <summary>
    /// The tool call that waits for the client
    /// </summary>
    private (string Name, string Arguments, TaskCompletionSource<string> Result)? _call;

    /// <summary>
    /// Starts a request in the background.
    /// </summary>
    /// <param name="work">The request, returning the reply and why the model stopped.</param>
    /// <returns>The run.</returns>
    public static ComRun Start(Func<CancellationToken, Task<(string Reply, ChatFinishReason? Reason)>> work) {
        var run = new ComRun();
        _ = Task.Run(() => run.WorkAsync(work));
        return run;
    }

    /// <summary>
    /// Gets the state.
    /// </summary>
    /// <value>One of this class's constants.</value>
    public string State {
        get { lock (_gate) return _state; }
    }

    /// <summary>
    /// Gets a value indicating whether the request has ended, in whatever way.
    /// </summary>
    /// <value><see langword="true" /> when it has ended.</value>
    public bool HasEnded => State is Completed or Cancelled or Failed;

    /// <summary>
    /// Waits until the request ends or needs a tool, or until the time is up.
    /// </summary>
    /// <param name="milliseconds">The longest to wait. Zero returns at once, and a negative number waits without a limit.</param>
    /// <returns>The state.</returns>
    public string Wait(int milliseconds) {
        var watch = Stopwatch.StartNew();
        lock (_gate) {
            while (_state == Running) {
                var left = milliseconds < 0 ? Timeout.Infinite : (int)Math.Max(0, milliseconds - watch.ElapsedMilliseconds);
                if (left == 0)
                    break;
                Monitor.Wait(_gate, left);
            }
            return _state;
        }
    }

    /// <summary>
    /// Gets the reply. Raises the request's own error if it failed.
    /// </summary>
    /// <returns>The model's text.</returns>
    /// <exception cref="InvalidOperationException">There is no reply yet, or the request was cancelled.</exception>
    public string GetReply() {
        lock (_gate) {
            _error?.Throw();
            return _state switch {
                Completed => _reply,
                Cancelled => throw new InvalidOperationException("The request was cancelled, so there is no reply."),
                Tool => throw new InvalidOperationException($"There is no reply yet: the model waits for the result of the tool \"{_call?.Name}\"."),
                _ => throw new InvalidOperationException("There is no reply yet: the request is still running."),
            };
        }
    }

    /// <summary>
    /// Gets why the model stopped: <c>stop</c>, <c>length</c> (the reply is cut off), <c>content_filter</c> (declined), or another reason of the provider's.
    /// </summary>
    /// <returns>The reason, or an empty string when there is none (yet).</returns>
    public string GetFinishReason() {
        lock (_gate)
            return _finishReason;
    }

    /// <summary>
    /// Cancels the request. Does nothing when it has already ended.
    /// </summary>
    public void Cancel() {
        _cancellation.Cancel();
        var watch = Stopwatch.StartNew();
        lock (_gate) {
            while (_state is Running or Tool) {
                var left = (int)(CancelWait - watch.ElapsedMilliseconds);
                if (left <= 0)
                    break;
                Monitor.Wait(_gate, left);
            }
        }
    }

    /// <summary>
    /// Gets the tool that the model asked for.
    /// </summary>
    /// <returns>The tool's name, and its arguments as a JSON object.</returns>
    /// <exception cref="InvalidOperationException">No tool is waiting.</exception>
    public (string Name, string Arguments) GetToolCall() {
        lock (_gate)
            return _call is { } call ? (call.Name, call.Arguments) : throw NoToolWaiting();
    }

    /// <summary>
    /// Gives the model the result of the tool it asked for, after which the request goes on.
    /// </summary>
    /// <param name="result">The result, as text.</param>
    /// <exception cref="InvalidOperationException">No tool is waiting.</exception>
    public void SubmitToolResult(string result) {
        lock (_gate) {
            var call = _call ?? throw NoToolWaiting();
            _call = null;
            _state = Running;
            call.Result.TrySetResult(result ?? string.Empty);
        }
    }

    /// <summary>
    /// Asks the client of the current run for a tool's result.
    /// </summary>
    /// <param name="name">The tool's name.</param>
    /// <param name="arguments">The arguments, as a JSON object.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The client's result.</returns>
    /// <exception cref="InvalidOperationException">The code isn't running for a COM client.</exception>
    public static async Task<string> AskClientAsync(string name, string arguments, CancellationToken cancellationToken) {
        var run = s_current.Value ?? throw new InvalidOperationException($"The tool \"{name}\" can only be used in a run started with StartRun.");
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => result.TrySetCanceled(cancellationToken));
        lock (run._gate) {
            run._call = (name, arguments, result);
            run._state = Tool;
            Monitor.PulseAll(run._gate);
        }
        return await result.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the request and records how it ended.
    /// </summary>
    /// <param name="work">The request.</param>
    private async Task WorkAsync(Func<CancellationToken, Task<(string Reply, ChatFinishReason? Reason)>> work) {
        s_current.Value = this;
        try {
            var (reply, reason) = await work(_cancellation.Token).ConfigureAwait(false);
            End(Completed, reply, reason?.Value);
        } catch (Exception) when (_cancellation.IsCancellationRequested) {
            End(Cancelled);
        } catch (Exception error) {
            // Kept for GetReply, because an error on this thread has nobody else to go to.
            End(Failed, error: error);
        }
    }

    /// <summary>
    /// Records how the request ended.
    /// </summary>
    /// <param name="state">The final state.</param>
    /// <param name="reply">The reply.</param>
    /// <param name="reason">Why the model stopped.</param>
    /// <param name="error">The error.</param>
    private void End(string state, string? reply = null, string? reason = null, Exception? error = null) {
        lock (_gate) {
            _state = state;
            _call = null;
            _reply = reply ?? string.Empty;
            _finishReason = reason ?? string.Empty;
            _error = error is null ? null : ExceptionDispatchInfo.Capture(error);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// The error for tool members used when no tool is waiting.
    /// </summary>
    /// <returns>The exception to throw.</returns>
    private static InvalidOperationException NoToolWaiting() => new("No tool is waiting for a result. Check that WaitForRun returned \"tool\".");
}
