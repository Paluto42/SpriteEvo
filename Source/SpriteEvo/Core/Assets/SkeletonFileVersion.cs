using System;
using System.Buffers;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace SpriteEvo.Assets
{
    internal static class SkeletonFileVersion
    {
        const int JsonReadBufferSize = 16384;
        static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

        public static void Validate(string path, bool binary, SpineRuntimeVersion expected)
        {
            // 非内置版本由外部注册的 ISpineRuntimeAdapter 自行校验文件头与格式。
            if (expected is not (SpineRuntimeVersion.Spine38 or SpineRuntimeVersion.Spine42))
            {
                return;
            }

            using FileStream fileStream = File.OpenRead(path);
            bool isGzip = IsGzipStream(fileStream);
            Version version;
            try
            {
                if (binary)
                {
                    if (isGzip)
                    {
                        using GZipStream gzip = new(fileStream, CompressionMode.Decompress, leaveOpen: true);
                        using MemoryStream headerStream = ReadHeaderPrefix(gzip, 256);
                        version = ReadBinaryVersion(headerStream);
                    }
                    else
                    {
                        version = ReadBinaryVersion(fileStream);
                    }
                }
                else
                {
                    if (isGzip)
                    {
                        using GZipStream gzip = new(fileStream, CompressionMode.Decompress, leaveOpen: true);
                        version = ReadJsonVersion(gzip, path);
                    }
                    else
                    {
                        version = ReadJsonVersion(fileStream, path);
                    }
                }
            }
            catch (Exception error) when (error is EndOfStreamException or FormatException or JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"Corrupted Spine skeleton header: {path}.", error);
            }

            if (version == null)
            {
                throw new InvalidDataException($"Unrecognized Spine export version: {path}.");
            }

            if ((version.Major, version.Minor, expected) is not
                ((3, 8, SpineRuntimeVersion.Spine38) or (4, 2, SpineRuntimeVersion.Spine42)))
            {
                throw new InvalidDataException($"Spine version mismatch for '{path}': file is {version}, expected {expected}.");
            }
        }

        static bool IsGzipStream(FileStream stream)
        {
            if (stream.Length < 2) return false;
            int b0 = stream.ReadByte();
            int b1 = stream.ReadByte();
            stream.Position = 0;
            return b0 == 0x1F && b1 == 0x8B;
        }

        static MemoryStream ReadHeaderPrefix(Stream source, int maxBytes)
        {
            byte[] buffer = new byte[maxBytes];
            int total = 0;
            while (total < maxBytes)
            {
                int read = source.Read(buffer, total, maxBytes - total);
                if (read == 0) break;
                total += read;
            }
            return new MemoryStream(buffer, 0, total, writable: false);
        }

        static Version ReadJsonVersion(Stream stream, string path)
        {
            // 流式扫描顶层 skeleton.spine 与 bones 首元素，命中后立即停止读盘，避免为大 JSON 骨架构建整棵 DOM。
            byte[] buffer = ArrayPool<byte>.Shared.Rent(JsonReadBufferSize);
            try
            {
                int buffered = 0;
                bool isFinalBlock = false;
                bool checkedBom = false;
                JsonReaderState state = new(new JsonReaderOptions
                {
                    CommentHandling = JsonCommentHandling.Disallow,
                    AllowTrailingCommas = false
                });

                string spineVersion = null;
                bool foundBonesProperty = false;
                bool hasBones = false;
                bool startedRoot = false;
                int depth = 0;
                bool inSkeletonObject = false;
                bool waitingSpineString = false;
                bool waitingBonesArray = false;
                bool waitingFirstBone = false;

                while (true)
                {
                    if (!isFinalBlock)
                    {
                        if (buffered == buffer.Length)
                        {
                            byte[] grown = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                            Buffer.BlockCopy(buffer, 0, grown, 0, buffered);
                            ArrayPool<byte>.Shared.Return(buffer);
                            buffer = grown;
                        }

                        int read = stream.Read(buffer, buffered, buffer.Length - buffered);
                        if (read == 0)
                        {
                            isFinalBlock = true;
                        }
                        else
                        {
                            buffered += read;
                        }
                    }

                    int startOffset = 0;
                    if (!checkedBom)
                    {
                        if (buffered < Utf8Bom.Length && !isFinalBlock) continue;

                        checkedBom = true;
                        if (buffer.AsSpan(0, buffered).StartsWith(Utf8Bom))
                        {
                            startOffset = Utf8Bom.Length;
                        }
                    }

                    ReadOnlySpan<byte> slice = buffer.AsSpan(startOffset, buffered - startOffset);
                    Utf8JsonReader reader = new(slice, isFinalBlock, state);
                    while (reader.Read())
                    {
                        JsonTokenType token = reader.TokenType;
                        if (!startedRoot)
                        {
                            if (token != JsonTokenType.StartObject) return null;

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

                            if (spineVersion != null && foundBonesProperty) goto Done;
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
                                if (spineVersion != null) goto Done;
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

                            if (spineVersion != null) goto Done;
                            continue;
                        }

                        if (depth == 1)
                        {
                            if (token == JsonTokenType.EndObject) goto Done;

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

                    int consumed = startOffset + (int)reader.BytesConsumed;
                    int remaining = buffered - consumed;
                    if (remaining > 0)
                    {
                        Buffer.BlockCopy(buffer, consumed, buffer, 0, remaining);
                    }
                    buffered = remaining;
                    state = reader.CurrentState;

                    if (isFinalBlock) break;
                }

            Done:
                if (string.IsNullOrEmpty(spineVersion)) return null;
                if (!hasBones)
                {
                    throw new InvalidDataException($"Spine JSON skeleton contains no bones: {path}.");
                }
                return ParseVersion(spineVersion);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        static Version ReadBinaryVersion(Stream stream)
        {
            using BinaryReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
            // 4.x 的散列固定占八字节，3.x 的散列是带长度前缀的字符串。
            if (stream.Length > sizeof(long))
            {
                stream.Position = sizeof(long);
                Version modern = ReadVersionAt(reader);
                if (modern != null && modern.Major >= 4) return modern;
            }

            stream.Position = 0;
            int hashLength = reader.Read7BitEncodedInt();
            if (hashLength < 0 || hashLength > stream.Length - stream.Position + 1) return null;

            stream.Position += Math.Max(0, hashLength - 1);
            return ReadVersionAt(reader);
        }

        static Version ReadVersionAt(BinaryReader reader)
        {
            // 两代导出器的版本串均很短，长度（含结尾占位）只占一个字节。
            int count = reader.BaseStream.ReadByte() - 1;
            if (count < 3 || count > 32 || reader.BaseStream.Length - reader.BaseStream.Position < count)
            {
                return null;
            }

            Span<byte> bytes = stackalloc byte[count];
            reader.BaseStream.ReadExactly(bytes);
            return ParseVersion(Encoding.UTF8.GetString(bytes));
        }

        static Version ParseVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            int suffix = text.IndexOf('-');
            ReadOnlySpan<char> number = suffix < 0 ? text.AsSpan() : text.AsSpan(0, suffix);
            return Version.TryParse(number, out Version version) ? version : null;
        }
    }
}
