using Brutal.StbApi;
using SpriteEvo.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using Verse;
using Waylith.Graphics.Textures;
using LoadedTextureFormat = Waylith.Rendering.LoadedTextureFormat;
using Texture2D = UnityEngine.Texture2D;

#if SPINE42
using Spine;
namespace Spine42.Waylith.Assets;
#else
namespace Spine38.Waylith.Assets;
#endif

internal class AtlasTexture
{
    public Texture2D Texture { get; private set; }
    public bool PremultipliedAlpha { get; }

    public AtlasTexture(Texture2D texture, bool premultipliedAlpha)
    {
        Texture = texture;
        PremultipliedAlpha = premultipliedAlpha;
    }

    internal void AttachTexture(Texture2D texture)
    {
        Texture = texture;
    }
}

internal class MainThreadDecodeRequiredException : Exception
{
    public MainThreadDecodeRequiredException(string texturePath)
        : base($"Atlas page requires main-thread decoding: {texturePath}.")
    {
    }
}

internal sealed class AtlasTextureLoader : TextureLoader, IDisposable
{
    class PendingPageUpload
    {
        public AtlasPage Page;
        public AtlasTexture Handle;
        public string TexturePath;
        public byte[] Encoded;

        public byte[] Rgba;
        public int Width;
        public int Height;
        public bool IsOpaque;
        public bool NeedsPremultiply;

        public TextureFilter MagFilter;
        public TextureFilter MinFilter;
        public TextureWrap UWrap;
        public TextureWrap VWrap;
    }

    readonly string atlasFolder;
    readonly bool defaultPma;
    readonly CancellationToken cancellationToken;

    readonly List<Texture2D> textures = [];
    readonly List<PendingPageUpload> pendingUploads = [];
    readonly Dictionary<string, bool> pageAlpha = [];

    public AtlasTextureLoader(string atlasFolder, bool defaultPma, CancellationToken cancellationToken)
    {
        this.atlasFolder = atlasFolder;
        this.defaultPma = defaultPma;
        this.cancellationToken = cancellationToken;
    }

    public void SetPageAlpha(string page, bool pma)
    {
        pageAlpha[page] = pma;
    }

    public long GetPendingUploadBytes()
    {
        long total = 0;
        for (int index = 0; index < pendingUploads.Count; index++)
        {
            PendingPageUpload upload = pendingUploads[index];
            if (upload.Rgba != null) total += upload.Rgba.Length;
            if (upload.Encoded != null) total += upload.Encoded.Length;
        }
        return total;
    }

    public void Load(AtlasPage page, string path)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string texturePath = AtlasTextureDecoders.ResolvePagePath(atlasFolder, path, out AtlasTextureDecoder decoder);
        byte[] encoded = File.ReadAllBytes(texturePath);
        cancellationToken.ThrowIfCancellationRequested();
        // 不能使用 LoadImage：它会把相邻像素颜色渗入透明像素。PMA 页必须保留导出 PNG 的原始 RGB，否则半透明边缘会发亮。
        byte[] rgba = PngDecoder.TryDecodeRgba32(encoded, out int width, out int height);
        cancellationToken.ThrowIfCancellationRequested();

        if (rgba == null && decoder != null)
        {
            try
            {
                rgba = decoder(encoded, out width, out height);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                string message = $"Failed to decode Spine atlas page '{texturePath}': {exception.Message}";
                throw new InvalidDataException(message, exception);
            }
            cancellationToken.ThrowIfCancellationRequested();

            long pixelCount = (long)width * height;
            bool validDimensions = width > 0 && height > 0;
            if (!validDimensions || pixelCount > Array.MaxLength / 4)
            {
                throw new InvalidDataException($"Invalid atlas page size for '{texturePath}': {width}x{height}.");
            }

            long expectedBytes = pixelCount * 4;
            if (rgba == null || rgba.Length != expectedBytes)
            {
                string actual = rgba == null ? "null" : rgba.Length.ToString();
                string message = $"Invalid RGBA32 data for '{texturePath}': expected {expectedBytes} bytes, got {actual}.";
                throw new InvalidDataException(message);
            }
        }

        bool isOpaque = false;
        if (rgba != null)
        {
            ValidateDimensions(page, texturePath, width, height);
            isOpaque = TexturePixelData.IsOpaqueRgba32(rgba);
            encoded = null;
            page.width = width;
            page.height = height;
        }
        else if (page.width <= 0 || page.height <= 0)
        {
            if (!UnityData.IsInMainThread)
            {
                throw new MainThreadDecodeRequiredException(texturePath);
            }

            rgba = DecodeWithStb(encoded, texturePath, out width, out height);
            ValidateDimensions(page, texturePath, width, height);
            isOpaque = TexturePixelData.IsOpaqueRgba32(rgba);
            encoded = null;
            page.width = width;
            page.height = height;
        }

        bool hasExplicitPma = pageAlpha.TryGetValue(page.name, out bool explicitPma) ||
            (page.name != null && pageAlpha.TryGetValue(page.name.Trim(), out explicitPma));
        bool inputPremultiplied = hasExplicitPma ? explicitPma : defaultPma;
        // 直通 Alpha 页按 PNG 原色就地转为 PMA，统一走 One/OneMinusSrcAlpha 混合，避免透明边界 (0,0,0,0) 在双线性过滤与 Mipmap 下拉出暗缝。
        bool needsPremultiply = !inputPremultiplied;
        if (rgba != null && needsPremultiply)
        {
            PremultiplyRgba32(rgba);
        }

        AtlasTexture handle = new(null, true);
        page.rendererObject = handle;
        pendingUploads.Add(new PendingPageUpload
        {
            Page = page,
            Handle = handle,
            TexturePath = texturePath,
            Encoded = encoded,
            Rgba = rgba,
            Width = width,
            Height = height,
            IsOpaque = isOpaque,
            NeedsPremultiply = needsPremultiply,
            MagFilter = page.magFilter,
            MinFilter = page.minFilter,
            UWrap = page.uWrap,
            VWrap = page.vWrap
        });
    }

    public void UploadPendingTextures()
    {
        if (pendingUploads.Count == 0) return;

        DeepProfiler.Start("SpriteEvo.AtlasUpload");
        try
        {
            for (int index = 0; index < pendingUploads.Count; index++)
            {
                PendingPageUpload upload = pendingUploads[index];
                byte[] rgba = upload.Rgba;
                int width = upload.Width;
                int height = upload.Height;
                bool isOpaque = upload.IsOpaque;
                if (rgba == null)
                {
                    rgba = DecodeWithStb(upload.Encoded, upload.TexturePath, out width, out height);
                    ValidateDimensions(upload.Page, upload.TexturePath, width, height);
                    isOpaque = TexturePixelData.IsOpaqueRgba32(rgba);
                    if (upload.NeedsPremultiply)
                    {
                        PremultiplyRgba32(rgba);
                    }
                }

                int mipCount = upload.MinFilter is TextureFilter.Linear or TextureFilter.Nearest
                    ? 1 : TexturePixelData.CalculateMipCount(width, height);
                // 使用 createUninitialized 跳过多余的 2x2 占位纹理创建；设置 TrackerName 便于显存统计归属。
                Texture2D texture = new(width, height, TextureFormat.RGBA32, mipCount, false, true);
                textures.Add(texture);
                texture.name = Path.GetFileNameWithoutExtension(upload.TexturePath);
                bool useTrilinear = mipCount > 1 && upload.MinFilter is TextureFilter.MipMap or TextureFilter.MipMapLinearLinear or TextureFilter.MipMapNearestLinear;
                texture.filterMode = upload.MagFilter == TextureFilter.Nearest
                    ? FilterMode.Point
                    : (useTrilinear ? FilterMode.Trilinear : FilterMode.Bilinear);
                if (upload.UWrap != upload.VWrap)
                {
                    Log.WarningOnce(
                        $"[SpriteEvo] Atlas page '{upload.TexturePath}' has mismatched U/V wrap modes ({upload.UWrap}/{upload.VWrap}); Waylith uses a single wrap mode, applying UWrap ({upload.UWrap}).",
                        upload.TexturePath.GetHashCode() ^ 0x51e7a02);
                }
                texture.wrapMode = GetWrapMode(upload.UWrap);
                texture.CoreTexture.TrackerName = upload.TexturePath;
                texture.CoreTexture.Opaque = isOpaque;
                texture.CoreTexture.ReplaceCpuData(width, height, LoadedTextureFormat.Rgba32, [rgba], mipCount, false, false);
                texture.CoreTexture.CpuData.AlphaIsPremultiplied = upload.Handle.PremultipliedAlpha;
                // updateMipmaps=false 交由 Waylith GPU Compute Mipmapper 生成多级 mip
                // makeNoLongerReadable=true 上传后立即释放 CPU 像素副本
                texture.CoreTexture.Apply(false, true);
                upload.Page.width = width;
                upload.Page.height = height;
                upload.Handle.AttachTexture(texture);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            pendingUploads.Clear();
            DeepProfiler.End();
        }
    }

    public void Unload(object rendererObject)
    {
        if (rendererObject is AtlasTexture page)
        {
            Texture2D texture = page.Texture;
            page.AttachTexture(null);
            if (texture != null && textures.Remove(texture))
            {
                UnityEngine.Object.Destroy(texture);
            }
        }
    }

    public void Dispose()
    {
        pendingUploads.Clear();
        for (int i = 0; i < textures.Count; i++)
        {
            if (textures[i] != null)
            {
                UnityEngine.Object.Destroy(textures[i]);
            }
        }
        textures.Clear();
    }

    static void ValidateDimensions(AtlasPage page, string texturePath, int width, int height)
    {
        if ((page.width > 0 && page.width != width) || (page.height > 0 && page.height != height))
        {
            throw new InvalidDataException($"Atlas page size mismatch for '{texturePath}': atlas={page.width}x{page.height}, image={width}x{height}.");
        }
    }

    static byte[] DecodeWithStb(byte[] encoded, string texturePath, out int width, out int height)
    {
        // 游戏的快速 PNG 解码器不支持调色板、隔行 PNG 等格式。
        using StbImage8 image = Stb.LoadFromMemory(encoded, 4);
        if (image.IsNull() || image.Width <= 0 || image.Height <= 0)
        {
            throw new InvalidDataException($"Failed to decode Spine atlas page: {texturePath}.");
        }
        width = image.Width;
        height = image.Height;
        return image.AsSpan().ToArray();
    }

    static void PremultiplyRgba32(byte[] rgba)
    {
        for (int index = 0; (index + 3) < rgba.Length; index += 4)
        {
            int alpha = rgba[index + 3];
            if (alpha == 255) continue;
            if (alpha == 0)
            {
                rgba[index] = 0;
                rgba[index + 1] = 0;
                rgba[index + 2] = 0;
                continue;
            }

            rgba[index] = (byte)(((rgba[index] * alpha) + 127) / 255);
            rgba[index + 1] = (byte)(((rgba[index + 1] * alpha) + 127) / 255);
            rgba[index + 2] = (byte)(((rgba[index + 2] * alpha) + 127) / 255);
        }
    }

    static TextureWrapMode GetWrapMode(TextureWrap wrap)
    {
        return wrap switch
        {
            TextureWrap.Repeat => TextureWrapMode.Repeat,
            TextureWrap.MirroredRepeat => TextureWrapMode.Mirror,
            _ => TextureWrapMode.Clamp
        };
    }
}
