using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using UnityEngine;
using Verse;

#if SPINE42
using Spine;
using SpineEvent = Spine.Event;
using Spine42.Waylith.Runtime;
namespace Spine42.Waylith.Assets;
#else
using SpineEvent = Spine38.Event;
using Spine38.Waylith.Runtime;
namespace Spine38.Waylith.Assets;
#endif

internal class SkeletonPreparedAsset : ISkeletonPreparedAsset
{
    int state;

    internal bool TryTakeForFinalize()
    {
        return Interlocked.CompareExchange(ref state, 1, 0) == 0;
    }

    internal bool IsDisposed => Volatile.Read(ref state) == 2;

    internal string Id { get; }
    internal Atlas Atlas { get; }
    internal SkeletonData SkeletonData { get; }
    internal AnimationStateData AnimationStateData { get; }
    internal AtlasTextureLoader TextureLoader { get; }

    internal SkeletonPreparedAsset(string id, Atlas atlas, SkeletonData skeletonData, AnimationStateData animationStateData, AtlasTextureLoader textureLoader)
    {
        Id = id;
        Atlas = atlas;
        SkeletonData = skeletonData;
        AnimationStateData = animationStateData;
        TextureLoader = textureLoader;
    }

    public ISkeletonBackendAsset FinalizeOnMainThread()
    {
        return SkeletonRuntimeAsset.Finalize(this);
    }

    public void Dispose()
    {
        if (Interlocked.CompareExchange(ref state, 2, 0) != 0) return;

        Atlas?.Dispose();
        TextureLoader?.Dispose();
    }
}

internal class SkeletonRuntimeAsset : ISkeletonBackendAsset
{
    readonly AtlasTextureLoader textureLoader;
    Dictionary<SkeletonFacingRule, byte[]> cachedDirectionMasks;
    bool disposed;

    public string Id { get; }
    public Atlas Atlas { get; }
    public SkeletonData SkeletonData { get; }
    public AnimationStateData AnimationStateData { get; }

    public Rect ReferenceBounds => !disposed && SkeletonData != null
        ? new Rect(SkeletonData.X, SkeletonData.Y, SkeletonData.Width, SkeletonData.Height)
        : Rect.zero;

    SkeletonRuntimeAsset(string id, Atlas atlas, SkeletonData skeletonData, AnimationStateData stateData, AtlasTextureLoader textures)
    {
        Id = id;
        Atlas = atlas;
        SkeletonData = skeletonData;
        AnimationStateData = stateData;
        textureLoader = textures;
    }

    public static SkeletonRuntimeAsset Load(SkeletonAssetSource source)
    {
        if (!UnityData.IsInMainThread)
        {
            throw new InvalidOperationException($"Spine asset '{source?.Id}' must be loaded on the main thread.");
        }
        SkeletonPreparedAsset prepared = Prepare(source, CancellationToken.None);
        try
        {
            return Finalize(prepared);
        }
        finally
        {
            prepared?.Dispose();
        }
    }

    // 任意线程纯 CPU 解码，不创建 GPU 纹理。
    public static SkeletonPreparedAsset Prepare(SkeletonAssetSource source)
    {
        return Prepare(source, CancellationToken.None);
    }

    internal static SkeletonPreparedAsset Prepare(SkeletonAssetSource source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source == null)
        {
            throw new InvalidDataException("Missing Spine asset source.");
        }
        if (!float.IsFinite(source.Scale) || source.Scale <= 0f ||
            !float.IsFinite(source.DefaultMix) || source.DefaultMix < 0f)
        {
            throw new InvalidDataException($"Invalid scale or defaultMix for Spine asset '{source.Id}'.");
        }

        string folder = AssetPathResolver.ResolveOrThrow(source.RootDir, source.AssetFolder);
        string atlasPath = AssetPathResolver.ResolveOrThrow(folder, source.AtlasFile);
        string skeletonPath = AssetPathResolver.ResolveOrThrow(folder, source.SkeletonFile);
        string reading = atlasPath;
        AtlasTextureLoader textures = new(Path.GetDirectoryName(atlasPath), !source.StraightAlphaInput, cancellationToken);
        Atlas atlas = null;
        try
        {
            string atlasText = ReadAtlasText(atlasPath, textures);
            cancellationToken.ThrowIfCancellationRequested();
            using StringReader atlasReader = new(atlasText);
            atlas = new Atlas(atlasReader, string.Empty, textures);
            if (atlas.Pages.Count == 0 || atlas.Regions.Count == 0)
            {
                throw new InvalidDataException($"Atlas contains no pages or regions: {atlasPath}.");
            }
            atlas.FlipV();
            cancellationToken.ThrowIfCancellationRequested();
            reading = skeletonPath;
            AtlasAttachmentLoader attachments = new(atlas);
            SkeletonData data;
            if (source.BinarySkeleton)
            {
                using Stream stream = OpenSkeletonStream(skeletonPath);
                data = new SkeletonBinary(attachments) { Scale = source.Scale }.ReadSkeletonData(stream);
            }
            else
            {
                using Stream stream = OpenSkeletonStream(skeletonPath);
                using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                data = new SkeletonJson(attachments) { Scale = source.Scale }.ReadSkeletonData(reader);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (data == null || data.Bones.Count == 0 || data.Bones.Items[0].Parent != null)
            {
                throw new InvalidDataException($"Skeleton has no valid root bone: {skeletonPath}.");
            }
            AnimationStateData state = new(data) { DefaultMix = source.DefaultMix };
            IReadOnlyList<AnimationMix> mixes = source.Mixes;
            if (mixes != null)
            {
                for (int i = 0; i < mixes.Count; i++)
                {
                    AnimationMix mix = mixes[i];
                    if (!float.IsFinite(mix.Duration) || mix.Duration < 0f ||
                        string.IsNullOrEmpty(mix.FromAnimation) || string.IsNullOrEmpty(mix.ToAnimation))
                    {
                        throw new InvalidDataException($"Invalid animation mix setting #{i + 1} for Spine asset '{source.Id}': {skeletonPath}.");
                    }
                    state.SetMix(mix.FromAnimation, mix.ToAnimation, mix.Duration);
                }
            }
            return new SkeletonPreparedAsset(source.Id, atlas, data, state, textures);
        }
        catch (MainThreadDecodeRequiredException)
        {
            atlas?.Dispose();
            textures.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        catch (Exception error)
        {
            atlas?.Dispose();
            textures.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            if (error is IOException or InvalidDataException or UnauthorizedAccessException or OutOfMemoryException)
            {
                throw;
            }
            // 两个 Spine 版本的解析器都会用普通 Exception 报告无效的附件、区域或骨骼索引。
            throw new InvalidDataException($"Failed to read Spine asset '{source.Id}' ({reading}): {error.Message}", error);
        }
    }

    static Stream OpenSkeletonStream(string skeletonPath)
    {
        FileStream fileStream = File.OpenRead(skeletonPath);
        try
        {
            if (fileStream.Length >= 2)
            {
                int b0 = fileStream.ReadByte();
                int b1 = fileStream.ReadByte();
                fileStream.Position = 0;
                if (b0 == 0x1F && b1 == 0x8B)
                {
                    // Spine38/42 SkeletonBinary.ReadFloat/ReadInt 调用单次 Read(4) 不循环续读，
                    // 而 .NET GZipStream 允许部分读取，因此先整块解压到 MemoryStream 既杜绝截断又减少小块读开销。
                    using GZipStream gzip = new(fileStream, CompressionMode.Decompress, leaveOpen: false);
                    MemoryStream decompressed = new(capacity: (int)Math.Min(int.MaxValue, Math.Max(4096L, fileStream.Length * 4L)));
                    gzip.CopyTo(decompressed);
                    decompressed.Position = 0;
                    return decompressed;
                }
            }
            return fileStream;
        }
        catch
        {
            fileStream.Dispose();
            throw;
        }
    }

    // 仅主线程上传预解码图集纹理。
    public static SkeletonRuntimeAsset Finalize(SkeletonPreparedAsset prepared)
    {
        if (prepared == null)
        {
            throw new InvalidOperationException("Cannot finalize null prepared Spine asset.");
        }
        if (!UnityData.IsInMainThread)
        {
            throw new InvalidOperationException($"Spine asset '{prepared.Id}' must be finalized on the main thread.");
        }
        if (!prepared.TryTakeForFinalize())
        {
            throw prepared.IsDisposed
                ? new ObjectDisposedException(nameof(SkeletonPreparedAsset), $"Spine asset '{prepared.Id}' has been disposed.")
                : new InvalidOperationException($"Spine asset '{prepared.Id}' has already been finalized.");
        }
        try
        {
            prepared.TextureLoader.UploadPendingTextures();
            return new SkeletonRuntimeAsset(prepared.Id, prepared.Atlas, prepared.SkeletonData, prepared.AnimationStateData, prepared.TextureLoader);
        }
        catch
        {
            prepared.Atlas?.Dispose();
            prepared.TextureLoader.Dispose();
            throw;
        }
    }

    public ISkeletonInstance CreateInstance(in SkeletonInstanceOptions options)
    {
        byte[] visibleDirections = ResolveVisibleDirections(options.FacingRule);
        SkeletonRuntime runtime = new(this, in options, visibleDirections);
        try
        {
            if (options.SlotTints != null)
            {
                string label = !string.IsNullOrEmpty(options.DebugLabel) ? options.DebugLabel : Id;
                for (int index = 0; index < options.SlotTints.Count; index++)
                {
                    SlotTint setting = options.SlotTints[index];
                    if (!runtime.SetSlotColor(setting.Slot, setting.Color))
                    {
                        if (options.StrictValidation)
                        {
                            throw new InvalidDataException($"Slot not found in '{label}': {setting.Slot}.");
                        }
                        Log.WarningOnce(
                            $"[SpriteEvo] Slot not found in '{label}': {setting.Slot}; skipped.",
                            Gen.HashCombine((label ?? string.Empty).GetHashCode(), (setting.Slot ?? string.Empty).GetHashCode()));
                    }
                }
            }
            return runtime;
        }
        catch
        {
            runtime.Dispose();
            throw;
        }
    }

    public SkeletonDataStats GetDataStats()
    {
        return disposed || SkeletonData == null ? default : BuildDataStats(SkeletonData);
    }

    public bool HasAnimation(string name)
    {
        return !disposed && !string.IsNullOrEmpty(name) && SkeletonData.FindAnimation(name) != null;
    }

    public bool TryGetAnimationDuration(string name, out float duration)
    {
        duration = 0f;
        if (disposed || string.IsNullOrEmpty(name)) return false;

        Animation animation = SkeletonData.FindAnimation(name);
        if (animation == null) return false;

        duration = animation.Duration;
        return true;
    }

    public bool TryGetEventTime(string animationName, string eventName, out float time)
    {
        time = 0f;
        if (disposed || string.IsNullOrEmpty(animationName) || string.IsNullOrEmpty(eventName)) return false;

        Animation animation = SkeletonData.FindAnimation(animationName);
        if (animation == null) return false;

        return TryFindEventTime(animation, eventName, out time);
    }

    public bool HasSkin(string name)
    {
        return !disposed && !string.IsNullOrEmpty(name) && SkeletonData.FindSkin(name) != null;
    }

    public bool HasSlot(string name)
    {
        return !disposed && !string.IsNullOrEmpty(name) && SkeletonData.FindSlot(name) != null;
    }

    public bool HasAttachment(string slotName, string attachmentName)
    {
        if (disposed || string.IsNullOrEmpty(slotName) || string.IsNullOrEmpty(attachmentName)) return false;

        SlotData slot = SkeletonData.FindSlot(slotName);
        if (slot == null) return false;

        int slotIndex = slot.Index;
        if (SkeletonData.DefaultSkin != null && SkeletonData.DefaultSkin.GetAttachment(slotIndex, attachmentName) != null)
        {
            return true;
        }

        ExposedList<Skin> skins = SkeletonData.Skins;
        for (int index = 0; index < skins.Count; index++)
        {
            Skin skin = skins.Items[index];
            if (skin != null && !ReferenceEquals(skin, SkeletonData.DefaultSkin) && skin.GetAttachment(slotIndex, attachmentName) != null)
            {
                return true;
            }
        }

        return false;
    }

    public void GetAnimations(List<SkeletonAnimationInfo> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        ExposedList<Animation> animations = SkeletonData.Animations;
        for (int index = 0; index < animations.Count; index++)
        {
            Animation animation = animations.Items[index];
            results.Add(new SkeletonAnimationInfo
            {
                Name = animation.Name,
                Duration = animation.Duration,
                TimelineCount = animation.Timelines.Count
            });
        }
    }

    public void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed || string.IsNullOrEmpty(animationName)) return;

        Animation animation = SkeletonData.FindAnimation(animationName);
        if (animation == null) return;

        ReadAnimationEvents(animation, results);
    }

    public void GetAtlasPages(List<SkeletonAtlasPageInfo> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed || Atlas == null) return;

        List<AtlasPage> pages = Atlas.Pages;
        for (int index = 0; index < pages.Count; index++)
        {
            AtlasPage page = pages[index];
            bool pma = page.rendererObject is AtlasTexture atlasTex && atlasTex.PremultipliedAlpha;
            results.Add(new SkeletonAtlasPageInfo
            {
                Name = page.name,
                Width = page.width,
                Height = page.height,
                PremultipliedAlpha = pma
            });
        }
    }

    public void GetSkins(List<string> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        ExposedList<Skin> skins = SkeletonData.Skins;
        for (int index = 0; index < skins.Count; index++)
        {
            results.Add(skins.Items[index].Name);
        }
    }

    public void GetSlots(List<SkeletonSlotMeta> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        ExposedList<SlotData> slots = SkeletonData.Slots;
        for (int index = 0; index < slots.Count; index++)
        {
            SlotData slot = slots.Items[index];
            results.Add(new SkeletonSlotMeta
            {
                Index = slot.Index,
                Name = slot.Name,
                BoneIndex = slot.BoneData.Index
            });
        }
    }

    public void GetEvents(List<string> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        ExposedList<EventData> events = SkeletonData.Events;
        for (int index = 0; index < events.Count; index++)
        {
            results.Add(events.Items[index].Name);
        }
    }

    public void Dispose()
    {
        if (disposed) return;

        disposed = true;
        cachedDirectionMasks?.Clear();
        Atlas?.Dispose();
        textureLoader.Dispose();
    }

    internal static bool TryFindEventTime(Animation animation, string eventName, out float time)
    {
        time = 0f;
        ExposedList<Timeline> timelines = animation.Timelines;
        for (int index = 0; index < timelines.Count; index++)
        {
            if (timelines.Items[index] is not EventTimeline eventTimeline) continue;

            float[] frames = eventTimeline.Frames;
            SpineEvent[] events = eventTimeline.Events;
            int count = Math.Min(frames.Length, events.Length);
            for (int eventIndex = 0; eventIndex < count; eventIndex++)
            {
                if (!string.Equals(events[eventIndex]?.Data?.Name, eventName, StringComparison.Ordinal)) continue;
                time = frames[eventIndex];
                return true;
            }
        }
        return false;
    }

    internal static void ReadAnimationEvents(Animation animation, List<SkeletonAnimationEventKey> results)
    {
        ExposedList<Timeline> timelines = animation.Timelines;
        for (int index = 0; index < timelines.Count; index++)
        {
            if (timelines.Items[index] is not EventTimeline eventTimeline) continue;

            float[] frames = eventTimeline.Frames;
            SpineEvent[] events = eventTimeline.Events;
            int count = Math.Min(frames.Length, events.Length);
            for (int eventIndex = 0; eventIndex < count; eventIndex++)
            {
                results.Add(new SkeletonAnimationEventKey
                {
                    Time = frames[eventIndex],
                    Name = events[eventIndex]?.Data?.Name
                });
            }
        }
    }

    internal static SkeletonDataStats BuildDataStats(SkeletonData data)
    {
        return new SkeletonDataStats
        {
            SpineVersion = data.Version,
            BoneCount = data.Bones.Count,
            SlotCount = data.Slots.Count,
            SkinCount = data.Skins.Count,
            AnimationCount = data.Animations.Count,
            EventCount = data.Events.Count,
            IkConstraintCount = data.IkConstraints.Count,
            TransformConstraintCount = data.TransformConstraints.Count,
            PathConstraintCount = data.PathConstraints.Count,
#if SPINE42
            PhysicsConstraintCount = data.PhysicsConstraints.Count
#else
            PhysicsConstraintCount = 0
#endif
        };
    }

    byte[] ResolveVisibleDirections(SkeletonFacingRule rule)
    {
        if (rule == null || !rule.UsesSlotFiltering) return null;

        if (cachedDirectionMasks != null && cachedDirectionMasks.TryGetValue(rule, out byte[] cached))
        {
            return cached;
        }

        int slotCount = SkeletonData.Slots.Count;
        int boneCount = SkeletonData.Bones.Count;
        SkeletonSlotMeta[] slots = new SkeletonSlotMeta[slotCount];
        for (int index = 0; index < slotCount; index++)
        {
            SlotData slot = SkeletonData.Slots.Items[index];
            slots[index] = new SkeletonSlotMeta
            {
                Index = slot.Index,
                Name = slot.Name,
                BoneIndex = slot.BoneData.Index
            };
        }

        SkeletonBoneMeta[] bones = new SkeletonBoneMeta[boneCount];
        for (int index = 0; index < boneCount; index++)
        {
            BoneData bone = SkeletonData.Bones.Items[index];
            bones[index] = new SkeletonBoneMeta
            {
                Index = bone.Index,
                Name = bone.Name,
                ParentIndex = bone.Parent != null ? bone.Parent.Index : -1
            };
        }

        byte[] resolved = rule.ResolveSlotMasks(slots, bones);
        cachedDirectionMasks ??= [];
        cachedDirectionMasks[rule] = resolved;
        return resolved;
    }

    static string ReadAtlasText(string path, AtlasTextureLoader textures)
    {
        string atlasText = File.ReadAllText(path);
        if (!atlasText.Contains("pma", StringComparison.OrdinalIgnoreCase)) return atlasText;
#if !SPINE42
        // 3.8 的解析器只认识原来的页头；记录逐页 PMA 标志并剔除 pma 行以免解析失败。
        StringBuilder source = new(atlasText.Length);
#endif
        using StringReader reader = new(atlasText);
        string page = null;
        bool inHeader = false;
        string line;
#if SPINE42
        // 对齐 Spine 4.2 Atlas 解析器：先跳过首行前空行与顶层全局键值头（含冒号），再进入首页。
        line = reader.ReadLine();
        while (line != null && line.Trim().Length == 0)
        {
            line = reader.ReadLine();
        }
        while (line != null)
        {
            string headerTrimmed = line.Trim();
            if (headerTrimmed.Length == 0 || headerTrimmed.IndexOf(':') < 0) break;
            line = reader.ReadLine();
        }
        for (; line != null; line = reader.ReadLine())
#else
        while ((line = reader.ReadLine()) != null)
#endif
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                page = null;
                inHeader = false;
            }
            else if (page == null)
            {
                page = trimmed;
                inHeader = true;
            }
            else if (inHeader)
            {
                int colon = trimmed.IndexOf(':');
                if (colon < 0)
                {
                    inHeader = false;
                }
                else if (trimmed.AsSpan(0, colon).Trim().Equals("pma", StringComparison.OrdinalIgnoreCase))
                {
                    if (!bool.TryParse(trimmed.AsSpan(colon + 1).Trim(), out bool pma))
                    {
                        throw new InvalidDataException($"Invalid PMA flag for atlas page '{page}' in '{path}'.");
                    }
                    textures.SetPageAlpha(page, pma);
#if !SPINE42
                    continue;
#endif
                }
            }
#if !SPINE42
            source.AppendLine(line);
#endif
        }
#if SPINE42
        return atlasText;
#else
        return source.ToString();
#endif
    }
}
