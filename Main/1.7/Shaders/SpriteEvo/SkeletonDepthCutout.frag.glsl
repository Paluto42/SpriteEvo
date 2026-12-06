#version 450

#ifdef INSTANCED
#include "InstanceTransforms.glsl"
#endif

layout(location = 0) in vec4 vColor;
layout(location = 1) in vec2 vUv;
layout(location = 2) in vec3 vDarkColor;

layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color;        // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _MainTex_ST;   // @default = vec4(0.0, 0.0, 1.0, 1.0)
    float _AlphaCutoff; // @default = 0.25
    vec4 _FillColor;    // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    float _FillPhase;   // @default = 0.0
} uMaterial;

layout(set = 2, binding = 1) uniform sampler2D _MainTex;

void main()
{
    vec2 uv = vUv * uMaterial._MainTex_ST.zw + uMaterial._MainTex_ST.xy;
    vec4 tex = texture(_MainTex, uv);
    if (tex.a * vColor.a < clamp(uMaterial._AlphaCutoff, 0.001, 0.999))
    {
        discard;
    }

    vec4 light = uMaterial._Color * vColor;
    float alpha = tex.a * light.a;
    if (alpha <= 0.0001)
    {
        discard;
    }

    vec3 darkTerm = max(vec3(tex.a) - tex.rgb, vec3(0.0)) * vDarkColor * (vColor.a * uMaterial._Color.rgb);
    vec3 rgb = tex.rgb * light.rgb + darkTerm;
    float phase = clamp(uMaterial._FillPhase, 0.0, 1.0);
    rgb = mix(rgb, uMaterial._FillColor.rgb * alpha, phase);
    outColor = vec4(rgb, alpha);
}
