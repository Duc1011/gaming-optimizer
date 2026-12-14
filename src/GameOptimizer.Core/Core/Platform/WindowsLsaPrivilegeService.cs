using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Native advapi32.dll LSA Policy wrapper for managing user privileges such as SeLockMemoryPrivilege
/// (Large Pages support for games that request MEM_LARGE_PAGES).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsLsaPrivilegeService : ILsaPrivilegeService
{
    private const uint PolicyLookupNames = 0x00000800;
    private const uint PolicyCreateAccount = 0x00000010;
    private const uint PolicyViewLocalInformation = 0x00000001;
    private const uint StatusObjectNameNotFound = 0xC0000034;

    public bool HasPrivilege(string privilegeName)
    {
        if (string.IsNullOrWhiteSpace(privilegeName))
        {
            return false;
        }

        var sidBytes = GetCurrentUserSidBytes();
        if (sidBytes is null)
        {
            return false;
        }

        var status = OpenLocalPolicy(PolicyLookupNames | PolicyViewLocalInformation, out var policy);
        if (status != 0 || policy == IntPtr.Zero)
        {
            return false;
        }

        var sidPtr = AllocBytes(sidBytes);
        try
        {
            var rc = LsaEnumerateAccountRights(policy, sidPtr, out var rightsPtr, out var count);
            if (rc == StatusObjectNameNotFound || rc != 0 || rightsPtr == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                var itemSize = Marshal.SizeOf<LSA_UNICODE_STRING>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<LSA_UNICODE_STRING>(IntPtr.Add(rightsPtr, i * itemSize));
                    if (item.Buffer != IntPtr.Zero && item.Length > 0)
                    {
                        var text = Marshal.PtrToStringUni(item.Buffer, item.Length / 2);
                        if (string.Equals(text, privilegeName, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
            finally
            {
                LsaFreeMemory(rightsPtr);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(sidPtr);
            LsaClose(policy);
        }
    }

    public bool GrantPrivilege(string privilegeName) => ModifyPrivilege(privilegeName, grant: true);

    public bool RevokePrivilege(string privilegeName) => ModifyPrivilege(privilegeName, grant: false);

    private static bool ModifyPrivilege(string privilegeName, bool grant)
    {
        if (string.IsNullOrWhiteSpace(privilegeName))
        {
            return false;
        }

        var sidBytes = GetCurrentUserSidBytes();
        if (sidBytes is null)
        {
            return false;
        }

        var status = OpenLocalPolicy(PolicyLookupNames | PolicyCreateAccount, out var policy);
        if (status != 0 || policy == IntPtr.Zero)
        {
            return false;
        }

        var sidPtr = AllocBytes(sidBytes);
        var textPtr = Marshal.StringToHGlobalUni(privilegeName);
        try
        {
            var right = new LSA_UNICODE_STRING
            {
                Length = (ushort)(privilegeName.Length * 2),
                MaximumLength = (ushort)((privilegeName.Length + 1) * 2),
                Buffer = textPtr,
            };

            var rights = new[] { right };
            var rc = grant
                ? LsaAddAccountRights(policy, sidPtr, rights, 1)
                : LsaRemoveAccountRights(policy, sidPtr, false, rights, 1);
            return rc == 0 || (!grant && rc == StatusObjectNameNotFound);
        }
        finally
        {
            Marshal.FreeHGlobal(textPtr);
            Marshal.FreeHGlobal(sidPtr);
            LsaClose(policy);
        }
    }

    private static uint OpenLocalPolicy(uint access, out IntPtr policy)
    {
        var attrs = new LSA_OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<LSA_OBJECT_ATTRIBUTES>() };
        return LsaOpenPolicy(IntPtr.Zero, ref attrs, access, out policy);
    }

    private static byte[]? GetCurrentUserSidBytes()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            var sid = id.User;
            if (sid is null)
            {
                return null;
            }

            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    private static IntPtr AllocBytes(byte[] bytes)
    {
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return ptr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LSA_UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LSA_OBJECT_ATTRIBUTES
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [DllImport("advapi32.dll")]
    private static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES objectAttributes, uint desiredAccess, out IntPtr policyHandle);

    [DllImport("advapi32.dll")]
    private static extern uint LsaClose(IntPtr objectHandle);

    [DllImport("advapi32.dll")]
    private static extern uint LsaFreeMemory(IntPtr buffer);

    [DllImport("advapi32.dll")]
    private static extern uint LsaEnumerateAccountRights(IntPtr policyHandle, IntPtr accountSid, out IntPtr userRights, out uint countOfRights);

    [DllImport("advapi32.dll")]
    private static extern uint LsaAddAccountRights(IntPtr policyHandle, IntPtr accountSid, LSA_UNICODE_STRING[] userRights, uint countOfRights);

    [DllImport("advapi32.dll")]
    private static extern uint LsaRemoveAccountRights(IntPtr policyHandle, IntPtr accountSid, [MarshalAs(UnmanagedType.U1)] bool allRights, LSA_UNICODE_STRING[] userRights, uint countOfRights);
}
