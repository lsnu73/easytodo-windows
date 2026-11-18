using System.Media;

namespace easyTodo.App.Services;

/// <summary>
/// 交互音效（设计文档 §9.3）：paper 纸张摩擦 / tick 铅笔 / done 完成双音。
/// 启动时按参数离线合成 44.1kHz 单声道 WAV，SoundPlayer 播放；静音钮仅会话级。
/// </summary>
public static class SoundService
{
    private const int Rate = 44100;

    public static bool Muted { get; set; }

    private static SoundPlayer? _paper;
    private static SoundPlayer? _tick;
    private static SoundPlayer? _done;

    public static void PlayPaper() => Play(ref _paper, PaperWav.Value);
    public static void PlayTick() => Play(ref _tick, TickWav.Value);
    public static void PlayDone() => Play(ref _done, DoneWav.Value);

    private static readonly Lazy<byte[]> PaperWav = new(() =>
    {
        const double duration = 0.26;
        const double q = 0.9;
        var rnd = new Random(20261118);
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        return Wav(duration, (i, t) =>
        {
            var f = 600 * Math.Pow(2400.0 / 600.0, t / duration);
            var omega = 2 * Math.PI * f / Rate;
            var alpha = Math.Sin(omega) / (2 * q);
            var b0 = alpha;
            var b2 = -alpha;
            var a0 = 1 + alpha;
            var a1 = -2 * Math.Cos(omega);
            var a2 = 1 - alpha;
            var x0 = rnd.NextDouble() * 2 - 1;
            var y0 = (b0 * x0 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
            x2 = x1; x1 = x0; y2 = y1; y1 = y0;
            var env = 0.14 * Math.Pow(1 - t / duration, 1.5);
            return y0 * env;
        });
    });

    private static readonly Lazy<byte[]> TickWav = new(() => Wav(0.05, (i, t) =>
    {
        var env = 0.05 * Math.Pow(0.0001 / 0.05, Math.Min(t, 0.04) / 0.04);
        if (t > 0.04) env = 0;
        return (Math.Sin(2 * Math.PI * 1800 * t) >= 0 ? 1 : -1) * env;
    }));

    private static readonly Lazy<byte[]> DoneWav = new(() => Wav(0.3, (i, t) =>
    {
        static double Note(double local)
        {
            if (local < 0 || local > 0.24) return 0;
            return 0.08 * Math.Pow(0.0001 / 0.08, local / 0.24);
        }
        return Math.Sin(2 * Math.PI * 660 * t) * Note(t)
             + Math.Sin(2 * Math.PI * 880 * (t - 0.09)) * Note(t - 0.09);
    }));

    private static void Play(ref SoundPlayer? player, byte[] wav)
    {
        if (Muted) return;
        try
        {
            player ??= new SoundPlayer(new MemoryStream(wav));
            player.Play();
        }
        catch
        {
            // 无音频设备 / 绿色版受限：静默降级
        }
    }

    private static byte[] Wav(double seconds, Func<int, double, double> sample)
    {
        var count = (int)(seconds * Rate);
        using var ms = new MemoryStream(44 + count * 2);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + count * 2);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(count * 2);
        for (var i = 0; i < count; i++)
        {
            var v = Math.Clamp(sample(i, (double)i / Rate), -1, 1);
            w.Write((short)(v * short.MaxValue));
        }
        w.Flush();
        return ms.ToArray();
    }
}
