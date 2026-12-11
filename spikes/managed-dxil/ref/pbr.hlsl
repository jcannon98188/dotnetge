// PBR-style mesh pair: world/viewproj transforms, normal matrix, GGX-ish specular, Fresnel pow, texture sample.
cbuffer Scene : register(b0)
{
    float4x4 ViewProj; float4x4 World;
    float4 CamPos; float4 LightDir; float4 LightColor; float4 Mat; // Mat.x = metallic, Mat.y = roughness
};
Texture2D<float4> Albedo : register(t0);
SamplerState S : register(s0);

struct VIn  { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
struct VOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; float3 wp : TEXCOORD1; float3 n : TEXCOORD2; };

VOut vs(VIn i)
{
    float4 w = mul(World, float4(i.p, 1));
    VOut o;
    o.pos = mul(ViewProj, w);
    o.wp = w.xyz;
    o.n = mul((float3x3)World, i.n);
    o.uv = i.uv;
    return o;
}

float4 ps(VOut i) : SV_Target
{
    float3 N = normalize(i.n);
    float3 V = normalize(CamPos.xyz - i.wp);
    float3 L = normalize(-LightDir.xyz);
    float3 H = normalize(V + L);
    float nl = saturate(dot(N, L));
    float nh = saturate(dot(N, H));
    float a = Mat.y * Mat.y;
    float d = nh * nh * (a * a - 1) + 1;
    float D = a * a / (3.14159 * d * d);
    float f = pow(1 - saturate(dot(N, V)), 5);
    float3 alb = Albedo.Sample(S, i.uv).rgb;
    float3 F0 = lerp(0.04, alb, Mat.x);
    float3 F = F0 + (1 - F0) * f;
    float3 diff = alb * (1 - Mat.x) / 3.14159;
    float3 c = (diff + D * F * 0.25) * LightColor.rgb * nl;
    return float4(c, 1);
}
