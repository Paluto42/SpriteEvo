using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;

namespace SpriteEvo.Assets
{
    public enum SpineRuntimeVersion : byte
    {
        Spine38 = 0,
        // 保留 1、2 号位给 4.0 / 4.1 运行时。
        Spine42 = 3
    }

    public readonly record struct AnimationMix(string FromAnimation, string ToAnimation, float Duration);

    public class SkeletonAssetSource : IEquatable<SkeletonAssetSource>
    {
        readonly AnimationMix[] frozenMixes;
        readonly ReadOnlyCollection<AnimationMix> readOnlyMixes;
        readonly int cachedHashCode;

        // 仅用于日志标识，不参与资源池去重键比较。
        public string Id { get; }

        public SpineRuntimeVersion RuntimeVersion { get; }

        public string RootDir { get; }

        public string AssetFolder { get; }

        public string AtlasFile { get; }

        public string SkeletonFile { get; }

        public bool BinarySkeleton { get; }

        public bool StraightAlphaInput { get; }

        public float Scale { get; }

        public float DefaultMix { get; }

        internal SkeletonAimBindings AimBindings { get; init; }

        public IReadOnlyList<AnimationMix> Mixes => readOnlyMixes;

        public SkeletonAssetSource(
            string id,
            SpineRuntimeVersion runtimeVersion,
            string rootDir,
            string assetFolder,
            string atlasFile,
            string skeletonFile,
            bool binarySkeleton,
            bool straightAlphaInput,
            float scale,
            float defaultMix,
            IReadOnlyList<AnimationMix> mixes)
        {
            Id = id;
            RuntimeVersion = runtimeVersion;
            RootDir = rootDir;
            AssetFolder = NormalizeRelativePath(rootDir, assetFolder, isDirectory: true);
            AssetPathResolver.TryResolve(rootDir, AssetFolder, out string folder, out _);
            AtlasFile = NormalizeRelativePath(folder, atlasFile, isDirectory: false);
            SkeletonFile = NormalizeRelativePath(folder, skeletonFile, isDirectory: false);
            BinarySkeleton = binarySkeleton;
            StraightAlphaInput = straightAlphaInput;
            Scale = scale;
            DefaultMix = defaultMix;
            frozenMixes = mixes != null && mixes.Count > 0 ? [.. mixes] : [];
            readOnlyMixes = Array.AsReadOnly(frozenMixes);
            cachedHashCode = ComputeHashCode();
        }

        public bool Equals(SkeletonAssetSource other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || cachedHashCode != other.cachedHashCode) return false;

            if (RuntimeVersion != other.RuntimeVersion ||
                BinarySkeleton != other.BinarySkeleton ||
                StraightAlphaInput != other.StraightAlphaInput ||
                Scale != other.Scale ||
                DefaultMix != other.DefaultMix ||
                RootDir != other.RootDir ||
                AssetFolder != other.AssetFolder ||
                AtlasFile != other.AtlasFile ||
                SkeletonFile != other.SkeletonFile)
            {
                return false;
            }

            return frozenMixes.AsSpan().SequenceEqual(other.frozenMixes);
        }

        public override bool Equals(object obj)
        {
            return obj is SkeletonAssetSource other && Equals(other);
        }

        public override int GetHashCode()
        {
            return cachedHashCode;
        }

        static string NormalizeRelativePath(string rootDir, string relativePath, bool isDirectory)
        {
            if (!AssetPathResolver.TryResolve(rootDir, relativePath, out string resolved, out _)) return relativePath;
            if (isDirectory) resolved = Path.TrimEndingDirectorySeparator(resolved);
            return Path.GetRelativePath(rootDir, resolved).Replace('\\', '/');
        }

        int ComputeHashCode()
        {
            HashCode hash = new();
            hash.Add(RuntimeVersion);
            hash.Add(RootDir);
            hash.Add(AssetFolder);
            hash.Add(AtlasFile);
            hash.Add(SkeletonFile);
            hash.Add(BinarySkeleton);
            hash.Add(StraightAlphaInput);
            hash.Add(Scale);
            hash.Add(DefaultMix);
            hash.Add(frozenMixes.Length);
            for (int index = 0; index < frozenMixes.Length; index++)
            {
                hash.Add(frozenMixes[index]);
            }
            return hash.ToHashCode();
        }
    }

    // 拒绝绝对路径与目录穿越，限制在 rootDir 内。
    public static class AssetPathResolver
    {
        public static bool TryResolve(string rootDir, string relativePath, out string resolvedPath, out string error)
        {
            resolvedPath = null;
            error = null;
            if (!string.IsNullOrEmpty(relativePath)) relativePath = relativePath.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(rootDir) || string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            {
                error = $"Invalid Spine asset path: '{rootDir}' / '{relativePath}'.";
                return false;
            }

            try
            {
                string fullRoot = Path.GetFullPath(rootDir);
                string candidate = Path.GetFullPath(relativePath, fullRoot);
                string relative = Path.GetRelativePath(fullRoot, candidate);
                if (relative == ".." || Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    error = $"Asset path escapes root directory: {relativePath}.";
                    return false;
                }

                resolvedPath = candidate;
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
            {
                error = exception.Message;
                return false;
            }
        }

        public static string ResolveOrThrow(string rootDir, string relativePath)
        {
            if (!TryResolve(rootDir, relativePath, out string resolved, out string error))
            {
                throw new InvalidDataException(error);
            }

            return resolved;
        }
    }
}
