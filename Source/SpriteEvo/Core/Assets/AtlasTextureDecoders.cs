using SpriteEvo.Api;
using System;
using System.IO;
using System.Threading;

namespace SpriteEvo.Assets
{
    // 多个工作线程可并发调用，不得访问 Unity 对象；解码失败时抛出格式异常。
    // 每次返回独立、紧密排列的 RGBA32 数组并保留原始通道值，加载器会按页原地预乘。
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public delegate byte[] AtlasTextureDecoder(ReadOnlySpan<byte> encoded, out int width, out int height);

    internal static class AtlasTextureDecoders
    {
        static readonly Lock gate = new();
        static (string Extension, AtlasTextureDecoder Decoder)[] decoders = [];

        internal static bool TryRegister(string extension, AtlasTextureDecoder decoder)
        {
            if (decoder == null || extension == null) return false;

            extension = extension.Trim();
            if (extension.Length < 2 || extension[0] != '.') return false;
            for (int index = 1; index < extension.Length; index++)
            {
                if (!char.IsAsciiLetterOrDigit(extension[index])) return false;
            }

            lock (gate)
            {
                if (FindDecoder(decoders, extension) != null) return false;

                decoders = [.. decoders, (extension, decoder)];
                return true;
            }
        }

        internal static string ResolvePagePath(string atlasFolder, string path, out AtlasTextureDecoder decoder)
        {
            string originalPath = AssetPathResolver.ResolveOrThrow(atlasFolder, path);
            (string Extension, AtlasTextureDecoder Decoder)[] registered;
            lock (gate)
            {
                registered = decoders;
            }

            decoder = null;
            if (registered.Length == 0) return originalPath;

            if (File.Exists(originalPath))
            {
                string extension = Path.GetExtension(originalPath);
                decoder = FindDecoder(registered, extension);
                return originalPath;
            }

            string normalizedRelative = path.Replace('\\', '/');
            string fileName = Path.GetFileName(normalizedRelative);
            if (string.IsNullOrEmpty(fileName) || fileName == "." || fileName == "..")
            {
                throw new FileNotFoundException($"Atlas texture page not found: {originalPath}.", originalPath);
            }

            foreach ((string Extension, AtlasTextureDecoder Decoder) entry in registered)
            {
                string candidate = Path.ChangeExtension(normalizedRelative, entry.Extension);
                if (!AssetPathResolver.TryResolve(atlasFolder, candidate, out string resolved, out string error))
                {
                    throw new InvalidDataException(error);
                }

                if (!File.Exists(resolved))
                {
                    resolved = FindExtensionCaseMatch(resolved);
                    if (resolved == null) continue;
                }

                decoder = entry.Decoder;
                return resolved;
            }

            throw new FileNotFoundException($"Atlas texture page not found: {originalPath}.", originalPath);
        }

        static AtlasTextureDecoder FindDecoder((string Extension, AtlasTextureDecoder Decoder)[] registered, string extension)
        {
            foreach ((string Extension, AtlasTextureDecoder Decoder) entry in registered)
            {
                if (entry.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase)) return entry.Decoder;
            }
            return null;
        }

        static string FindExtensionCaseMatch(string resolvedPath)
        {
            string directory = Path.GetDirectoryName(resolvedPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;

            string targetName = Path.GetFileName(resolvedPath);
            string matchedFile = null;
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (!Path.GetFileName(file.AsSpan()).Equals(targetName, StringComparison.OrdinalIgnoreCase)) continue;
                if (matchedFile != null)
                {
                    throw new InvalidDataException($"Ambiguous atlas texture page: '{matchedFile}' and '{file}'.");
                }

                matchedFile = file;
            }

            return matchedFile;
        }
    }
}
