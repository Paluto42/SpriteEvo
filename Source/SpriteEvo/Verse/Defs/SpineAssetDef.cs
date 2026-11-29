using SpriteEvo.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using Verse;

namespace SpriteEvo
{
    public class AnimationMixSetting
    {
        public string fromAnimation;
        public string toAnimation;
        public float duration;
    }

    public class SpineAssetDef : Def
    {
        public SpineRuntimeVersion runtimeVersion = SpineRuntimeVersion.Spine42;

        public string assetFolder;
        public string atlasFile;
        public string skeletonFile;
        public bool? binarySkeleton;    // 留空时按 skeletonFile 后缀自动推断（.skel/.skel.bytes 为 true，.json/.json.txt 为 false）。

        public bool straightAlphaInput; // 默认 false 按预乘 Alpha（PMA）读取，直通 Alpha 图集设 true。
        public float scale = 0.01f;
        public float defaultMix;
        public List<AnimationMixSetting> mixes = [];

        [Unsaved] SkeletonAssetSource cachedSource;

        public bool ResolveBinarySkeleton()
        {
            if (binarySkeleton.HasValue) return binarySkeleton.Value;

            return TryInferBinarySkeleton(skeletonFile, out bool inferred) && inferred;
        }

        public SkeletonAssetSource ToSource()
        {
            if (cachedSource != null) return cachedSource;

            List<AnimationMix> convertedMixes = null;
            if (mixes != null && mixes.Count > 0)
            {
                convertedMixes = new List<AnimationMix>(mixes.Count);
                for (int index = 0; index < mixes.Count; index++)
                {
                    AnimationMixSetting mix = mixes[index];
                    if (mix != null)
                    {
                        convertedMixes.Add(new AnimationMix(mix.fromAnimation, mix.toAnimation, mix.duration));
                    }
                }
            }

            string rootDir = ResolveAssetRootDir();
            SkeletonAssetSource source = new(
                defName,
                runtimeVersion,
                rootDir,
                assetFolder,
                atlasFile,
                skeletonFile,
                ResolveBinarySkeleton(),
                straightAlphaInput,
                scale,
                defaultMix,
                convertedMixes);
            // 未绑定 modContentPack 时不写入缓存，避免构造中途读取导致永久锁定 null 根目录。
            if (modContentPack != null)
            {
                cachedSource = source;
            }
            return source;
        }

        // 按 RimWorld LoadFolders 降序执行与后端一致的两段路径解析（先 assetFolder，再在其内定位骨架与图集），未命中时回退 Mod 根目录。
        string ResolveAssetRootDir()
        {
            if (modContentPack == null) return null;

            List<string> loadFolders = modContentPack.foldersToLoadDescendingOrder;
            if (loadFolders != null && loadFolders.Count > 0 &&
                !string.IsNullOrWhiteSpace(assetFolder) &&
                !string.IsNullOrWhiteSpace(skeletonFile))
            {
                bool checkAtlas = !string.IsNullOrWhiteSpace(atlasFile);
                string skeletonOnlyMatch = null;
                for (int index = 0; index < loadFolders.Count; index++)
                {
                    string folder = loadFolders[index];
                    if (string.IsNullOrWhiteSpace(folder)) continue;
                    if (!AssetPathResolver.TryResolve(folder, assetFolder, out string resolvedAssetDir, out _)) continue;
                    if (!AssetPathResolver.TryResolve(resolvedAssetDir, skeletonFile, out string resolvedSkeleton, out _) ||
                        !File.Exists(resolvedSkeleton))
                    {
                        continue;
                    }

                    if (!checkAtlas ||
                        (AssetPathResolver.TryResolve(resolvedAssetDir, atlasFile, out string resolvedAtlas, out _) && File.Exists(resolvedAtlas)))
                    {
                        return folder;
                    }

                    skeletonOnlyMatch ??= folder;
                }

                if (skeletonOnlyMatch != null) return skeletonOnlyMatch;
            }

            return modContentPack.RootDir;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
            {
                yield return error;
            }

            if (!Enum.IsDefined(typeof(SpineRuntimeVersion), runtimeVersion) && !EvoRuntime.HasRuntimeAdapter(runtimeVersion))
            {
                yield return $"{defName}: unsupported runtimeVersion '{runtimeVersion}'.";
            }

            if (string.IsNullOrEmpty(assetFolder))
            {
                yield return $"{defName}: assetFolder cannot be null or empty.";
            }

            if (string.IsNullOrEmpty(atlasFile))
            {
                yield return $"{defName}: atlasFile cannot be null or empty.";
            }

            if (string.IsNullOrEmpty(skeletonFile))
            {
                yield return $"{defName}: skeletonFile cannot be null or empty.";
            }
            else if (!binarySkeleton.HasValue && !TryInferBinarySkeleton(skeletonFile, out _))
            {
                yield return $"{defName}: cannot infer binarySkeleton from '{skeletonFile}'; specify <binarySkeleton>true</binarySkeleton> or <binarySkeleton>false</binarySkeleton> explicitly.";
            }

            string configRoot = ResolveAssetRootDir();
            if (!string.IsNullOrEmpty(configRoot) && !string.IsNullOrEmpty(assetFolder))
            {
                if (!AssetPathResolver.TryResolve(configRoot, assetFolder, out string resolvedAssetDir, out string folderError))
                {
                    yield return $"{defName}: invalid assetFolder '{assetFolder}': {folderError}";
                }
                else
                {
                    if (!string.IsNullOrEmpty(skeletonFile) &&
                        !AssetPathResolver.TryResolve(resolvedAssetDir, skeletonFile, out _, out string skelError))
                    {
                        yield return $"{defName}: skeletonFile '{skeletonFile}' must stay inside assetFolder '{assetFolder}': {skelError}";
                    }
                    if (!string.IsNullOrEmpty(atlasFile) &&
                        !AssetPathResolver.TryResolve(resolvedAssetDir, atlasFile, out _, out string atlasError))
                    {
                        yield return $"{defName}: atlasFile '{atlasFile}' must stay inside assetFolder '{assetFolder}': {atlasError}";
                    }
                }
            }

            if (!float.IsFinite(scale) || scale <= 0f)
            {
                yield return $"{defName}: scale must be greater than zero.";
            }

            if (!float.IsFinite(defaultMix) || defaultMix < 0f)
            {
                yield return $"{defName}: defaultMix cannot be negative.";
            }

            if (mixes != null)
            {
                for (int index = 0; index < mixes.Count; index++)
                {
                    AnimationMixSetting mix = mixes[index];
                    if (mix == null)
                    {
                        yield return $"{defName}: mixes[{index}] cannot be null.";
                        continue;
                    }
                    if (string.IsNullOrEmpty(mix.fromAnimation) || string.IsNullOrEmpty(mix.toAnimation))
                    {
                        yield return $"{defName}: mixes[{index}] requires both fromAnimation and toAnimation.";
                    }
                    if (!float.IsFinite(mix.duration) || mix.duration < 0f)
                    {
                        yield return $"{defName}: mixes[{index}].duration must be finite and non-negative.";
                    }
                }
            }
        }

        static bool TryInferBinarySkeleton(string fileName, out bool isBinary)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                isBinary = false;
                return false;
            }

            if (fileName.EndsWith(".skel", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".skel.bytes", StringComparison.OrdinalIgnoreCase))
            {
                isBinary = true;
                return true;
            }

            if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".json.txt", StringComparison.OrdinalIgnoreCase))
            {
                isBinary = false;
                return true;
            }

            isBinary = false;
            return false;
        }
    }
}
