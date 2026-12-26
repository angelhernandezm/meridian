// ============================================================================
// Meridian
// File: AnthropicEffort.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// The levels of work an Anthropic model can put into an answer, set through
// ModelOptions.Anthropic.Effort.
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

namespace Meridian.Models.Providers;

/// <summary>
/// How much work an Anthropic model puts into an answer. Not every model offers every level.
/// </summary>
public enum AnthropicEffort {
    /// <summary>
    /// The fastest and cheapest, for simple tasks.
    /// </summary>
    Low,

    /// <summary>
    /// A balance of cost and quality.
    /// </summary>
    Medium,

    /// <summary>
    /// For tasks that need careful reasoning.
    /// </summary>
    High,

    /// <summary>
    /// For long tasks with many steps, such as coding and agents.
    /// </summary>
    ExtraHigh,

    /// <summary>
    /// The most the model can do, whatever it costs.
    /// </summary>
    Max
}
