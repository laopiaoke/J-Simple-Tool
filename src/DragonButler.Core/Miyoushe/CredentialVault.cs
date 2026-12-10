using System.Runtime.InteropServices;
using System.Text;

namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 米游社那四件套（cookie_token / stoken / stuid / mid）的落盘容器（v2 / B1）。
///
/// <para>
/// <b>为什么单独一个文件、而且不进 shell.json</b>：shell.json 是明文 JSON，
/// <c>ShellSettingsStore.Save</c> 直接 <c>File.WriteAllText</c> 写出去；设置页会显示它的路径，
/// 设置备份会整份拷走。凭证一旦写进去，就等于「日志、截图、备份包、预览界面」
/// 四条路同时漏。所以凭证单独一个文件，内容整体过一遍 DPAPI。
/// </para>
///
/// <para>
/// <b>为什么不用 <c>System.Security.Cryptography.ProtectedData</c></b>：它在
/// <c>net8.0</c> 下不是框架自带的，要额外引 NuGet 包；而这个仓库的红线是零第三方依赖。
/// 于是直接 P/Invoke <c>crypt32.dll</c> 的 <c>CryptProtectData</c> / <c>CryptUnprotectData</c>，
/// 两者是同一份系统实现，拿到的东西一模一样。
/// </para>
///
/// <para>
/// <b>这条保护的边界必须说清楚</b>：DPAPI user scope 挡住的是「<b>别的 Windows 账户</b>」，
/// 不是「同一个账户下的别的程序」。同一账户里的任何进程都能调 <c>CryptUnprotectData</c>
/// 把它解回来——这是 Windows 的设计，不是这里的漏洞。界面上照这个口径写，不许含糊成
/// 「加密保存，安全」。
/// </para>
///
/// <para>
/// 文件格式：<c>MAGIC(8B) | VERSION(4B, little-endian int32) | DPAPI blob</c>。
/// MAGIC 是 <c>JSTSEAL1</c>。MAGIC 或 VERSION 不对时一律当成「没有凭证」返回 null——
/// 不抛异常、不做兼容猜测：一个来路不明的文件，最安全的处理就是当它不存在。
/// </para>
/// </summary>
public static class CredentialVault
{
    /// <summary>文件头魔数。改它等于让所有老文件作废，别随手改。</summary>
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("JSTSEAL1");

    /// <summary>容器格式版本。目前只有 1。</summary>
    public const int Version = 1;

    /// <summary>头部长：魔数 8 + 版本 4。</summary>
    private const int HeaderLength = 12;

    /// <summary>
    /// 默认位置：<c>%LocalAppData%\DragonButler\v2\miyoushe.secret</c>。
    ///
    /// <para>环境变量 <c>DRAGONBUTLER_MIYOUSHE_SECRET</c> 可以覆盖它，测试靠这个把文件写进临时目录。</para>
    /// </summary>
    public const string PathVariable = "DRAGONBUTLER_MIYOUSHE_SECRET";

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DragonButler",
        "v2",
        "miyoushe.secret");

    /// <summary>取实际要用的路径：有环境变量就用它，否则用默认位置。</summary>
    public static string ResolvePath()
    {
        string? over = Environment.GetEnvironmentVariable(PathVariable);
        return string.IsNullOrWhiteSpace(over) ? DefaultPath : over;
    }

    /// <summary>
    /// 把一份凭据写进容器。父目录不存在会建出来。
    ///
    /// <para>写失败（磁盘满、被占用、DPAPI 拒绝）时抛出来，由界面层说一句人话——
    /// 这里不吞异常：悄悄没存上，用户下次打开会以为登录丢了。</para>
    /// </summary>
    public static void Save(string path, MiyousheCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (!credential.CanSign)
            throw new ArgumentException(
                "空凭据不该写进容器：至少要 cookie_token，或者 stoken + uid。", nameof(credential));

        byte[] plain = Encoding.UTF8.GetBytes(credential.ToJson());
        byte[] cipher = Protect(plain);

        var file = new byte[HeaderLength + cipher.Length];
        Buffer.BlockCopy(Magic, 0, file, 0, Magic.Length);
        BitConverter.GetBytes(Version).CopyTo(file, Magic.Length);
        Buffer.BlockCopy(cipher, 0, file, HeaderLength, cipher.Length);

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, file);
    }

    /// <summary>
    /// 读回一份凭据。文件不在、头不对、解不开、解出来不是合法 JSON——一律返回 null。
    ///
    /// <para>这四种情况在界面上是同一句话：「还没登录」。区分它们对用户没有用，
    /// 只会让人去查一个他改不了的原因。</para>
    /// </summary>
    public static MiyousheCredential? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            byte[] file = File.ReadAllBytes(path);
            if (file.Length <= HeaderLength) return null;

            for (int i = 0; i < Magic.Length; i++)
            {
                if (file[i] != Magic[i]) return null;
            }

            int version = BitConverter.ToInt32(file, Magic.Length);
            if (version != Version) return null;

            var cipher = new byte[file.Length - HeaderLength];
            Buffer.BlockCopy(file, HeaderLength, cipher, 0, cipher.Length);

            byte[] plain = Unprotect(cipher);
            return MiyousheCredential.FromJson(Encoding.UTF8.GetString(plain));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                      or System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>删掉容器。文件本来就不在也算成功。</summary>
    public static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>文件在不在。界面用它区分「没登录」和「登录过但读不出来」。</summary>
    public static bool Exists(string path) => File.Exists(path);

    // ===== DPAPI =====

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr promptStruct, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr promptStruct, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    /// <summary>不弹任何系统对话框。后台线程上弹框会把整个程序挂住。</summary>
    private const int UiForbidden = 0x1;

    private static byte[] Protect(byte[] plain)
    {
        GCHandle pin = GCHandle.Alloc(plain, GCHandleType.Pinned);
        var emptyEntropy = new DataBlob();
        try
        {
            var input = new DataBlob { Size = plain.Length, Data = pin.AddrOfPinnedObject() };
            if (!CryptProtectData(ref input, null, ref emptyEntropy, IntPtr.Zero, IntPtr.Zero, UiForbidden, out DataBlob output))
                throw new System.Security.Cryptography.CryptographicException(
                    "DPAPI 加密失败，Win32 错误码 " + Marshal.GetLastWin32Error());

            try
            {
                var buffer = new byte[output.Size];
                Marshal.Copy(output.Data, buffer, 0, output.Size);
                return buffer;
            }
            finally
            {
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }
        finally
        {
            pin.Free();
        }
    }

    private static byte[] Unprotect(byte[] cipher)
    {
        GCHandle pin = GCHandle.Alloc(cipher, GCHandleType.Pinned);
        var emptyEntropy = new DataBlob();
        try
        {
            var input = new DataBlob { Size = cipher.Length, Data = pin.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref input, IntPtr.Zero, ref emptyEntropy, IntPtr.Zero, IntPtr.Zero, UiForbidden, out DataBlob output))
                throw new System.Security.Cryptography.CryptographicException(
                    "DPAPI 解密失败，Win32 错误码 " + Marshal.GetLastWin32Error());

            try
            {
                var buffer = new byte[output.Size];
                Marshal.Copy(output.Data, buffer, 0, output.Size);
                return buffer;
            }
            finally
            {
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }
        finally
        {
            pin.Free();
        }
    }
}
