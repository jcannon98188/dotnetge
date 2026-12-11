// Sprite pair: cbuffer + matrix multiply, texture sample, vertex colour.
cbuffer Frame : register(b0) { float4x4 ViewProj; float4 Tint; };
Texture2D<float4> Tex : register(t0);
SamplerState Samp : register(s0);

struct VSIn  { float2 pos : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR0; };
struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; float4 color : COLOR0; };

VSOut vs(VSIn i)
{
    VSOut o;
    o.pos = mul(ViewProj, float4(i.pos, 0, 1));
    o.uv = i.uv;
    o.color = i.color * Tint;
    return o;
}

float4 ps(VSOut i) : SV_Target
{
    return Tex.Sample(Samp, i.uv) * i.color;
}
