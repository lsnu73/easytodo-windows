using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace easyTodo.App.Ai;

/// <summary>
/// 加密主密钥存取（开发文档 8.3）：Windows 凭据管理器，账户名固定 easytodo/crypto-key。
/// 首次使用生成 32 字节随机主密钥；主密钥与厂商 id 解耦（改名/增删厂商不触碰凭据库）。
/// </summary>
public static class CredentialStore
{
    public const string AccountName = "easytodo/crypto-key";
    private const int CredentialTypeGeneric = 1;
    private const int PersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credentialPtr);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    /// <summary>取主密钥（不存在则生成并写入）。失败抛 Win32Exception，由调用方降级。</summary>
    public static byte[] GetOrCreateMasterKey()
    {
        var existing = Read();
        if (existing is { Length: 32 }) return existing;

        var key = ApiKeyCipher.GenerateMasterKey();
        Write(key);
        return key;
    }

    /// <summary>重新生成主密钥（轮换：旧密文将不可解，需逐厂商重录，开发文档 8.3/8.7-10）。</summary>
    public static byte[] RegenerateMasterKey()
    {
        var key = ApiKeyCipher.GenerateMasterKey();
        Write(key);
        return key;
    }

    private static byte[]? Read()
    {
        if (!CredRead(AccountName, CredentialTypeGeneric, 0, out var ptr))
            return null;
        try
        {
            var cred = Marshal.PtrToStructure<Credential>(ptr);
            if (cred.CredentialBlobSize <= 0) return null;
            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    private static void Write(byte[] blob)
    {
        var ptr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, ptr, blob.Length);
            var cred = new Credential
            {
                Flags = 0,
                Type = CredentialTypeGeneric,
                TargetName = AccountName,
                Comment = "easyTodo providers.json API Key 加密主密钥",
                CredentialBlobSize = blob.Length,
                CredentialBlob = ptr,
                Persist = PersistLocalMachine,
                AttributeCount = 0,
                Attributes = IntPtr.Zero,
                TargetAlias = "",
                UserName = AccountName,
            };
            if (!CredWrite(ref cred, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "主密钥写入凭据管理器失败");
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }
}
