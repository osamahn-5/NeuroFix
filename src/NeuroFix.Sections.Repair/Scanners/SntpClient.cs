using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace NeuroFix.Sections.Repair.Scanners;

/// <summary>قياس فرق ساعة الجهاز عن خادم وقت. null عند أي فشل.</summary>
public interface ISntpClient
{
    Task<TimeSpan?> TryGetOffsetAsync(CancellationToken ct);
}

/// <summary>
/// عميل SNTP صغير (RFC 4330) لقراءة الوقت فقط — لا يغيّر ساعة الجهاز. الرد القادم من الشبكة غير موثوق:
/// يُقبل فقط إن كان بالحجم والوضع والطبقة الصحيحة، ويُرفض أي فرق غير معقول.
/// </summary>
public sealed class SntpClient : ISntpClient
{
    public const string DefaultServer = "time.windows.com";
    public const int PacketSize = 48;
    private static readonly DateTime NtpEpoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan MaxPlausibleOffset = TimeSpan.FromDays(3650);

    private readonly string _server;
    private readonly TimeSpan _timeout;

    public SntpClient(string server = DefaultServer, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        _server = server;
        _timeout = timeout ?? TimeSpan.FromSeconds(2);
    }

    public async Task<TimeSpan?> TryGetOffsetAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(_server, AddressFamily.InterNetwork, cts.Token).ConfigureAwait(false);
            if (addresses.Length == 0)
            {
                return null;
            }

            // مقبس موصول: لا يُقبل ردّ إلا من عنوان الخادم نفسه. وقيمة عشوائية في حقل الإرسال
            // يجب أن يعيدها الخادم في حقل Originate (RFC 4330) فلا يُقبل ردّ مزوّر أعمى. لا بيانات تعريفية.
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(new IPEndPoint(addresses[0], 123));
            var nonce = RandomNumberGenerator.GetBytes(8);
            var request = BuildRequest(nonce);
            var t0 = DateTime.UtcNow;
            await udp.SendAsync(request, cts.Token).ConfigureAwait(false);
            var reply = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
            var t3 = DateTime.UtcNow;
            return reply.Buffer.Length >= PacketSize && reply.Buffer.AsSpan(24, 8).SequenceEqual(nonce)
                ? ComputeOffset(reply.Buffer, t0, t3)
                : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null; // انتهت المهلة.
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <summary>LI=0، VN=4، Mode=3 (عميل).</summary>
    public static byte[] BuildRequest() => BuildRequest(new byte[8]);

    /// <summary>الطلب مع قيمة عشوائية في حقل Transmit (ليست وقتاً حقيقياً، فلا تكشف ساعة الجهاز).</summary>
    public static byte[] BuildRequest(ReadOnlySpan<byte> nonce)
    {
        var packet = new byte[PacketSize];
        packet[0] = 0x23;
        nonce[..8].CopyTo(packet.AsSpan(40, 8));
        return packet;
    }

    /// <summary>offset = ((t1 - t0) + (t2 - t3)) / 2. null إن كان الرد غير صالح.</summary>
    public static TimeSpan? ComputeOffset(ReadOnlySpan<byte> reply, DateTime t0Utc, DateTime t3Utc)
    {
        if (reply.Length < PacketSize)
        {
            return null;
        }

        var leap = reply[0] >> 6;
        var mode = reply[0] & 0x07;
        var version = (reply[0] >> 3) & 0x07;
        var stratum = reply[1];
        // LI=3: الخادم نفسه غير متزامن.
        if (leap == 3 || mode is not (4 or 5) || version is < 3 or > 4 || stratum is 0 or > 15)
        {
            return null;
        }

        var t1 = ReadTimestamp(reply.Slice(32, 8));
        var t2 = ReadTimestamp(reply.Slice(40, 8));
        if (t1 is null || t2 is null)
        {
            return null;
        }

        var offset = ((t1.Value - t0Utc) + (t2.Value - t3Utc)) / 2;
        return offset.Duration() > MaxPlausibleOffset ? null : offset;
    }

    private static DateTime? ReadTimestamp(ReadOnlySpan<byte> bytes)
    {
        var seconds = BinaryPrimitives.ReadUInt32BigEndian(bytes[..4]);
        var fraction = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(4, 4));
        if (seconds == 0 && fraction == 0)
        {
            return null;
        }

        // RFC 4330 §3: البت الأعلى = 0 يعني الحقبة 1 (بعد 7 شباط 2036) فتُضاف 2^32 ثانية.
        var totalSeconds = (seconds & 0x80000000u) == 0 ? seconds + 4294967296L : seconds;
        var ticks = totalSeconds * TimeSpan.TicksPerSecond + (long)(fraction * (double)TimeSpan.TicksPerSecond / 4294967296.0);
        return NtpEpoch.AddTicks(ticks);
    }
}
