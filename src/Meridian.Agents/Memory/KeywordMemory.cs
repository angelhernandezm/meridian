// ============================================================================
// Meridian
// File: KeywordMemory.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Long-term memory that is searched by words instead of embeddings, for hosts
// whose providers have no embeddings.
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

using Meridian.Knowledge.SemanticStore;

namespace Meridian.Agents.Memory;

/// <summary>
/// An <see cref="IMeridianMemory" /> that recalls facts by the words they share with the query.
/// </summary>
/// <param name="store">The store that holds the facts.</param>
/// <param name="search">The same store's word search.</param>
public sealed class KeywordMemory(ISemanticStore store, IKeywordSearchStore search) : IMeridianMemory {
    /// <summary>
    /// The store
    /// </summary>
    private readonly ISemanticStore _store = store ?? throw new ArgumentNullException(nameof(store));
    /// <summary>
    /// The word search
    /// </summary>
    private readonly IKeywordSearchStore _search = search ?? throw new ArgumentNullException(nameof(search));

    /// <inheritdoc />
    public async Task<string> RememberAsync(string text, IReadOnlyDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var id = Guid.NewGuid().ToString("n");
        await _store.UpsertAsync(new SemanticRecord(id, [], text, metadata), cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemoryEntry>> RecallAsync(string query, int topK = 5, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        var hits = await _search.SearchKeywordsAsync(query, topK, cancellationToken).ConfigureAwait(false);
        return hits.Select(hit => new MemoryEntry(hit.Record.Id, hit.Record.Text, hit.Score, hit.Record.Metadata)).ToArray();
    }

    /// <inheritdoc />
    public Task ForgetAsync(string id, CancellationToken cancellationToken = default) => _store.DeleteAsync(id, cancellationToken);
}
