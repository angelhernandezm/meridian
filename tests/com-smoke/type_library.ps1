# Checks that the type library is registered for this bitness, opens, and describes the classes. Then calls a method
# through it, by its position in the interface, which is what VB6 and VBA do with early binding.
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using DISPPARAMS = System.Runtime.InteropServices.ComTypes.DISPPARAMS; // .NET Framework has two

public static class EarlyBinding {
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void LoadRegTypeLib(ref Guid id, ushort major, ushort minor, int locale, out ITypeLib library);

    [DllImport("oleaut32.dll", PreserveSig = false)]
    static extern void DispInvoke(IntPtr instance, ITypeInfo info, int member, ushort flags, ref DISPPARAMS parameters, IntPtr result, IntPtr error, IntPtr argument);

    public static string Call(string progId, string interfaceId, int member, string argument) {
        var library = new Guid("57f5c2f8-b1ff-4fd8-9e66-0bc7ff5d0a7d");
        ITypeLib types;
        LoadRegTypeLib(ref library, 1, 0, 0, out types);
        var id = new Guid(interfaceId);
        ITypeInfo info;
        types.GetTypeInfoOfGuid(ref id, out info);

        var unknown = Marshal.GetIUnknownForObject(Activator.CreateInstance(Type.GetTypeFromProgID(progId)));
        IntPtr instance;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, ref id, out instance));
        var argumentVariant = Marshal.AllocCoTaskMem(24);
        var resultVariant = Marshal.AllocCoTaskMem(24);
        Marshal.GetNativeVariantForObject(argument, argumentVariant);
        Marshal.GetNativeVariantForObject(null, resultVariant);
        var parameters = new DISPPARAMS { cArgs = 1, rgvarg = argumentVariant };
        // Calls the function at the offset that the type library gives, not through the object's own IDispatch.
        DispInvoke(instance, info, member, 1, ref parameters, resultVariant, IntPtr.Zero, IntPtr.Zero);
        return (string)Marshal.GetObjectForNativeVariant(resultVariant);
    }
}
'@

$reply = [EarlyBinding]::Call('Meridian.ChatService', '2D07154A-839F-4434-B531-F903730453A8', 1, 'early')
if ($reply -ne 'You said: early') { throw "Unexpected reply: $reply" }
$session = [EarlyBinding]::Call('Meridian.AgentService', '3E8C3BBC-341A-459A-AC73-F8B093F17854', 1, 'assistant')
if ($session.Length -ne 32) { throw "Unexpected session: $session" }
$memory = New-Object -ComObject Meridian.MemoryService
[void]$memory.Remember('The office is in Madrid.')
$facts = @($memory.Recall('Which office?', 5))
if ($facts[0] -ne 'The office is in Madrid.') { throw "Unexpected memory: $facts" }
Get-ChildItem 'Registry::HKEY_CLASSES_ROOT\TypeLib\{57f5c2f8-b1ff-4fd8-9e66-0bc7ff5d0a7d}\1.0\0' | ForEach-Object { Write-Host "      $($_.PSChildName): $($_.GetValue(''))" }
Write-Host 'ok    type library'
exit 0
