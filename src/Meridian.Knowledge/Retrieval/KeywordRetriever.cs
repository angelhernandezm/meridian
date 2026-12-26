// ============================================================================
// Meridian
// File: KeywordRetriever.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Retrieval by words alone: no embeddings, so no second AI provider and no
// cost per search. Suits exact terms and apps whose chat provider has no
// embeddings.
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
using Meridian.Knowledge.SemanticStore;
using Meridian.Observability.Metrics;
using Meridian.Observability.Tracing;

namespace Meridian.Knowledge.Retrieval;

/// <summary>
/// An <see cref="IRetriever" /> that ranks passages by the words they share with the query.
/// </summary>
/// <param name="store">The store to search.</param>
public sealed class KeywordRetriever(IKeywordSearchStore store) : IRetriever {
    /// <summary>
    /// The store
    /// </summary>
    private readonly IKeywordSearchStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Retrieves the passages that share the most words with <paramref name="query" />.
    /// </summary>
    /// <param name="query">The query text.</param>
    /// <param name="topK">The maximum number of passages to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching passages, best first.</returns>
    public async Task<IReadOnlyList<RetrievedPassage>> RetrieveAsync(string query, int topK = 5, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        using var activity = MeridianTelemetry.ActivitySource.StartActivity("meridian.retrieval.keyword");
        var stopwatch = Stopwatch.StartNew();

        var hits = await _store.SearchKeywordsAsync(query, topK, cancellationToken).ConfigureAwait(false);
        var passages = hits.Select(hit => new RetrievedPassage(hit.Record.Id, hit.Record.Text, hit.Score, hit.Record.Metadata)).ToArray();

        stopwatch.Stop();
        MeridianMetrics.Latency.Record(stopwatch.Elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("operation", "retrieval.keyword"));
        MeridianMetrics.RetrievalHits.Record(passages.Length, new KeyValuePair<string, object?>("kind", "keyword"));
        activity?.SetTag("meridian.retrieval.hits", passages.Length);

        return passages;
    }
}
