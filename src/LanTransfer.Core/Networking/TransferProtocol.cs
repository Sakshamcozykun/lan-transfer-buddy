using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LanTransfer.Networking
{
    /// <summary>Small allocation-free socket helpers shared by both ends of the data channel.</summary>
    internal static class TransferIo
    {
        /// <summary>Fills <paramref name="buffer"/>; returns false if the peer closed first.</summary>
        public static async Task<bool> ReadExactOrEofAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int n = await stream.ReadAsync(buffer.Slice(offset), ct).ConfigureAwait(false);
                if (n <= 0) return false;
                offset += n;
            }
            return true;
        }

        /// <summary>Fills <paramref name="buffer"/>; throws <see cref="EndOfStreamException"/> if the peer closed first.</summary>
        public static async Task ReadExactAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
        {
            if (!await ReadExactOrEofAsync(stream, buffer, ct).ConfigureAwait(false))
                throw new EndOfStreamException("The sender closed the connection before the file was fully received.");
        }

        public static ValueTask WriteInt32Async(NetworkStream stream, int value, CancellationToken ct)
        {
            byte[] bytes = BitConverter.GetBytes(value); // little-endian on every supported platform
            return stream.WriteAsync(bytes, ct);
        }
    }

    /// <summary>
    /// Constants and small pure helpers for the v2 transfer data plane.
    ///
    /// Data channel (one TCP listener owned by the sender, many connections owned by the receiver):
    ///   receiver -> sender : "LTB2" (4 bytes) + role (1 byte: 0 = coordinator, 1 = worker)
    ///   coordinator only   : int32 manifestCount + manifestCount * (int32 blockIndex + 32-byte SHA-256)
    ///   sender  -> receiver: 1 byte ack for the manifest (0 = accepted/resumed, 1 = rejected, start fresh)
    ///   then, on every connection, repeated:
    ///   receiver -> sender : int32 blockIndex
    ///   sender  -> receiver: the exact bytes of that block (BlockLength), no framing needed
    ///
    /// The receiver pulls blocks in ascending order and pipelines several requests per
    /// connection (see <see cref="ReceiveOptions.PipelineDepth"/>), so the sender always has
    /// the next request buffered. Connection count, pipeline depth and socket buffers are
    /// chosen by the receiver, so tuning them needs no protocol change.
    /// </summary>
    public static class TransferProtocol
    {
        public const int Version = 2;
        public const int BlockSize = 1024 * 1024;              // 1 MiB blocks
        public const int DefaultInitialStreams = 4;
        public const int DefaultMaxStreams = 8;
        public const int DefaultPipelineDepth = 2;             // block requests in flight per connection

        public const int RampIntervalMs = 250;
        public const double RampGainThreshold = 1.05;          // add streams only while throughput grows >= 5%
        public const int RampStepStreams = 2;

        // Turbo preset: receiver-side tuning only (the sender already serves any number of
        // connections and requests). Kept as named constants so the benchmark and the
        // settings dialog share one source of truth.
        //
        // Explicit SO_RCVBUF sizes were benchmarked and dropped: on Windows they can
        // disable receive-window autotuning and did not beat the OS default on loopback,
        // so Turbo keeps SocketBufferBytes at 0 (OS-managed).
        public const int TurboInitialStreams = 8;
        public const int TurboMaxStreams = 16;
        public const int TurboPipelineDepth = 4;
        public const int TurboRampIntervalMs = 150;
        public const double TurboRampGainThreshold = 1.10;
        public const int TurboRampStepStreams = 4;
        public const int MaxStreamsCap = 64;                   // hard sanity cap for any preset

        public const byte RoleCoordinator = 0;
        public const byte RoleWorker = 1;
        public const byte AckResumeAccepted = 0;
        public const byte AckResumeRejected = 1;

        public const int BlockHashBytes = 32;
        public const int MaxResumeManifestEntries = 4 * 1024 * 1024; // sanity cap (~144 MB of meta)

        /// <summary>ASCII "LTB2" handshake magic.</summary>
        public static ReadOnlySpan<byte> Magic => "LTB2"u8;

        /// <summary>Number of blocks for a file (always at least one, even for 0-byte files).</summary>
        public static int BlockCount(long fileSize)
        {
            if (fileSize <= 0) return 1;
            return checked((int)((fileSize + BlockSize - 1) / BlockSize));
        }

        public static long BlockOffset(int blockIndex) => (long)blockIndex * BlockSize;

        /// <summary>Byte length of one block: <see cref="BlockSize"/> except the final block.</summary>
        public static int BlockLength(long fileSize, int blockIndex, int blockCount)
        {
            if (blockIndex < 0 || blockIndex >= blockCount) return 0;
            if (fileSize <= 0) return 0;
            if (blockIndex < blockCount - 1) return BlockSize;
            long remaining = fileSize - (long)blockIndex * BlockSize;
            return (int)Math.Clamp(remaining, 0, BlockSize);
        }

        /// <summary>Lower-case hex SHA-256 of a block's bytes.</summary>
        public static string HashBlock(ReadOnlySpan<byte> data) =>
            Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

        /// <summary>
        /// Root digest over the ordered per-block SHA-256 hashes:
        /// SHA-256(hash_0 || hash_1 || ... || hash_n). Both sides compute it independently.
        /// </summary>
        public static string MerkleRoot(IReadOnlyList<string> blockHashes)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> raw = stackalloc byte[BlockHashBytes];
            for (int i = 0; i < blockHashes.Count; i++)
            {
                string? hex = blockHashes[i];
                if (hex == null) throw new InvalidOperationException($"Block {i} has no hash yet.");
                byte[] bytes = Convert.FromHexString(hex);
                if (bytes.Length != BlockHashBytes) throw new InvalidOperationException($"Block {i} has an invalid hash.");
                hash.AppendData(bytes);
            }
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        /// <summary>
        /// Cheap content fingerprint used for resume: SHA-256 of (size, mtime, first 1 MB, last 1 MB).
        /// If the sender's file changes in size, timestamp or either end, the id changes and resumes restart.
        /// </summary>
        public static string ComputeFileId(string path)
        {
            var info = new FileInfo(path);
            long size = info.Length;
            long mtime = info.LastWriteTimeUtc.Ticks;

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> meta = stackalloc byte[16];
            BinaryPrimitives.WriteInt64LittleEndian(meta, size);
            BinaryPrimitives.WriteInt64LittleEndian(meta.Slice(8), mtime);
            hash.AppendData(meta);

            if (size > 0)
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                    FileOptions.SequentialScan);
                byte[] buffer = new byte[1024 * 1024];
                int head = (int)Math.Min(buffer.Length, size);
                ReadFully(fs, buffer.AsSpan(0, head));
                hash.AppendData(buffer, 0, head);

                if (size > buffer.Length)
                {
                    fs.Seek(size - buffer.Length, SeekOrigin.Begin);
                    ReadFully(fs, buffer.AsSpan(0, buffer.Length));
                    hash.AppendData(buffer, 0, buffer.Length);
                }
            }

            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        private static void ReadFully(Stream stream, Span<byte> buffer)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int n = stream.Read(buffer.Slice(offset));
                if (n <= 0) throw new EndOfStreamException("The file was shorter than expected.");
                offset += n;
            }
        }
    }

    /// <summary>Fixed-size, bounded pool for full block buffers (keeps large-array GC churn to zero).</summary>
    internal sealed class BlockBufferPool
    {
        private readonly ConcurrentBag<byte[]> _bag = new();
        private readonly int _maxRetained;
        private int _retained;

        public BlockBufferPool(int maxRetained) => _maxRetained = maxRetained;

        public byte[] Rent()
        {
            if (_bag.TryTake(out byte[]? buffer))
            {
                Interlocked.Decrement(ref _retained);
                return buffer;
            }
            return GC.AllocateUninitializedArray<byte>(TransferProtocol.BlockSize);
        }

        public void Return(byte[] buffer)
        {
            if (buffer.Length != TransferProtocol.BlockSize) return;
            if (Interlocked.Increment(ref _retained) <= _maxRetained)
            {
                _bag.Add(buffer);
            }
            else
            {
                Interlocked.Decrement(ref _retained);
            }
        }
    }

    internal static class TransferBuffers
    {
        public const int MaxRetainedBlocks = 64; // at most 64 MiB held for reuse (Turbo holds ~2 per stream)
        public static readonly BlockBufferPool Shared = new(MaxRetainedBlocks);
    }
}
