using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public struct ExternalAttachmentSaveData
    {
        public string slot;
        public string assetDefName;
        public string sourceSkin;
        public string sourceSlot;
        public string sourceAttachment;
    }

    // 脱离 RimWorld Scribe 与具体 Spine 版本的纯骨骼状态存档数据，供自定义序列化器读写。
    public class SkeletonSaveData
    {
        public string variant;
        public string skin;
        public List<OverlaySkinLayer> overlaySkins;
        public string animation;
        public bool loop = true;
        public float timeScale = 1f;
        public bool flipX;
        public bool lastHorizontalWest;
        public Color color = Color.white;
        public Dictionary<string, string> attachments;
        public List<ExternalAttachmentSaveData> externalAttachments;
        public Dictionary<string, Color> slotColors;
        public List<TrackState> tracks;
        public SkeletonRenderEffect mapEffect;
        public bool? variantExplicit;
        public bool? skinExplicit;
        public bool? animationExplicit;
        public bool? timeScaleExplicit;
    }
}
