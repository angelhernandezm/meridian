// ============================================================================
// Meridian
// File: TypeLibrary.cs
// Author: Angel Hernandez (me@angelhernandezm.com)
// Description:
// Registers the type library embedded in the comhost DLL, which gives VB6, VBA
// and Delphi early binding and IntelliSense. .NET's own registration covers
// the classes only.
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
using System.Runtime.InteropServices.ComTypes;

namespace Meridian.Interop.Com.Support;

/// <summary>
/// Registers and removes the type library. Failures are ignored: the classes work without it through late binding, and
/// an error here would undo the registration of the classes as well.
/// </summary>
internal static class TypeLibrary {
    /// <summary>
    /// The library's id and version, as in TypeLibrary/Meridian.Interop.Com.idl
    /// </summary>
    private static readonly Guid s_id = new("57f5c2f8-b1ff-4fd8-9e66-0bc7ff5d0a7d");

    /// <summary>
    /// LoadTypeLibEx's REGKIND_REGISTER
    /// </summary>
    private const int RegKindRegister = 1;

    /// <summary>
    /// Registers the type library.
    /// </summary>
    public static void Register() {
        // Next to this assembly. AppContext.BaseDirectory would be the folder of regsvr32.
        var host = Path.ChangeExtension(typeof(TypeLibrary).Assembly.Location, ".comhost.dll");
        // .NET may report the path in its long form, which older development tools can't open.
        if (host.StartsWith(@"\\?\", StringComparison.Ordinal) && !host.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            host = host[4..];
        if (OperatingSystem.IsWindows() && LoadTypeLibEx(host, RegKindRegister, out var library) == 0)
            Marshal.Release(library);
    }

    /// <summary>
    /// Removes the type library.
    /// </summary>
    public static void Unregister() {
        if (OperatingSystem.IsWindows())
            _ = UnRegisterTypeLib(in s_id, 1, 0, 0, Environment.Is64BitProcess ? SYSKIND.SYS_WIN64 : SYSKIND.SYS_WIN32);
    }

    /// <summary>
    /// Loads a type library from a file, and registers it.
    /// </summary>
    /// <param name="file">The file, a DLL with the library among its resources.</param>
    /// <param name="regKind">Whether to register it.</param>
    /// <param name="library">The library, to be released.</param>
    /// <returns>Zero, or an error code.</returns>
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadTypeLibEx(string file, int regKind, out nint library);

    /// <summary>
    /// Removes a type library's registration.
    /// </summary>
    /// <param name="id">The library's id.</param>
    /// <param name="major">Its major version.</param>
    /// <param name="minor">Its minor version.</param>
    /// <param name="locale">Its language.</param>
    /// <param name="kind">32-bit or 64-bit.</param>
    /// <returns>Zero, or an error code.</returns>
    [DllImport("oleaut32.dll")]
    private static extern int UnRegisterTypeLib(in Guid id, ushort major, ushort minor, int locale, SYSKIND kind);
}
