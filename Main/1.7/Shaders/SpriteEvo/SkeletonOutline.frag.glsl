#version 450

#ifdef INSTANCED
#include "InstanceTransforms.glsl"
#endif

layout(location = 0) in vec4 vColor;
layout(location = 1) in vec2 vUv;
layout(location = 2) in vec4 vRegionBounds;

layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color;               // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _MainTex_ST;          // @default = vec4(0.0, 0.0, 1.0, 1.0)
    vec4 _OutlineColor;        // @color @default = vec4(1.0, 0.9, 0.2, 1.0)
    float _OutlineWidth;       // @default = 2.0
    float _OutlineAlphaCutoff; // @default = 0.15
} uMaterial;

layout(set = 2, binding = 1) uniform sampler2D _MainTex;

float sampleRegionAlpha(vec2 p, vec2 boundsMin, vec2 boundsMax)
{
    if (p.x < boundsMin.x || p.x > boundsMax.x || p.y < boundsMin.y || p.y > boundsMax.y)
    {
        return 0.0;
    }
    return texture(_MainTex, p).a;
}

void main()
{
    vec2 stScale = uMaterial._MainTex_ST.zw;
    vec2 stOffset = uMaterial._MainTex_ST.xy;
    vec2 uv = vUv * stScale + stOffset;
    vec2 b0 = vRegionBounds.xy * stScale + stOffset;
    vec2 b1 = vRegionBounds.zw * stScale + stOffset;
    vec2 boundsMin = min(b0, b1);
    vec2 boundsMax = max(b0, b1);

    float alphaScale = vColor.a * uMaterial._Color.a;
    float cutoff = clamp(uMaterial._OutlineAlphaCutoff, 0.001, 0.999);
    float centerAlpha = sampleRegionAlpha(uv, boundsMin, boundsMax) * alphaScale;
    if (centerAlpha >= cutoff)
    {
        outColor = uMaterial._OutlineColor;
        return;
    }

    float width = clamp(uMaterial._OutlineWidth, 0.0, 16.0);
    if (width <= 0.0)
    {
        discard;
    }

    vec2 texel = (1.0 / vec2(textureSize(_MainTex, 0))) * width;
    float maxAlpha = 0.0;
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2( texel.x,  0.0), boundsMin, boundsMax));
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2(-texel.x,  0.0), boundsMin, boundsMax));
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2( 0.0,  texel.y), boundsMin, boundsMax));
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2( 0.0, -texel.y), boundsMin, boundsMax));
    vec2 diag = texel * 0.70710678;
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2( diag.x,  diag.y), boundsMin, boundsMax));
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2(-diag.x,  diag.y), boundsMin, boundsMax));
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2( diag.x, -diag.y), boundsMin, boundsMax));
    maxAlpha = max(maxAlpha, sampleRegionAlpha(uv + vec2(-diag.x, -diag.y), boundsMin, boundsMax));

    if (maxAlpha * alphaScale < cutoff)
    {
        discard;
    }

    outColor = uMaterial._OutlineColor;
}
