// ============================================================================
// Meridian
// File: RetryAfter.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// How long a service asked to wait before the next attempt (the Retry-After
// header), read from the exceptions the provider SDKs throw. The Anthropic SDK
// leaves the header out of its exceptions, so a handler on its connection
// passes it along instead.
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

using System.ClientModel;
using System.Globalization;
using Azure;

namespace Meridian.Models.Providers;

/// <summary>
/// Finds the wait a service asked for after a failed call.
/// </summary>
internal static class RetryAfter {
    /// <summary>
    /// Where <see cref="RetryAfterHandler" /> leaves the header of the current call.
    /// </summary>
    private static readonly AsyncLocal<Slot?> s_current = new();

    /// <summary>
    /// Starts listening for the header of the next call made from the current method.
    /// </summary>
    /// <returns>The slot that receives the header.</returns>
    public static Slot Listen() => s_current.Value = new Slot();

    /// <summary>
    /// Records a response's header for whoever is listening.
    /// </summary>
    /// <param name="response">The response received.</param>
    public static void Record(HttpResponseMessage response) {
        if (s_current.Value is { } slot)
            slot.Header = response.Headers.TryGetValues("Retry-After", out var values) ? values.FirstOrDefault() : null;
    }

    /// <summary>
    /// Gets the wait the service asked for.
    /// </summary>
    /// <param name="failure">The exception the call ended with.</param>
    /// <param name="slot">The slot the call's header was recorded in.</param>
    /// <returns>The wait, or <see langword="null" /> when the service didn't ask for one.</returns>
    public static TimeSpan? From(Exception failure, Slot slot) => Parse(failure switch {
        ClientResultException client when client.GetRawResponse() is { } response && response.Headers.TryGetValue("Retry-After", out var value) => value,
        RequestFailedException azure when azure.GetRawResponse() is { } response && response.Headers.TryGetValue("Retry-After", out var value) => value,
        _ => slot.Header,
    });

    /// <summary>
    /// Reads the header, which holds either seconds or a date.
    /// </summary>
    /// <param name="header">The header's value.</param>
    /// <returns>The wait, or <see langword="null" /> when there is none.</returns>
    private static TimeSpan? Parse(string? header) {
        if (double.TryParse(header, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) && seconds < TimeSpan.MaxValue.TotalSeconds)
            return TimeSpan.FromSeconds(seconds);
        if (DateTimeOffset.TryParse(header, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return date > DateTimeOffset.UtcNow ? date - DateTimeOffset.UtcNow : TimeSpan.Zero;
        return null;
    }

    /// <summary>
    /// Holds one call's header.
    /// </summary>
    internal sealed class Slot {
        /// <summary>
        /// Gets or sets the header's value.
        /// </summary>
        /// <value>The value, or <see langword="null" /> when the response had none.</value>
        public string? Header { get; set; }
    }
}

/// <summary>
/// Passes the Retry-After header of each response to <see cref="RetryAfter" />.
/// </summary>
internal sealed class RetryAfterHandler : DelegatingHandler {
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        RetryAfter.Record(response);
        return response;
    }
}
