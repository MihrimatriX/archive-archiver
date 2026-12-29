using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ArchiveArchiver;

/// Moves files the way a person would trust with a 50 GB remux: a rename when source and target share a drive,
/// otherwise a copy that reports progress, can be cancelled, is checked, and only then removes the source.
/// No WPF in here: it runs on the thread pool and the self-test can drive it directly.
public static class FileMover
{
    private const int Buffer = 1 << 20;   // 1 MB: big sequential reads, still a fine-grained progress bar
    public const string PartSuffix = ".arsivci-part";

    /// Self-test only: its temp folders share one drive, so force the copy path it needs to check.
    internal static bool AlwaysCopy;

    /// Same volume: an instant rename. Different volumes: copy to "target.arsivci-part", flush, compare length
    /// (and SHA-256 when verifyHash), rename the part to the target, then delete the source.
    /// Any failure or cancellation deletes the copy and leaves the source in place. Never overwrites the target.
    /// progress gets the bytes of this file written so far.
    public static async Task Move(string source, string target, bool verifyHash = false,
                                  IProgress<long>? progress = null, CancellationToken ct = default)
    {
        if (File.Exists(target)) throw new IOException("Hedefte aynı isimde dosya var");
        ct.ThrowIfCancellationRequested();

        if (!AlwaysCopy && SameVolume(source, target))
        {
            await Task.Run(() => File.Move(source, target), ct);
            progress?.Report(new FileInfo(target).Length);
            return;
        }

        if (!Holds(target, new FileInfo(source).Length)) throw new IOException("Hedef sürücü FAT32: 4 GB ve üstü dosyaları almıyor (exFAT ya da NTFS olmalı)");
        var part = target + PartSuffix;
        TryDelete(part);   // left by a crash or power cut mid-copy: never complete, and CreateNew would trip over it
        try
        {
            var hash = await Copy(source, part, verifyHash, progress, ct);
            var expected = new FileInfo(source).Length;
            var actual = new FileInfo(part).Length;
            if (actual != expected)
                throw new IOException($"kopya eksik: {actual:N0} / {expected:N0} bayt");
            if (hash is not null)
            {
                var copied = await Hash(part, ct);
                if (!hash.AsSpan().SequenceEqual(copied)) throw new IOException("kopya kaynağıyla aynı değil (SHA-256 tutmadı)");
            }

            File.SetCreationTimeUtc(part, File.GetCreationTimeUtc(source));
            File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(source));
            File.Move(part, target);   // no overwrite: a file that appeared meanwhile stops us here
        }
        catch
        {
            TryDelete(part);
            throw;
        }
        try
        {
            var attributes = File.GetAttributes(source);   // files copied off a disc are read-only, and Delete refuses those
            if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(source, attributes & ~FileAttributes.ReadOnly);
            File.Delete(source);   // only now: the target is complete and checked
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The source won't go (open in a player, no permission). Take the copy back rather than leave two files and
            // no log line, but only while the source is certainly still there.
            if (File.Exists(source)) TryDelete(target);
            throw;
        }
    }

    /// Whether a rename can do the move. Windows reports drive letters and UNC shares as roots.
    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// Free bytes where path is or will be, on a drive letter or a network share; null when Windows can't tell.
    public static long? FreeSpace(string path)
    {
        var dir = Path.GetFullPath(path);
        while (dir is not null && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
        return dir is not null && GetDiskFreeSpaceEx(dir.TrimEnd('\\') + '\\', out var available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : null;
    }

    /// Whether the drive path is on can hold a file this big: FAT32, on many a USB stick, ends one byte short of 4 GB.
    /// Yes when Windows can't tell, as for a network share.
    public static bool Holds(string path, long size)
    {
        if (size <= uint.MaxValue) return true;
        try { return Holds(size, new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).DriveFormat); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
    }

    internal static bool Holds(long size, string format) => size <= uint.MaxValue || !format.StartsWith("FAT", StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);

    /// Streams source into dest; returns the source's SHA-256 when asked (computed from the same reads, no extra pass).
    private static async Task<byte[]?> Copy(string source, string dest, bool hash, IProgress<long>? progress, CancellationToken ct)
    {
        using var sha = hash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        await using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, Buffer,
                                               FileOptions.Asynchronous | FileOptions.SequentialScan))
        await using (var to = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, Buffer, FileOptions.Asynchronous))
        {
            to.SetLength(from.Length);   // reserve the space up front: a full disk fails now, not at 97 %
            var buf = new byte[Buffer];
            long done = 0, reported = 0;
            int n;
            while ((n = await from.ReadAsync(buf, ct)) > 0)
            {
                await to.WriteAsync(buf.AsMemory(0, n), ct);
                sha?.AppendData(buf, 0, n);
                done += n;
                // every 16 MB: smooth enough for a bar, few enough posts to the UI thread at SSD speeds
                if (done - reported >= 16 << 20) progress?.Report(reported = done);
            }
            progress?.Report(done);
            to.SetLength(done);   // the source shrank while we read it: the length check below catches that
            to.Flush(true);       // on the disk, not in the cache, before the source goes
        }
        return sha?.GetHashAndReset();
    }

    private static async Task<byte[]> Hash(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Buffer,
                                            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await SHA256.HashDataAsync(fs, ct);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// Bytes moved across a whole Apply: feeds the progress bar, the speed and the time left in the status bar.
public sealed class TransferMeter(long total)
{
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private long finished;   // bytes of files already done
    private long current;    // bytes of the file in progress

    public long Total => total;
    public long Done => finished + current;

    public void Progress(long bytesOfCurrentFile) => current = bytesOfCurrentFile;

    public void FileDone(long size)
    {
        finished += size;
        current = 0;
    }

    /// "12,4 / 48,0 GB · 85 MB/sn · ~7 dk kaldı"; speed and time only once there is enough to go on.
    public string Text()
    {
        var s = $"{Organizer.FormatSize(Done)} / {Organizer.FormatSize(total)}";
        var secs = clock.Elapsed.TotalSeconds;
        if (secs < 2 || Done == 0) return s;
        var rate = Done / secs;
        var left = TimeSpan.FromSeconds((total - Done) / rate);
        return s + $" · {rate / (1 << 20):0} MB/sn" + (left.TotalSeconds < 5 ? "" : left.TotalMinutes >= 1 ? $" · ~{Math.Ceiling(left.TotalMinutes):0} dk kaldı" : $" · ~{left.Seconds} sn kaldı");
    }
}
