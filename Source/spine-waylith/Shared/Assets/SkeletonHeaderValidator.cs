using SpriteEvo.Assets;
using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Json;

#if SPINE42
namespace Spine42.Waylith.Assets;
#else
namespace Spine38.Waylith.Assets;
#endif

internal static class SkeletonHeaderValidator
{
    const int BinaryHeaderPrefetchBytes = 256;
    const int JsonInitialPrefetchBytes = 16384;
    const int MaxJsonTokenBufferBytes = 4 * 1024 * 1024;
    const long MaxJsonScanBytes = 128L * 1024L * 1024L;
    static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

#if SPINE42
    const int ExpectedMajor = 4;
    const int ExpectedMinor = 2;
    const SpineRuntimeVersion ExpectedRuntimeVersion = SpineRuntimeVersion.Spine42;
#else
    const int ExpectedMajor = 3;
    const int ExpectedMinor = 8;
    const SpineRuntimeVersion ExpectedRuntimeVersion = SpineRuntimeVersion.Spine38;
#endif

    internal static void ValidateBinary(SkeletonRuntimeAsset.BoundedSkeletonStream stream, string path)
    {
        Version version;
        try
        {
            stream.EnsureBuffered(BinaryHeaderPrefetchBytes);
            version = ReadBinaryVersion(stream.BufferedSpan);
        }
        catch (Exception error) when (error is EndOfStreamException or FormatException or InvalidDataException)
        {
            throw new InvalidDataException($"Corrupted Spine skeleton header: {path}.", error);
        }

        ValidateVersion(version, path);
    }

    // 单次打开骨架流并复用首块缓冲校验 JSON 头；仅对乱序且超出首块的 GZip JSON 才回放至内存流，其余路径零额外拷贝。
    internal static Stream ValidateJson(SkeletonRuntimeAsset.BoundedSkeletonStream stream, string path)
    {
        MemoryStream spooledGzip = null;
        JsonHeaderScanner scanner = new();
        Version version;
        try
        {
            stream.EnsureBuffered(JsonInitialPrefetchBytes);
            ReadOnlySpan<byte> initial = stream.BufferedSpan;
            int consumed = scanner.Feed(initial, stream.IsEof);

            if (!scanner.IsDone && !stream.IsEof)
            {
                if (stream.IsGzip)
                {
                    spooledGzip = ScanGzipJsonToBuffer(stream, path, ref scanner, initial, consumed);
                }
                else
                {
                    ScanPlainJsonAndReset(stream, path, ref scanner, initial, consumed);
                }
            }

            version = scanner.FinalizeVersion(path);
        }
        catch (Exception error) when (error is EndOfStreamException or FormatException or JsonException or InvalidDataException)
        {
            spooledGzip?.Dispose();
            throw new InvalidDataException($"Corrupted Spine skeleton header: {path}.", error);
        }
        catch
        {
            spooledGzip?.Dispose();
            throw;
        }

        try
        {
            ValidateVersion(version, path);
            if (spooledGzip != null)
            {
                DrainRemainingGzip(stream, spooledGzip);
                stream.VerifyCompleted();
                spooledGzip.Position = 0;
            }
            return spooledGzip;
        }
        catch
        {
            spooledGzip?.Dispose();
            throw;
        }
    }

    static void ValidateVersion(Version version, string path)
    {
        if (version == null)
        {
            throw new InvalidDataException($"Unrecognized Spine export version: {path}.");
        }

        if (version.Major != ExpectedMajor || version.Minor != ExpectedMinor)
        {
            throw new InvalidDataException($"Spine version mismatch for '{path}': file is {version}, expected {ExpectedRuntimeVersion}.");
        }
    }

    static void ScanPlainJsonAndReset(
        SkeletonRuntimeAsset.BoundedSkeletonStream stream,
        string path,
        ref JsonHeaderScanner scanner,
        ReadOnlySpan<byte> initial,
        int consumed)
    {
        int tailLength = initial.Length - consumed;
        long totalScanned = initial.Length;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(JsonInitialPrefetchBytes, tailLength));
        try
        {
            if (tailLength > 0)
            {
                initial.Slice(consumed).CopyTo(buffer);
            }
            int buffered = tailLength;
            stream.DiscardBuffered();

            while (!scanner.IsDone)
            {
                EnsureTokenBufferCapacity(ref buffer, buffered, path);
                int read = stream.Read(buffer, buffered, buffer.Length - buffered);
                bool isFinalBlock = read == 0;
                if (read > 0)
                {
                    totalScanned += read;
                    if (totalScanned > MaxJsonScanBytes)
                    {
                        throw new InvalidDataException($"Spine JSON header scan exceeds limit ({MaxJsonScanBytes} bytes): {path}.");
                    }
                    buffered += read;
                }

                int stepConsumed = scanner.Feed(buffer.AsSpan(0, buffered), isFinalBlock);
                int remaining = buffered - stepConsumed;
                if (remaining > 0 && stepConsumed > 0)
                {
                    Buffer.BlockCopy(buffer, stepConsumed, buffer, 0, remaining);
                }
                buffered = remaining;

                if (isFinalBlock) break;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        stream.ResetPlainToStart();
    }

    static MemoryStream ScanGzipJsonToBuffer(
        SkeletonRuntimeAsset.BoundedSkeletonStream stream,
        string path,
        ref JsonHeaderScanner scanner,
        ReadOnlySpan<byte> initial,
        int consumed)
    {
        MemoryStream spooled = new(Math.Max(initial.Length * 2, 32768));
        int tailLength = initial.Length - consumed;
        long totalScanned = initial.Length;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(JsonInitialPrefetchBytes, tailLength));
        try
        {
            spooled.Write(initial);
            if (tailLength > 0)
            {
                initial.Slice(consumed).CopyTo(buffer);
            }
            int buffered = tailLength;
            stream.DiscardBuffered();

            while (!scanner.IsDone)
            {
                EnsureTokenBufferCapacity(ref buffer, buffered, path);
                int read = stream.Read(buffer, buffered, buffer.Length - buffered);
                bool isFinalBlock = read == 0;
                if (read > 0)
                {
                    spooled.Write(buffer, buffered, read);
                    totalScanned += read;
                    if (totalScanned > MaxJsonScanBytes)
                    {
                        throw new InvalidDataException($"Spine JSON header scan exceeds limit ({MaxJsonScanBytes} bytes): {path}.");
                    }
                    buffered += read;
                }

                int stepConsumed = scanner.Feed(buffer.AsSpan(0, buffered), isFinalBlock);
                int remaining = buffered - stepConsumed;
                if (remaining > 0 && stepConsumed > 0)
                {
                    Buffer.BlockCopy(buffer, stepConsumed, buffer, 0, remaining);
                }
                buffered = remaining;

                if (isFinalBlock) break;
            }

            return spooled;
        }
        catch
        {
            spooled.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    static void DrainRemainingGzip(SkeletonRuntimeAsset.BoundedSkeletonStream stream, MemoryStream destination)
    {
        if (stream.IsEof) return;

        byte[] buffer = ArrayPool<byte>.Shared.Rent(JsonInitialPrefetchBytes);
        try
        {
            while (true)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                destination.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    static void EnsureTokenBufferCapacity(ref byte[] buffer, int buffered, string path)
    {
        if (buffered < buffer.Length) return;

        if (buffer.Length >= MaxJsonTokenBufferBytes)
        {
            throw new InvalidDataException($"Spine JSON header token exceeds limit ({MaxJsonTokenBufferBytes} bytes): {path}.");
        }

        int nextSize = Math.Min(MaxJsonTokenBufferBytes, buffer.Length * 2);
        byte[] grown = ArrayPool<byte>.Shared.Rent(nextSize);
        Buffer.BlockCopy(buffer, 0, grown, 0, buffered);
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = grown;
    }

    static Version ReadBinaryVersion(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            throw new EndOfStreamException("Empty binary skeleton stream.");
        }

        // 4.x 的散列固定占八字节，3.x 的散列是带长度前缀的字符串。
        if (data.Length > sizeof(long))
        {
            Version modern = ReadVersionAt(data.Slice(sizeof(long)));
            if (modern != null && modern.Major >= 4) return modern;
        }

        int offset = 0;
        int hashLength = Read7BitEncodedInt(data, ref offset);
        if (hashLength < 0) return null;

        int skip = Math.Max(0, hashLength - 1);
        if (skip > data.Length - offset) return null;

        return ReadVersionAt(data.Slice(offset + skip));
    }

    static int Read7BitEncodedInt(ReadOnlySpan<byte> data, ref int offset)
    {
        uint result = 0;
        int shift = 0;
        while (shift < 28)
        {
            if (offset >= data.Length) throw new EndOfStreamException();
            byte value = data[offset++];
            result |= (uint)(value & 0x7Fu) << shift;
            if ((value & 0x80u) == 0u) return (int)result;
            shift += 7;
        }

        if (offset >= data.Length) throw new EndOfStreamException();
        byte finalByte = data[offset++];
        if (finalByte > 0x0Fu) throw new FormatException("Invalid 7-bit encoded integer.");
        result |= (uint)finalByte << 28;
        return (int)result;
    }

    static Version ReadVersionAt(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return null;

        // 两代导出器的版本串均很短，长度（含结尾占位）只占一个字节。
        int count = data[0] - 1;
        if (count < 3 || count > 32 || data.Length - 1 < count)
        {
            return null;
        }

        return ParseVersion(Encoding.UTF8.GetString(data.Slice(1, count)));
    }

    static Version ParseVersion(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        int suffix = text.IndexOf('-');
        ReadOnlySpan<char> number = suffix < 0 ? text.AsSpan() : text.AsSpan(0, suffix);
        return Version.TryParse(number, out Version version) ? version : null;
    }

    struct JsonHeaderScanner
    {
        JsonReaderState state;
        string spineVersion;
        bool checkedBom;
        bool startedRoot;
        bool foundBonesProperty;
        bool hasBones;
        bool inSkeletonObject;
        bool waitingSpineString;
        bool waitingBonesArray;
        bool waitingFirstBone;
        bool isDone;
        int depth;

        public JsonHeaderScanner()
        {
            state = new JsonReaderState(new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false
            });
        }

        public bool IsDone => isDone;

        public int Feed(ReadOnlySpan<byte> data, bool isFinalBlock)
        {
            if (isDone) return 0;

            int startOffset = 0;
            if (!checkedBom)
            {
                if (data.Length < Utf8Bom.Length && !isFinalBlock) return 0;

                checkedBom = true;
                if (data.StartsWith(Utf8Bom))
                {
                    startOffset = Utf8Bom.Length;
                }
            }

            ReadOnlySpan<byte> slice = data.Slice(startOffset);
            Utf8JsonReader reader = new(slice, isFinalBlock, state);
            while (reader.Read())
            {
                JsonTokenType token = reader.TokenType;
                if (!startedRoot)
                {
                    if (token != JsonTokenType.StartObject)
                    {
                        isDone = true;
                        break;
                    }

                    startedRoot = true;
                    depth = 1;
                    continue;
                }

                if (waitingSpineString)
                {
                    waitingSpineString = false;
                    if (token == JsonTokenType.String)
                    {
                        spineVersion = reader.GetString();
                    }
                    else if (token is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    {
                        depth++;
                    }

                    if (spineVersion != null && foundBonesProperty)
                    {
                        isDone = true;
                        break;
                    }
                    continue;
                }

                if (waitingBonesArray)
                {
                    waitingBonesArray = false;
                    if (token == JsonTokenType.StartArray)
                    {
                        depth++;
                        waitingFirstBone = true;
                    }
                    else
                    {
                        if (token == JsonTokenType.StartObject) depth++;
                        foundBonesProperty = true;
                        hasBones = false;
                        if (spineVersion != null)
                        {
                            isDone = true;
                            break;
                        }
                    }
                    continue;
                }

                if (waitingFirstBone)
                {
                    waitingFirstBone = false;
                    foundBonesProperty = true;
                    hasBones = token != JsonTokenType.EndArray;
                    if (token == JsonTokenType.EndArray)
                    {
                        depth--;
                    }
                    else if (token is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    {
                        depth++;
                    }

                    if (spineVersion != null)
                    {
                        isDone = true;
                        break;
                    }
                    continue;
                }

                if (depth == 1)
                {
                    if (token == JsonTokenType.EndObject)
                    {
                        isDone = true;
                        break;
                    }

                    if (token == JsonTokenType.PropertyName)
                    {
                        if (spineVersion == null && reader.ValueTextEquals("skeleton"u8))
                        {
                            inSkeletonObject = true;
                        }
                        else if (!foundBonesProperty && reader.ValueTextEquals("bones"u8))
                        {
                            waitingBonesArray = true;
                        }
                        continue;
                    }

                    if (token == JsonTokenType.StartObject)
                    {
                        depth++;
                        continue;
                    }

                    inSkeletonObject = false;
                    if (token == JsonTokenType.StartArray)
                    {
                        depth++;
                    }
                    continue;
                }

                if (depth == 2 && inSkeletonObject)
                {
                    if (token == JsonTokenType.EndObject)
                    {
                        inSkeletonObject = false;
                        depth--;
                        continue;
                    }
                    if (token == JsonTokenType.PropertyName && spineVersion == null && reader.ValueTextEquals("spine"u8))
                    {
                        waitingSpineString = true;
                        continue;
                    }
                }

                if (token is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    depth++;
                }
                else if (token is JsonTokenType.EndObject or JsonTokenType.EndArray)
                {
                    depth--;
                    if (depth == 1)
                    {
                        inSkeletonObject = false;
                    }
                }
            }

            state = reader.CurrentState;
            return startOffset + (int)reader.BytesConsumed;
        }

        public Version FinalizeVersion(string path)
        {
            if (string.IsNullOrEmpty(spineVersion)) return null;
            if (!hasBones)
            {
                throw new InvalidDataException($"Spine JSON skeleton contains no bones: {path}.");
            }
            return ParseVersion(spineVersion);
        }
    }
}
