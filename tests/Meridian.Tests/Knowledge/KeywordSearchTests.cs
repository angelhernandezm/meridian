// ============================================================================
// Meridian
// File: KeywordSearchTests.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Tests for search and memory by words alone, which work without embeddings,
// and for how AddMeridian registers them.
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

using Meridian.Agents.Memory;
using Meridian.Hosting;
using Meridian.Knowledge.Retrieval;
using Meridian.Knowledge.SemanticStore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Meridian.Tests.Knowledge;

/// <summary>
/// Tests for keyword-only retrieval and memory.
/// </summary>
public class KeywordSearchTests {
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<InMemorySemanticStore> StoreAsync(params string[] texts) {
        var store = new InMemorySemanticStore();
        foreach (var text in texts)
            await store.UpsertAsync(new SemanticRecord(text, [], text), Token);
        return store;
    }

    /// <summary>
    /// A store that can only compare vectors.
    /// </summary>
    private sealed class VectorOnlyStore : ISemanticStore {
        private readonly InMemorySemanticStore _inner = new();
        public Task UpsertAsync(SemanticRecord record, CancellationToken cancellationToken = default) => _inner.UpsertAsync(record, cancellationToken);
        public Task UpsertManyAsync(IReadOnlyList<SemanticRecord> records, CancellationToken cancellationToken = default) => _inner.UpsertManyAsync(records, cancellationToken);
        public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(float[] queryVector, int topK, CancellationToken cancellationToken = default) => _inner.SearchAsync(queryVector, topK, cancellationToken);
        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) => _inner.DeleteAsync(id, cancellationToken);
    }

    [Fact]
    public async Task Returns_the_best_matches_first_and_leaves_out_the_rest() {
        var store = await StoreAsync("Refunds take five days.", "Shipping takes five days.", "We open at nine.");

        var hits = await store.SearchKeywordsAsync("how many days do refunds take", 5, Token);

        Assert.Equal(["Refunds take five days.", "Shipping takes five days."], hits.Select(hit => hit.Record.Text));
        Assert.Single(await store.SearchKeywordsAsync("how many days do refunds take", 1, Token));
        Assert.Empty(await store.SearchKeywordsAsync("days", 0, Token));
    }

    [Theory]
    [InlineData("corazón", "El corazón alegre", "La razón pura")]
    [InlineData("שלום", "שלום עולם", "ספר התורה")]
    public async Task Finds_words_in_other_alphabets(string query, string match, string other) {
        var store = await StoreAsync(other, match);

        Assert.Equal(match, Assert.Single(await store.SearchKeywordsAsync(query, 5, Token)).Record.Text);
    }

    [Fact]
    public async Task Vector_search_skips_records_without_a_vector() {
        var store = await StoreAsync("no vector");
        await store.UpsertAsync(new SemanticRecord("1", [1f, 0f], "vector"), Token);

        Assert.Equal("vector", Assert.Single(await store.SearchAsync([1f, 0f], 5, Token)).Record.Text);
    }

    [Fact]
    public async Task Registered_retrieval_and_memory_need_no_model() {
        var services = new ServiceCollection();
        services.AddMeridian(options => options.AddSemanticStore().AddKeywordRetrieval().AddKeywordMemory());
        using var provider = services.BuildServiceProvider();
        var memory = provider.GetRequiredService<IMeridianMemory>();

        var id = await memory.RememberAsync("The customer prefers email.", cancellationToken: Token);
        await memory.RememberAsync("The office is in Madrid.", cancellationToken: Token);

        Assert.Equal(id, Assert.Single(await memory.RecallAsync("email or phone?", 5, Token)).Id);
        Assert.Single(await provider.GetRequiredService<IRetriever>().RetrieveAsync("email", 5, cancellationToken: Token));
        await memory.ForgetAsync(id, Token);
        Assert.Empty(await memory.RecallAsync("email or phone?", 5, Token));
    }

    [Fact]
    public void A_store_without_word_search_gives_a_clear_error() {
        var services = new ServiceCollection();
        services.AddMeridian(options => options.AddSemanticStore<VectorOnlyStore>().AddKeywordRetrieval());
        using var provider = services.BuildServiceProvider();

        var error = Assert.Throws<InvalidOperationException>(provider.GetRequiredService<IRetriever>);

        Assert.Contains(nameof(VectorOnlyStore), error.Message);
        Assert.Contains(nameof(IKeywordSearchStore), error.Message);
    }
}
