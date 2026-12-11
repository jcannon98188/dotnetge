// Post-process fragment: SV_Position input, 5 taps, luminance, vignette (length), lerp.
Texture2D<float4> Src : register(t0);
SamplerState S : register(s0);
cbuffer P : register(b0) { float2 Texel; float Strength; };

struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

VSOut vs(uint id : SV_VertexID)
{
    VSOut o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.uv = uv;
    o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float4 ps(VSOut i) : SV_Target
{
    float4 c = Src.Sample(S, i.uv) * 0.4;
    c += Src.Sample(S, i.uv + float2(Texel.x, 0)) * 0.15;
    c += Src.Sample(S, i.uv - float2(Texel.x, 0)) * 0.15;
    c += Src.Sample(S, i.uv + float2(0, Texel.y)) * 0.15;
    c += Src.Sample(S, i.uv - float2(0, Texel.y)) * 0.15;
    float l = dot(c.rgb, float3(0.299, 0.587, 0.114));
    c.rgb = lerp(c.rgb, l.xxx, Strength);
    c.rgb *= 1 - 0.3 * length(i.pos.xy * Texel - 0.5);
    return c;
}
