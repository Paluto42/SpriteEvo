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
    const int MaxJsonReplayBytes = 2 * 1024 * 1024;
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

    // 头扫描仅支持 UTF-8（可带 BOM）；返回 true 表示前缀超限，调用方需从头重开。
    internal static bool ValidateJson(SkeletonRuntimeAsset.BoundedSkeletonStream stream, string path)
    {
        MemoryStream prefix = null;
        JsonHeaderScanner scanner = new();
        try
        {
            Version version;
            bool reopen = false;
            try
            {
                stream.EnsureBuffered(JsonInitialPrefetchBytes);
                ReadOnlySpan<byte> initial = stream.BufferedSpan;
                int consumed = scanner.Feed(initial, stream.IsEof);
                if (!scanner.IsDone && !stream.IsEof)
                {
                    if (stream.IsGzip)
                    {
                        prefix = new MemoryStream(JsonInitialPrefetchBytes * 2);
                        prefix.Write(initial);
                    }
                    ScanRemainingHeader(stream, path, ref scanner, initial.Slice(consumed), ref prefix);
                    if (stream.IsGzip)
                    {
                        reopen = prefix == null;
                    }
                    else
                    {
                        stream.ResetPlainToStart();
                    }
                }

                version = scanner.FinalizeVersion(path);
            }
            catch (Exception error) when (error is EndOfStreamException or FormatException or JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"Corrupted Spine skeleton header: {path}.", error);
            }

            ValidateVersion(version, path);
            if (prefix != null)
            {
                stream.ReplayPrefix(prefix);
                prefix = null;
            }
            return reopen;
        }
        finally
        {
            prefix?.Dispose();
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

    static void ScanRemainingHeader(
        SkeletonRuntimeAsset.BoundedSkeletonStream stream,
        string path,
        ref JsonHeaderScanner scanner,
        ReadOnlySpan<byte> tail,
        ref MemoryStream prefix)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(JsonInitialPrefetchBytes, tail.Length));
        try
        {
            tail.CopyTo(buffer);
            int buffered = tail.Length;
            stream.DiscardBuffered();

            while (!scanner.IsDone)
            {
                EnsureTokenBufferCapacity(ref buffer, buffered, path);
                int read = stream.Read(buffer, buffered, buffer.Length - buffered);
                if (prefix != null)
                {
                    if (prefix.Length + read > MaxJsonReplayBytes)
                    {
                        prefix.Dispose();
                        prefix = null;
                    }
                    else
                    {
                        if (prefix.Length + read > prefix.Capacity)
                        {
                            prefix.Capacity = Math.Min(MaxJsonReplayBytes, prefix.Capacity * 2);
                        }
                        prefix.Write(buffer, buffered, read);
                    }
                }
                buffered += read;
                int consumed = scanner.Feed(buffer.AsSpan(0, buffered), read == 0);
                int remaining = buffered - consumed;
                if (remaining > 0 && consumed > 0)
                {
                    Buffer.BlockCopy(buffer, consumed, buffer, 0, remaining);
                }
                buffered = remaining;

                if (read == 0) break;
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
