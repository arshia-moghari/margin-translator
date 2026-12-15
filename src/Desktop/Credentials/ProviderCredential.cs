using Margin.Contracts;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Margin.Desktop.Credentials;

internal static class ProviderCredential
{
    private static string Target(ApiProvider provider) => $"Margin.LiveTranslator/{provider}";
    private const uint Generic = 1;
    private const uint LocalMachine = 2;
    private const int NotFound = 1168;

    public static string? Read(ApiProvider provider)
    {
        if (!CredRead(Target(provider), Generic, 0, out var address))
        {
            int error = Marshal.GetLastWin32Error();
            if (error == NotFound) return null;
            throw new Win32Exception(error);
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(address);
            return Marshal.PtrToStringUni(credential.Blob, checked((int)credential.Size / 2));
        }
        finally { CredFree(address); }
    }

    public static void Save(ApiProvider provider, string key)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(key);
        if (bytes.Length > 2560) throw new ArgumentException("The API key is too long.");
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var value = new Credential {
                Type = Generic, TargetName = Target(provider), Size = (uint)bytes.Length,
                Blob = handle.AddrOfPinnedObject(), Persist = LocalMachine, UserName = provider.ToString()
            };
            if (!CredWrite(ref value, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { CryptographicOperations.ZeroMemory(bytes); handle.Free(); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint Size;
        public IntPtr Blob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", EntryPoint="CredReadW", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint="CredWriteW", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
