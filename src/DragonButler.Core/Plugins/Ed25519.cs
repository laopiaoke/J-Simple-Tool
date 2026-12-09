using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DragonButler.Core.Plugins;

/// <summary>
/// Ed25519（RFC 8032）的签名与校验，纯托管实现。
///
/// <para>
/// <b>为什么自己写、不引第三方库</b>：技术栈冻结只放行五个包，为了一个加载时校验
/// 再塞一个密码学库进去不值。这里的用量是「装一个插件验一次签」，性能完全不敏感，
/// 所以走 BigInteger + 仿射坐标，代码短、可读、好审。
/// </para>
///
/// <para>
/// <b>它不干的事</b>：不做侧信道防护。<see cref="Sign"/> 只在测试与离线打包脚本里
/// 用（私钥永远不进仓库），<see cref="Verify"/> 只处理公开数据（公钥、签名、包字节），
/// 时序泄漏没有可利用的面。
/// </para>
/// </summary>
public static class Ed25519
{
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    private static readonly BigInteger Q =
        BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");

    /// <summary>-121665/121666 mod p。</summary>
    private static readonly BigInteger D = Mod(-121665 * ModInverse(121666));

    /// <summary>√-1 mod p。</summary>
    private static readonly BigInteger SqrtM1 = BigInteger.ModPow(2, (P - 1) / 4, P);

    /// <summary>基点 B。</summary>
    private static readonly (BigInteger X, BigInteger Y) Base =
    (
        BigInteger.Parse("15112221349535400772501151409588531511454012693041857206046113283949847762202"),
        BigInteger.Parse("46316835694926478169428394003475163141307993866256225615783033603165251855960")
    );

    /// <summary>公钥字节数。</summary>
    public const int PublicKeySize = 32;

    /// <summary>签名字节数（R ‖ S）。</summary>
    public const int SignatureSize = 64;

    /// <summary>私钥种子字节数。</summary>
    public const int SeedSize = 32;

    /// <summary>
    /// 验签。
    /// <b>三个参数任何一个长度不对都返回 false</b>，不抛——调用方在加载闸门里
    /// 只关心「过没过」，异常会把「包坏了」和「签名不对」混成一件事。
    /// </summary>
    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeySize || signature.Length != SignatureSize) return false;

        byte[] rBytes = signature[..32].ToArray();
        BigInteger s = FromLittleEndian(signature[32..]);
        if (s >= Q) return false;

        byte[] publicKeyBytes = publicKey.ToArray();
        byte[] messageBytes = message.ToArray();

        if (!TryDecode(publicKeyBytes, out var a)) return false;
        if (!TryDecode(rBytes, out var r)) return false;

        BigInteger k = HashToScalar(rBytes, publicKeyBytes, messageBytes);

        var left = ScalarMultiply(s, Base);
        var right = Add(r, ScalarMultiply(k, a));
        return Encode(left).AsSpan().SequenceEqual(Encode(right));
    }

    /// <summary>
    /// 签名。<b>只在测试与离线打包脚本里用。</b>返回 R ‖ S。
    /// </summary>
    public static byte[] Sign(ReadOnlySpan<byte> seed, ReadOnlySpan<byte> message)
    {
        if (seed.Length != SeedSize)
            throw new ArgumentException("种子必须是 32 字节。", nameof(seed));

        byte[] h = SHA512.HashData(seed.ToArray());
        byte[] clamped = h[..32];
        clamped[0] &= 248;
        clamped[31] &= 127;
        clamped[31] |= 64;
        BigInteger a = FromLittleEndian(clamped);
        byte[] prefix = h[32..];

        byte[] publicKey = Encode(ScalarMultiply(a, Base));

        byte[] messageBytes = message.ToArray();
        BigInteger r = HashToScalar(prefix, messageBytes);
        byte[] rBytes = Encode(ScalarMultiply(r, Base));

        BigInteger k = HashToScalar(rBytes, publicKey, messageBytes);
        BigInteger s = (r + k * a) % Q;

        byte[] sig = new byte[SignatureSize];
        rBytes.CopyTo(sig, 0);
        ToLittleEndian(s, 32).CopyTo(sig, 32);
        return sig;
    }

    /// <summary>从种子导出公钥。</summary>
    public static byte[] PublicKeyFromSeed(ReadOnlySpan<byte> seed)
    {
        if (seed.Length != SeedSize)
            throw new ArgumentException("种子必须是 32 字节。", nameof(seed));

        byte[] h = SHA512.HashData(seed.ToArray());
        byte[] clamped = h[..32];
        clamped[0] &= 248;
        clamped[31] &= 127;
        clamped[31] |= 64;
        return Encode(ScalarMultiply(FromLittleEndian(clamped), Base));
    }

    private static BigInteger HashToScalar(byte[] a, byte[] b, byte[] c)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        sha.AppendData(a);
        sha.AppendData(b);
        sha.AppendData(c);
        return FromLittleEndian(sha.GetHashAndReset()) % Q;
    }

    private static BigInteger HashToScalar(byte[] a, byte[] b)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        sha.AppendData(a);
        sha.AppendData(b);
        return FromLittleEndian(sha.GetHashAndReset()) % Q;
    }

    private static BigInteger Mod(BigInteger x)
    {
        BigInteger r = x % P;
        return r.Sign < 0 ? r + P : r;
    }

    private static BigInteger ModInverse(BigInteger a) => BigInteger.ModPow(Mod(a), P - 2, P);

    /// <summary>扭曲爱德华兹曲线上的点加法（a = -1）。单位元是 (0, 1)。</summary>
    private static (BigInteger X, BigInteger Y) Add((BigInteger X, BigInteger Y) p1, (BigInteger X, BigInteger Y) p2)
    {
        BigInteger t = Mod(D * p1.X * p2.X * p1.Y * p2.Y);
        BigInteger x = Mod((p1.X * p2.Y + p2.X * p1.Y) * ModInverse(1 + t));
        BigInteger y = Mod((p1.Y * p2.Y + p1.X * p2.X) * ModInverse(1 - t));
        return (x, y);
    }

    private static (BigInteger X, BigInteger Y) ScalarMultiply(BigInteger scalar, (BigInteger X, BigInteger Y) point)
    {
        (BigInteger X, BigInteger Y) result = (BigInteger.Zero, BigInteger.One); // 单位元
        (BigInteger X, BigInteger Y) addend = point;
        BigInteger k = scalar;
        while (k > 0)
        {
            if (!k.IsEven) result = Add(result, addend);
            addend = Add(addend, addend);
            k >>= 1;
        }
        return result;
    }

    private static bool TryDecode(ReadOnlySpan<byte> encoded, out (BigInteger X, BigInteger Y) point)
    {
        point = (BigInteger.Zero, BigInteger.One);
        if (encoded.Length != 32) return false;

        byte[] copy = encoded.ToArray();
        bool xOdd = (copy[31] & 0x80) != 0;
        copy[31] &= 0x7F;

        BigInteger y = FromLittleEndian(copy);
        if (y >= P) return false;

        // x² = (y² − 1) / (d·y² + 1)
        BigInteger y2 = Mod(y * y);
        BigInteger numerator = Mod(y2 - 1);
        BigInteger denominator = Mod(D * y2 + 1);
        if (denominator.IsZero) return false;

        BigInteger x2 = Mod(numerator * ModInverse(denominator));

        BigInteger x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (Mod(x * x - x2) != 0) x = Mod(x * SqrtM1);
        if (Mod(x * x - x2) != 0) return false;   // 不是曲线上的点

        if (x.IsZero && xOdd) return false;
        if (x.IsEven != !xOdd) x = P - x;

        point = (x, y);
        return true;
    }

    private static byte[] Encode((BigInteger X, BigInteger Y) point)
    {
        byte[] bytes = ToLittleEndian(point.Y, 32);
        if (!point.X.IsEven) bytes[31] |= 0x80;
        return bytes;
    }

    private static BigInteger FromLittleEndian(ReadOnlySpan<byte> bytes)
        => new(bytes.ToArray(), isUnsigned: true, isBigEndian: false);

    private static byte[] ToLittleEndian(BigInteger value, int length)
    {
        byte[] raw = value.ToByteArray(isUnsigned: true, isBigEndian: false);
        if (raw.Length == length) return raw;

        byte[] result = new byte[length];
        Array.Copy(raw, result, Math.Min(raw.Length, length));
        return result;
    }

    /// <summary>把字节转成小写十六进制。日志与清单里统一用这个形状。</summary>
    public static string ToHex(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes) sb.Append(b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>解析十六进制。奇数长度或非法字符返回 null。</summary>
    public static byte[]? FromHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return null;
        byte[] result = new byte[hex.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            if (!byte.TryParse(hex.AsSpan(i * 2, 2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out result[i]))
                return null;
        }
        return result;
    }
}
