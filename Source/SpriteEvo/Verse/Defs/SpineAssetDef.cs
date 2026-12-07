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

    public partial class SpineAssetDef : Def
    {
        public SpineRuntimeVersion runtimeVersion = SpineRuntimeVersion.Spine42;

        public string assetFolder;
        public string filePrefix;       // 可选：一目录多套资产时按剥离已知复合后缀后的完整文件主名精确匹配骨架与图集；留空时自动发现目录内唯一资产。
        public string atlasFile;        // 可选：留空时按 filePrefix、skeletonFile 完整主名或目录内唯一图集自动解析。
        public string skeletonFile;     // 可选：留空时按 filePrefix、atlasFile 完整主名或目录内唯一骨架自动解析。
        public bool? binarySkeleton;    // 留空时按解析后的 skeletonFile 后缀自动推断（.skel/.skel.bytes 为 true，.json/.json.txt 为 false）。

        public bool straightAlphaInput; // 默认 false 按预乘 Alpha（PMA）读取，直通 Alpha 图集设 true。
        public float scale = 0.01f;
        public float defaultMix;
        public List<AnimationMixSetting> mixes = [];

        [Unsaved] SkeletonAssetSource cachedSource;

        readonly struct FileCandidate
        {
            internal readonly string FileName;
            internal readonly string Stem;

            internal FileCandidate(string fileName, string stem)
            {
                FileName = fileName;
                Stem = stem;
            }
        }

        public bool ResolveBinarySkeleton()
        {
            if (binarySkeleton.HasValue) return binarySkeleton.Value;
            if (cachedSource != null) return cachedSource.BinarySkeleton;

            string effectiveSkeleton = skeletonFile;
            if (string.IsNullOrWhiteSpace(effectiveSkeleton))
            {
                ResolveAssetLocation(out _, out effectiveSkeleton, out _, out _);
            }

            return TryInferBinarySkeleton(effectiveSkeleton, out bool inferred) && inferred;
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

            ResolveAssetLocation(out string rootDir, out string resolvedSkeleton, out string resolvedAtlas, out _);
            bool resolvedBinary = binarySkeleton ?? (TryInferBinarySkeleton(resolvedSkeleton, out bool inferred) && inferred);
            SkeletonAssetSource source = new(
                defName,
                runtimeVersion,
                rootDir,
                assetFolder,
                resolvedAtlas,
                resolvedSkeleton,
                resolvedBinary,
                straightAlphaInput,
                scale,
                defaultMix,
                convertedMixes) { AimBindings = FreezeAimBindings() };
            // 未绑定 modContentPack 时不写入缓存，避免构造中途读取导致永久锁定 null 根目录。
            if (modContentPack != null)
            {
                cachedSource = source;
            }
            return source;
        }

        // 按 RimWorld LoadFolders 降序定位资产根目录，并在 skeletonFile / atlasFile 留空时自动扫描或按前缀匹配。
        void ResolveAssetLocation(out string rootDir, out string resolvedSkeletonFile, out string resolvedAtlasFile, out string resolveError)
        {
            resolvedSkeletonFile = skeletonFile;
            resolvedAtlasFile = atlasFile;
            resolveError = null;

            if (modContentPack == null)
            {
                rootDir = null;
                return;
            }

            rootDir = modContentPack.RootDir;
            if (string.IsNullOrWhiteSpace(assetFolder)) return;

            string trimmedPrefix = string.IsNullOrWhiteSpace(filePrefix) ? null : filePrefix.Trim();
            if (trimmedPrefix != null && (trimmedPrefix.Contains('/') || trimmedPrefix.Contains('\\') || trimmedPrefix.Contains("..")))
            {
                resolveError = $"{defName}: filePrefix '{filePrefix}' cannot contain path separators or '..'.";
                return;
            }

            List<string> loadFolders = modContentPack.foldersToLoadDescendingOrder;
            bool hasLoadFolders = loadFolders != null && loadFolders.Count > 0;
            int folderCount = hasLoadFolders ? loadFolders.Count : 1;

            bool hasExplicitSkeleton = !string.IsNullOrWhiteSpace(skeletonFile);
            bool hasExplicitAtlas = !string.IsNullOrWhiteSpace(atlasFile);
            if (hasExplicitSkeleton && hasExplicitAtlas)
            {
                string skeletonOnlyMatch = null;
                string skeletonOnlyFile = null;
                string firstPathError = null;
                bool foundAtlasAny = false;
                for (int index = 0; index < folderCount; index++)
                {
                    string folder = hasLoadFolders ? loadFolders[index] : modContentPack.RootDir;
                    if (string.IsNullOrWhiteSpace(folder)) continue;
                    if (!AssetPathResolver.TryResolve(folder, assetFolder, out string resolvedAssetDir, out _)) continue;

                    bool hasSkeleton = TryResolveExplicitSkeletonFile(resolvedAssetDir, skeletonFile, out string matchedSkeletonRel, out _, out string skelPathError);
                    if (!hasSkeleton && skelPathError != null && firstPathError == null)
                    {
                        firstPathError = $"{defName}: skeletonFile '{skeletonFile}' must stay inside assetFolder '{assetFolder}': {skelPathError}";
                    }

                    bool hasAtlas = false;
                    if (AssetPathResolver.TryResolve(resolvedAssetDir, atlasFile, out string resolvedAtlas, out string atlasPathError))
                    {
                        hasAtlas = File.Exists(resolvedAtlas);
                        if (hasAtlas) foundAtlasAny = true;
                    }
                    else if (firstPathError == null)
                    {
                        firstPathError = $"{defName}: atlasFile '{atlasFile}' must stay inside assetFolder '{assetFolder}': {atlasPathError}";
                    }

                    if (hasSkeleton && hasAtlas)
                    {
                        rootDir = folder;
                        resolvedSkeletonFile = matchedSkeletonRel;
                        return;
                    }

                    if (hasSkeleton && skeletonOnlyMatch == null)
                    {
                        skeletonOnlyMatch = folder;
                        skeletonOnlyFile = matchedSkeletonRel;
                    }
                }

                if (skeletonOnlyMatch != null)
                {
                    rootDir = skeletonOnlyMatch;
                    resolvedSkeletonFile = skeletonOnlyFile;
                    resolveError = firstPathError ?? $"{defName}: atlasFile '{atlasFile}' not found in '{assetFolder}' (matched skeleton '{skeletonOnlyFile}').";
                }
                else if (firstPathError != null)
                {
                    resolveError = firstPathError;
                }
                else if (foundAtlasAny)
                {
                    resolveError = $"{defName}: skeletonFile '{skeletonFile}' not found in '{assetFolder}'.";
                }
                else
                {
                    resolveError = $"{defName}: skeletonFile '{skeletonFile}' and atlasFile '{atlasFile}' not found in '{assetFolder}'.";
                }
                return;
            }

            string firstCandidateError = null;
            string firstExistingFolder = null;
            for (int index = 0; index < folderCount; index++)
            {
                string folder = hasLoadFolders ? loadFolders[index] : modContentPack.RootDir;
                if (string.IsNullOrWhiteSpace(folder)) continue;
                if (!AssetPathResolver.TryResolve(folder, assetFolder, out string resolvedAssetDir, out _)) continue;
                if (!Directory.Exists(resolvedAssetDir)) continue;

                firstExistingFolder ??= folder;
                if (TryDiscoverInDirectory(resolvedAssetDir, trimmedPrefix, hasExplicitSkeleton, hasExplicitAtlas,
                    out string foundSkeleton, out string foundAtlas, out string dirError, out bool hasAnyCandidate))
                {
                    rootDir = folder;
                    resolvedSkeletonFile = foundSkeleton;
                    resolvedAtlasFile = foundAtlas;
                    return;
                }

                if (hasAnyCandidate && firstCandidateError == null && !string.IsNullOrEmpty(dirError))
                {
                    firstCandidateError = dirError;
                }
            }

            if (firstExistingFolder != null) rootDir = firstExistingFolder;
            resolveError = firstCandidateError
                ?? $"{defName}: could not auto-discover Spine skeleton/atlas files in assetFolder '{assetFolder}'.";
        }

        bool TryDiscoverInDirectory(
            string resolvedAssetDir,
            string prefix,
            bool hasExplicitSkeleton,
            bool hasExplicitAtlas,
            out string foundSkeleton,
            out string foundAtlas,
            out string error,
            out bool hasAnyCandidate)
        {
            foundSkeleton = skeletonFile;
            foundAtlas = atlasFile;
            error = null;
            hasAnyCandidate = false;

            if (hasExplicitSkeleton)
            {
                if (!TryResolveExplicitSkeletonFile(resolvedAssetDir, skeletonFile, out string matchedSkeletonRel, out string skelFullPath, out string skelPathError))
                {
                    if (skelPathError != null)
                    {
                        error = $"{defName}: skeletonFile '{skeletonFile}' must stay inside assetFolder '{assetFolder}': {skelPathError}";
                        hasAnyCandidate = true;
                    }
                    return false;
                }

                foundSkeleton = matchedSkeletonRel;
                hasAnyCandidate = true;
                string searchDir = Path.GetDirectoryName(skelFullPath) ?? resolvedAssetDir;
                string targetStem = prefix ?? (TryStripSkeletonSuffix(Path.GetFileName(skelFullPath), out string skelStem, out _) ? skelStem : Path.GetFileNameWithoutExtension(skelFullPath));
                List<FileCandidate> atlases = CollectAtlasCandidates(searchDir);
                if (!TrySelectSingleByStemOrUnique(atlases, targetStem, prefix != null, "atlas", out FileCandidate selectedAtlas, out error))
                {
                    return false;
                }

                foundAtlas = MakeRelativePath(resolvedAssetDir, Path.Combine(searchDir, selectedAtlas.FileName));
                return true;
            }

            if (hasExplicitAtlas)
            {
                if (!AssetPathResolver.TryResolve(resolvedAssetDir, atlasFile, out string atlasFullPath, out string atlasPathError))
                {
                    error = $"{defName}: atlasFile '{atlasFile}' must stay inside assetFolder '{assetFolder}': {atlasPathError}";
                    hasAnyCandidate = true;
                    return false;
                }
                if (!File.Exists(atlasFullPath)) return false;

                hasAnyCandidate = true;
                string searchDir = Path.GetDirectoryName(atlasFullPath) ?? resolvedAssetDir;
                string targetStem = prefix ?? (TryStripAtlasSuffix(Path.GetFileName(atlasFullPath), out string atlasStem) ? atlasStem : Path.GetFileNameWithoutExtension(atlasFullPath));
                List<FileCandidate> skeletons = CollectSkeletonCandidates(searchDir);
                if (!TrySelectSingleByStemOrUnique(skeletons, targetStem, prefix != null, "skeleton", out FileCandidate selectedSkeleton, out error))
                {
                    return false;
                }

                foundSkeleton = MakeRelativePath(resolvedAssetDir, Path.Combine(searchDir, selectedSkeleton.FileName));
                return true;
            }

            List<FileCandidate> allSkeletons = CollectSkeletonCandidates(resolvedAssetDir);
            List<FileCandidate> allAtlases = CollectAtlasCandidates(resolvedAssetDir);
            if (allSkeletons.Count == 0 && allAtlases.Count == 0) return false;

            hasAnyCandidate = true;
            if (prefix != null)
            {
                if (!TrySelectSingleByStemOrUnique(allSkeletons, prefix, true, "skeleton", out FileCandidate prefixedSkeleton, out error)) return false;
                if (!TrySelectSingleByStemOrUnique(allAtlases, prefix, true, "atlas", out FileCandidate prefixedAtlas, out error)) return false;

                foundSkeleton = prefixedSkeleton.FileName;
                foundAtlas = prefixedAtlas.FileName;
                return true;
            }

            // 优先按同名前缀成对匹配，避免目录内存在无关 .json 文件时干扰识别。
            List<string> pairedStems = [];
            for (int index = 0; index < allSkeletons.Count; index++)
            {
                string stem = allSkeletons[index].Stem;
                if (ContainsIgnoreCase(pairedStems, stem)) continue;
                if (HasStemMatch(allAtlases, stem)) pairedStems.Add(stem);
            }

            if (pairedStems.Count == 1)
            {
                string stem = pairedStems[0];
                if (!TrySelectSingleByStemOrUnique(allSkeletons, stem, true, "skeleton", out FileCandidate pairedSkeleton, out error)) return false;
                if (!TrySelectSingleByStemOrUnique(allAtlases, stem, true, "atlas", out FileCandidate pairedAtlas, out error)) return false;

                foundSkeleton = pairedSkeleton.FileName;
                foundAtlas = pairedAtlas.FileName;
                return true;
            }

            if (pairedStems.Count > 1)
            {
                error = $"{defName}: multiple Spine asset pairs found in '{assetFolder}' ({string.Join(", ", pairedStems)}); specify <filePrefix> or <skeletonFile>/<atlasFile>.";
                return false;
            }

            if (allSkeletons.Count == 1 && allAtlases.Count == 1)
            {
                foundSkeleton = allSkeletons[0].FileName;
                foundAtlas = allAtlases[0].FileName;
                return true;
            }

            if (allSkeletons.Count == 0)
            {
                error = $"{defName}: no skeleton file (.skel/.skel.bytes/.json/.json.txt) found in '{assetFolder}'.";
            }
            else if (allAtlases.Count == 0)
            {
                error = $"{defName}: no atlas file (.atlas/.atlas.txt) found in '{assetFolder}'.";
            }
            else
            {
                error = $"{defName}: ambiguous Spine files in '{assetFolder}' (skeletons: {JoinFileNames(allSkeletons)}; atlases: {JoinFileNames(allAtlases)}); specify <filePrefix> or <skeletonFile>/<atlasFile>.";
            }
            return false;
        }

        bool TrySelectSingleByStemOrUnique(
            List<FileCandidate> candidates,
            string targetStem,
            bool requireStemMatch,
            string kindLabel,
            out FileCandidate selected,
            out string error)
        {
            selected = default;
            error = null;

            List<FileCandidate> stemMatches = null;
            if (!string.IsNullOrEmpty(targetStem))
            {
                for (int index = 0; index < candidates.Count; index++)
                {
                    if (!candidates[index].Stem.Equals(targetStem, StringComparison.OrdinalIgnoreCase)) continue;
                    stemMatches ??= [];
                    stemMatches.Add(candidates[index]);
                }
            }

            if (stemMatches != null)
            {
                if (stemMatches.Count == 1)
                {
                    selected = stemMatches[0];
                    return true;
                }

                error = $"{defName}: multiple {kindLabel} files match prefix '{targetStem}' in '{assetFolder}' ({JoinFileNames(stemMatches)}); specify <{kindLabel}File> explicitly.";
                return false;
            }

            if (!requireStemMatch && candidates.Count == 1)
            {
                selected = candidates[0];
                return true;
            }

            if (candidates.Count == 0)
            {
                error = $"{defName}: no {kindLabel} file found in '{assetFolder}'{(requireStemMatch ? $" for prefix '{targetStem}'" : string.Empty)}.";
            }
            else
            {
                error = requireStemMatch
                    ? $"{defName}: no {kindLabel} file matches prefix '{targetStem}' in '{assetFolder}' (found: {JoinFileNames(candidates)})."
                    : $"{defName}: multiple {kindLabel} files found in '{assetFolder}' ({JoinFileNames(candidates)}); specify <{kindLabel}File> or <filePrefix>.";
            }
            return false;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
            {
                yield return error;
            }

            foreach (string error in AimConfigErrors())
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

            ResolveAssetLocation(out string configRoot, out string resolvedSkeleton, out string resolvedAtlas, out string resolveError);
            if (!string.IsNullOrEmpty(resolveError))
            {
                yield return resolveError;
            }
            else
            {
                if (string.IsNullOrEmpty(resolvedAtlas))
                {
                    yield return $"{defName}: atlasFile could not be resolved; specify <atlasFile> or place a single .atlas/.atlas.txt in assetFolder.";
                }

                if (string.IsNullOrEmpty(resolvedSkeleton))
                {
                    yield return $"{defName}: skeletonFile could not be resolved; specify <skeletonFile> or place a single .skel/.skel.bytes/.json in assetFolder.";
                }
                else if (!binarySkeleton.HasValue && !TryInferBinarySkeleton(resolvedSkeleton, out _))
                {
                    yield return $"{defName}: cannot infer binarySkeleton from '{resolvedSkeleton}'; specify <binarySkeleton>true</binarySkeleton> or <binarySkeleton>false</binarySkeleton> explicitly.";
                }
            }

            if (!string.IsNullOrEmpty(configRoot) && !string.IsNullOrEmpty(assetFolder))
            {
                if (!AssetPathResolver.TryResolve(configRoot, assetFolder, out string resolvedAssetDir, out string folderError))
                {
                    yield return $"{defName}: invalid assetFolder '{assetFolder}': {folderError}";
                }
                else
                {
                    if (!string.IsNullOrEmpty(resolvedSkeleton) &&
                        !AssetPathResolver.TryResolve(resolvedAssetDir, resolvedSkeleton, out _, out string skelError))
                    {
                        yield return $"{defName}: skeletonFile '{resolvedSkeleton}' must stay inside assetFolder '{assetFolder}': {skelError}";
                    }
                    if (!string.IsNullOrEmpty(resolvedAtlas) &&
                        !AssetPathResolver.TryResolve(resolvedAssetDir, resolvedAtlas, out _, out string atlasError))
                    {
                        yield return $"{defName}: atlasFile '{resolvedAtlas}' must stay inside assetFolder '{assetFolder}': {atlasError}";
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

        static List<FileCandidate> CollectSkeletonCandidates(string directory)
        {
            List<FileCandidate> result = [];
            string[] files = Directory.GetFiles(directory);
            HashSet<string> uncompressed = [];
            for (int index = 0; index < files.Length; index++)
            {
                string fileName = Path.GetFileName(files[index]);
                if (!fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && TryStripSkeletonSuffix(fileName, out string stem, out _))
                {
                    uncompressed.Add(SkeletonFileKey(fileName, stem));
                }
            }
            for (int index = 0; index < files.Length; index++)
            {
                string fileName = Path.GetFileName(files[index]);
                if (TryStripSkeletonSuffix(fileName, out string stem, out _))
                {
                    if (TryStripSuffix(fileName, ".gz", out string plainName) &&
                        (uncompressed.Contains(SkeletonFileKey(plainName, stem)) || File.Exists(files[index][..^3])))
                    {
                        continue;
                    }
                    result.Add(new FileCandidate(fileName, stem));
                }
            }
            return result;
        }

        static List<FileCandidate> CollectAtlasCandidates(string directory)
        {
            List<FileCandidate> result = [];
            string[] files = Directory.GetFiles(directory);
            for (int index = 0; index < files.Length; index++)
            {
                string fileName = Path.GetFileName(files[index]);
                if (TryStripAtlasSuffix(fileName, out string stem))
                {
                    result.Add(new FileCandidate(fileName, stem));
                }
            }
            return result;
        }

        static bool TryResolveExplicitSkeletonFile(
            string resolvedAssetDir,
            string configuredSkeleton,
            out string resolvedRelative,
            out string fullPath,
            out string pathError)
        {
            resolvedRelative = configuredSkeleton;
            if (!AssetPathResolver.TryResolve(resolvedAssetDir, configuredSkeleton, out fullPath, out pathError))
            {
                return false;
            }
            if (File.Exists(fullPath)) return true;

            if (configuredSkeleton.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) return false;

            string gzFullPath = fullPath + ".gz";
            if (File.Exists(gzFullPath))
            {
                resolvedRelative = MakeRelativePath(resolvedAssetDir, gzFullPath);
                fullPath = gzFullPath;
                return true;
            }

            string directory = Path.GetDirectoryName(fullPath);
            string fileName = Path.GetFileName(fullPath);
            if (!TryStripSkeletonSuffix(fileName, out string stem, out _) || !Directory.Exists(directory)) return false;

            string targetKey = SkeletonFileKey(fileName, stem);
            string match = null;
            foreach (string candidate in Directory.EnumerateFiles(directory))
            {
                string candidateName = Path.GetFileName(candidate);
                if (!TryStripSuffix(candidateName, ".gz", out string plainName) || !TryStripSkeletonSuffix(plainName, out string candidateStem, out _))
                {
                    continue;
                }
                if (SkeletonFileKey(plainName, candidateStem) != targetKey) continue;
                if (match != null) return false;
                match = candidate;
            }
            if (match == null) return false;

            fullPath = match;
            resolvedRelative = MakeRelativePath(resolvedAssetDir, match);
            return true;
        }

        static string SkeletonFileKey(string fileName, string stem)
        {
            return stem + fileName[stem.Length..].ToLowerInvariant();
        }

        static bool TryStripSkeletonSuffix(string fileName, out string stem, out bool isBinary)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                stem = null;
                isBinary = false;
                return false;
            }

            if (TryStripSuffix(fileName, ".gz", out string uncompressed))
            {
                fileName = uncompressed;
            }

            if (TryStripSuffix(fileName, ".skel.bytes", out stem) || TryStripSuffix(fileName, ".skel", out stem))
            {
                isBinary = true;
                return true;
            }

            if (TryStripSuffix(fileName, ".json.txt", out stem) || TryStripSuffix(fileName, ".json", out stem))
            {
                isBinary = false;
                return true;
            }

            stem = null;
            isBinary = false;
            return false;
        }

        static bool TryStripAtlasSuffix(string fileName, out string stem)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                stem = null;
                return false;
            }

            return TryStripSuffix(fileName, ".atlas.txt", out stem) || TryStripSuffix(fileName, ".atlas", out stem);
        }

        static bool TryStripSuffix(string value, string suffix, out string stem)
        {
            if (value.Length > suffix.Length && value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                stem = value.Substring(0, value.Length - suffix.Length);
                return true;
            }

            stem = null;
            return false;
        }

        static bool HasStemMatch(List<FileCandidate> candidates, string stem)
        {
            for (int index = 0; index < candidates.Count; index++)
            {
                if (candidates[index].Stem.Equals(stem, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static bool ContainsIgnoreCase(List<string> list, string value)
        {
            for (int index = 0; index < list.Count; index++)
            {
                if (list[index].Equals(value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static string MakeRelativePath(string rootDir, string fullPath)
        {
            return Path.GetRelativePath(rootDir, fullPath).Replace('\\', '/');
        }

        static string JoinFileNames(List<FileCandidate> candidates)
        {
            string[] names = new string[candidates.Count];
            for (int index = 0; index < candidates.Count; index++)
            {
                names[index] = candidates[index].FileName;
            }
            return string.Join(", ", names);
        }

        static bool TryInferBinarySkeleton(string fileName, out bool isBinary)
        {
            return TryStripSkeletonSuffix(fileName, out _, out isBinary);
        }
    }
}
