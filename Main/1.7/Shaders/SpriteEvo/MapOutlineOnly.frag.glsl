#version 450

#ifdef INSTANCED
#include "InstanceTransforms.glsl"
#endif

layout(location = 0) in vec4 vColor;
layout(location = 1) in vec2 vUv;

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

void main()
{
    vec2 uv = vUv * uMaterial._MainTex_ST.zw + uMaterial._MainTex_ST.xy;
    float alphaScale = vColor.a * uMaterial._Color.a;
    float cutoff = clamp(uMaterial._OutlineAlphaCutoff, 0.001, 0.999);
    float centerAlpha = texture(_MainTex, uv).a * alphaScale;
    if (centerAlpha >= cutoff)
    {
        discard;
    }

    vec2 texel = (1.0 / vec2(textureSize(_MainTex, 0))) * clamp(uMaterial._OutlineWidth, 0.0, 16.0);
    float maxAlpha = 0.0;
    if (texel.x > 0.0 || texel.y > 0.0)
    {
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2( texel.x,  0.0)).a);
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2(-texel.x,  0.0)).a);
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2( 0.0,  texel.y)).a);
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2( 0.0, -texel.y)).a);
        vec2 diag = texel * 0.70710678;
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2( diag.x,  diag.y)).a);
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2(-diag.x,  diag.y)).a);
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2( diag.x, -diag.y)).a);
        maxAlpha = max(maxAlpha, texture(_MainTex, uv + vec2(-diag.x, -diag.y)).a);
    }

    float effectiveAlpha = maxAlpha * alphaScale;
    if (effectiveAlpha < cutoff)
    {
        discard;
    }

    float outlineAlpha = smoothstep(cutoff * 0.5, cutoff, effectiveAlpha) * uMaterial._OutlineColor.a;
    outColor = vec4(uMaterial._OutlineColor.rgb, outlineAlpha);
}
