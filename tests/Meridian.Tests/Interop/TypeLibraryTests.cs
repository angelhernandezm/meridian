// ============================================================================
// Meridian
// File: TypeLibraryTests.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Tests that the type library (the IDL file and the two compiled files)
// matches the C# interfaces. A difference would make early-bound callers call
// the wrong method.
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

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Meridian.Interop.Com.Interfaces;
using Xunit;

namespace Meridian.Tests.Interop;

/// <summary>
/// Compares TypeLibrary/Meridian.Interop.Com.idl and its compiled files with the interfaces.
/// </summary>
public partial class TypeLibraryTests {
    private static readonly Dictionary<Type, string> s_types = new() {
        [typeof(string)] = "BSTR", [typeof(int)] = "long", [typeof(double)] = "double",
        [typeof(string[])] = "SAFEARRAY(BSTR)", [typeof(double[])] = "SAFEARRAY(double)", [typeof(byte[])] = "SAFEARRAY(unsigned char)",
    };

    private static readonly Type[] s_interfaces = [.. typeof(IMeridianChatService).Assembly.GetExportedTypes().Where(type => type.IsInterface)];

    private static string Folder([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Meridian.Interop.Com", "TypeLibrary");

    private static string Idl() => File.ReadAllText(Path.Combine(Folder(), "Meridian.Interop.Com.idl")).ReplaceLineEndings("\n");

    [GeneratedRegex(@"^\s+(\[id.*;)$", RegexOptions.Multiline)]
    private static partial Regex Method();

    /// <summary>
    /// Writes a method the way the IDL file does.
    /// </summary>
    private static string Declare(MethodInfo method) {
        var property = method.IsSpecialName ? method.DeclaringType!.GetProperty(method.Name[4..]) : null;
        var parameters = method.GetParameters().Select(parameter => $"[in] {s_types[parameter.ParameterType]} {parameter.Name}").ToList();
        if (method.ReturnType != typeof(void))
            parameters.Add($"[out, retval] {s_types[method.ReturnType]}* result");
        var id = ((MemberInfo?)property ?? method).GetCustomAttribute<DispIdAttribute>()!.Value;
        return $"[id({id}){(property is null ? "" : ", propget")}] HRESULT {property?.Name ?? method.Name}({string.Join(", ", parameters)});";
    }

    [Fact]
    public void Idl_has_the_same_methods_in_the_same_order() {
        var idl = Idl();
        Assert.Equal(5, s_interfaces.Length);
        Assert.All(s_interfaces, type => {
            var start = idl.IndexOf($"interface {type.Name} : IDispatch", StringComparison.Ordinal);
            Assert.True(start > 0, type.Name);
            var block = idl[start..idl.IndexOf('}', start)];
            var expected = type.GetMethods().OrderBy(method => method.MetadataToken).Select(Declare);
            Assert.Equal(expected, Method().Matches(block).Select(match => match.Groups[1].Value));
        });
    }

    [Fact]
    public void Idl_has_the_same_ids() {
        var idl = Idl();
        var classes = typeof(IMeridianChatService).Assembly.GetExportedTypes().Where(type => type.IsClass).ToList();
        Assert.Equal(5, classes.Count);
        Assert.All(s_interfaces.Concat(classes), type => Assert.Matches($@"uuid\({type.GUID}\)[^\n]*\n\s+(interface|coclass) {type.Name}\b", idl.ToLowerInvariant().Contains(type.GUID.ToString()) ? Regex.Replace(idl, "uuid\\((.*?)\\)", match => match.Value.ToLowerInvariant()) : idl));
        Assert.Contains(typeof(IMeridianChatService).Assembly.GetCustomAttribute<GuidAttribute>()!.Value, idl);
    }

    [Theory]
    [InlineData("x86")]
    [InlineData("x64")]
    public void Compiled_files_are_up_to_date(string bitness) {
        var file = File.ReadAllBytes(Path.Combine(Folder(), $"Meridian.Interop.Com.{bitness}.tlb"));
        var names = Encoding.Latin1.GetString(file);

        Assert.All(s_interfaces, type => {
            Assert.True(file.AsSpan().IndexOf(type.GUID.ToByteArray()) >= 0, type.Name);
            Assert.All(type.GetMethods(), method => {
                Assert.Contains(method.IsSpecialName ? method.Name[4..] : method.Name, names);
                Assert.All(method.GetParameters(), parameter => Assert.Contains(parameter.Name!, names, StringComparison.OrdinalIgnoreCase));
            });
        });
    }
}
