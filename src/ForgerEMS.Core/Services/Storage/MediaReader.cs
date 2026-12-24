using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace VentoyToolkitSetup.Wpf.Services.Storage;

/// <summary>
/// Reads a file back from the storage device rather than from the operating system's
/// file cache. Without this, a read that follows a write is answered from memory, which
/// hides bad or counterfeit media and inflates read speeds.
///
/// Windows opens the file unbuffered (FILE_FLAG_NO_BUFFERING). Linux drops the file's
/// clean pages with posix_fadvise; the writer must have flushed to disk first. If neither
/// works, reading still succeeds and <see cref="BypassesCache"/> is false so callers can
/// say so.
/// </summary>
public sealed class MediaReader : IAsyncDisposable
{
    // A multiple of both common sector sizes (512 and 4096).
    private const int Alignment = 4096;
    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    private const int PosixFadviseDontNeed = 4;

    private readonly FileStream _stream;
    private readonly Memory<byte> _aligned;
    private readonly bool _unbuffered;

    private MediaReader(FileStream stream, int blockSize, bool unbuffered, bool bypassesCache)
    {
        _stream = stream;
        _unbuffered = unbuffered;
        BypassesCache = bypassesCache;

        var size = RoundUp(blockSize);
        var storage = GC.AllocateArray<byte>(size + Alignment, pinned: true);
        var address = Marshal.UnsafeAddrOfPinnedArrayElement(storage, 0).ToInt64();
        var offset = (int)((Alignment - (address % Alignment)) % Alignment);
        _aligned = storage.AsMemory(offset, size);
    }

    public bool BypassesCache { get; }

    public long Length => _stream.Length;

    public static MediaReader Open(string path, int blockSize)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return new MediaReader(Create(path, FileOptions.Asynchronous | NoBuffering), blockSize,
                    unbuffered: true, bypassesCache: true);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
                // Some file systems and redirected drives refuse unbuffered access.
                return new MediaReader(Create(path, FileOptions.Asynchronous), blockSize,
                    unbuffered: false, bypassesCache: false);
            }
        }

        var stream = Create(path, FileOptions.Asynchronous);
        return new MediaReader(stream, blockSize, unbuffered: false, bypassesCache: TryDropCache(stream.SafeFileHandle));
    }

    /// <summary>Moves to a block boundary (a multiple of 4096).</summary>
    public void Seek(long offset) => _stream.Position = offset;

    /// <summary>Reads up to <paramref name="count"/> bytes; fewer only at end of file.</summary>
    public async Task<int> ReadAsync(byte[] destination, int count, CancellationToken cancellationToken)
    {
        // Unbuffered reads must ask for whole sectors; the end of the file returns short.
        var request = _unbuffered ? RoundUp(count) : count;
        var total = 0;
        while (total < count)
        {
            var read = await _stream.ReadAsync(_aligned.Slice(total, request - total), cancellationToken)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
            if (_unbuffered && total % Alignment != 0)
            {
                break;
            }
        }

        total = Math.Min(total, count);
        _aligned.Span[..total].CopyTo(destination);
        return total;
    }

    public ValueTask DisposeAsync() => _stream.DisposeAsync();

    private static FileStream Create(string path, FileOptions options) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, options);

    private static int RoundUp(int value) => checked((value + Alignment - 1) / Alignment * Alignment);

    private static bool TryDropCache(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            return PosixFadvise(handle, 0, 0, PosixFadviseDontNeed) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("libc", EntryPoint = "posix_fadvise")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PosixFadvise(SafeFileHandle file, long offset, long length, int advice);
}
