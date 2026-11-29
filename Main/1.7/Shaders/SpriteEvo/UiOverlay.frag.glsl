#version 450
layout(location = 0) in vec2 uv;
layout(location = 1) in vec4 color;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _Color;      // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _DarkColor;  // @default = vec4(0.0, 0.0, 0.0, 0.0)
    float _Grayscale; // @default = 0.0
} uMaterial;
layout(set = 2, binding = 1) uniform sampler2D _MainTex;

void main()
{
    vec4 tex = texture(_MainTex, vec2(uv.x, 1.0 - uv.y));
    vec4 light = uMaterial._Color * color;
    vec4 sampled;
    vec3 dark = uMaterial._DarkColor.rgb;
    if (dark.r > 0.0 || dark.g > 0.0 || dark.b > 0.0)
    {
        if (uMaterial._DarkColor.w > 0.5)
        {
            vec3 darkTerm = max(vec3(tex.a) - tex.rgb, vec3(0.0)) * dark * (color.a * uMaterial._Color.rgb);
            sampled = vec4(tex.rgb * light.rgb + darkTerm, tex.a * light.a);
        }
        else
        {
            vec3 rgb = tex.rgb * light.rgb + (vec3(1.0) - tex.rgb) * dark * uMaterial._Color.rgb;
            sampled = vec4(rgb, tex.a * light.a);
        }
    }
    else
    {
        sampled = tex * light;
    }

    float grayAmount = clamp(uMaterial._Grayscale, 0.0, 1.0);
    if (grayAmount > 0.0)
    {
        float luma = dot(sampled.rgb, vec3(0.2126, 0.7152, 0.0722));
        sampled.rgb = mix(sampled.rgb, vec3(luma), grayAmount);
    }
    outColor = sampled;
}
