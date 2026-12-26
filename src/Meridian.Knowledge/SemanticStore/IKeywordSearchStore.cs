// ============================================================================
// Meridian
// File: IKeywordSearchStore.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// A store that can be searched by words alone, with no embeddings. Kept apart
// from ISemanticStore so that existing vector stores keep working unchanged; a
// store that offers both implements both.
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

namespace Meridian.Knowledge.SemanticStore;

/// <summary>
/// Searches stored records by the words they share with a query, so it needs no embedding provider.
/// </summary>
public interface IKeywordSearchStore {
    /// <summary>
    /// Finds the records that share the most words with <paramref name="query" />.
    /// </summary>
    /// <param name="query">The words to look for.</param>
    /// <param name="topK">The maximum number of records to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching records, best first. Records that share no word are left out.</returns>
    Task<IReadOnlyList<SemanticSearchHit>> SearchKeywordsAsync(string query, int topK, CancellationToken cancellationToken = default);
}
