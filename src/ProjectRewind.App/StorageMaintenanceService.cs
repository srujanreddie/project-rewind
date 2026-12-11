using System.Text;
using SkiaSharp;
using ZstdSharp;

namespace ProjectRewind.App;

internal sealed class StorageMaintenanceService : IDisposable
{
    private readonly SqliteRecallStore _store;
    private readonly string _dataFolder;
    private readonly Func<AppSettings> _getSettings;
    private readonly System.Threading.Timer _hourlyTimer;
    private int _running;
    private bool _disposed;

    public StorageMaintenanceService(
        SqliteRecallStore store,
        string dataFolder,
        Func<AppSettings> getSettings)
    {
        _store = store;
        _dataFolder = dataFolder;
        _getSettings = getSettings;

        _hourlyTimer = new System.Threading.Timer(
            _ => _ = RunMaintenanceAsync(),
            null,
            dueTime: TimeSpan.FromMinutes(2),
            period: TimeSpan.FromHours(1));
    }

    public event EventHandler<StorageMaintenanceReport>? MaintenanceCompleted;

    internal Task<StorageMaintenanceReport> RunMaintenanceAsync()
    {
        if (_disposed || Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            long bytes = ComputeDirectorySizeBytes(_dataFolder);
            return Task.FromResult(new StorageMaintenanceReport(0, 0, 0, 0, bytes, bytes));
        }

        return Task.Run(() =>
        {
            try
            {
                AppSettings s = _getSettings();
                long capBytes = (long)Math.Clamp(s.MaxStorageCapMb, 500, 51_200) * 1024L * 1024L;
                StorageMaintenanceReport report = _store.PruneExpiredAndOverCap(
                    s.RetentionDays,
                    capBytes,
                    s.PrunePinnedMoments,
                    _dataFolder);
                MaintenanceCompleted?.Invoke(this, report);
                return report;
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        });
    }

    internal static long ComputeDirectorySizeBytes(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return 0;
        }

        long total = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // Skip locked/transient files cleanly.
                }
            }
        }
        catch
        {
            // Ignore directory enumeration races cleanly.
        }

        return total;
    }

    internal static byte[] CompressTextZstd(string text, int level = 3)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        using var compressor = new Compressor(level);
        return compressor.Wrap(utf8).ToArray();
    }

    internal static string DecompressTextZstd(byte[] compressed)
    {
        using var decompressor = new Decompressor();
        byte[] raw = decompressor.Unwrap(compressed).ToArray();
        return Encoding.UTF8.GetString(raw);
    }

    internal static double ComputeLuminanceSsim(SKBitmap a, SKBitmap b)
    {
        const int gw = 64;
        const int gh = 36;

        using SKBitmap aSmall = a.Resize(new SKImageInfo(gw, gh), new SKSamplingOptions(SKFilterMode.Linear));
        using SKBitmap bSmall = b.Resize(new SKImageInfo(gw, gh), new SKSamplingOptions(SKFilterMode.Linear));

        int n = gw * gh;
        double[] lumA = new double[n];
        double[] lumB = new double[n];
        double sumA = 0;
        double sumB = 0;

        int idx = 0;
        for (int y = 0; y < gh; y++)
        {
            for (int x = 0; x < gw; x++)
            {
                SKColor pa = aSmall.GetPixel(x, y);
                SKColor pb = bSmall.GetPixel(x, y);
                double ya = 0.299 * pa.Red + 0.587 * pa.Green + 0.114 * pa.Blue;
                double yb = 0.299 * pb.Red + 0.587 * pb.Green + 0.114 * pb.Blue;
                lumA[idx] = ya;
                lumB[idx] = yb;
                sumA += ya;
                sumB += yb;
                idx++;
            }
        }

        double meanA = sumA / n;
        double meanB = sumB / n;
        double varA = 0;
        double varB = 0;
        double covAB = 0;

        for (int i = 0; i < n; i++)
        {
            double da = lumA[i] - meanA;
            double db = lumB[i] - meanB;
            varA += da * da;
            varB += db * db;
            covAB += da * db;
        }

        varA /= n - 1;
        varB /= n - 1;
        covAB /= n - 1;

        const double c1 = 6.5025;
        const double c2 = 58.5225;

        double numerator = (2 * meanA * meanB + c1) * (2 * covAB + c2);
        double denominator = (meanA * meanA + meanB * meanB + c1) * (varA + varB + c2);
        return denominator <= 0 ? 1.0 : Math.Clamp(numerator / denominator, 0.0, 1.0);
    }

    internal static async Task<bool> SaveWebpThumbnailIfDistinctAsync(
        SKBitmap frame,
        string outputPath,
        SKBitmap? previousFrame,
        int quality = 70,
        int maxWidth = 1280)
    {
        if (previousFrame is not null && ComputeLuminanceSsim(previousFrame, frame) > 0.97)
        {
            return false;
        }

        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        SKBitmap? resized = null;
        try
        {
            SKBitmap source = frame;
            if (frame.Width > maxWidth)
            {
                int targetHeight = Math.Max(1, (int)Math.Round(frame.Height * ((double)maxWidth / frame.Width)));
                resized = frame.Resize(new SKImageInfo(maxWidth, targetHeight), new SKSamplingOptions(SKFilterMode.Linear));
                source = resized;
            }

            using SKImage img = SKImage.FromBitmap(source);
            using SKData encoded = img.Encode(SKEncodedImageFormat.Webp, Math.Clamp(quality, 65, 75));
            if (encoded is null)
            {
                return false;
            }

            await using FileStream fs = new(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
            byte[] data = encoded.ToArray();
            await fs.WriteAsync(data).ConfigureAwait(false);
            return true;
        }
        finally
        {
            resized?.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hourlyTimer.Dispose();
    }
}
