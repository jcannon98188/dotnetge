// Compute with storage buffers (read-only SRV + read-write UAV), a cbuffer, a branch, and float math.
StructuredBuffer<float4> In : register(t0);
RWStructuredBuffer<float4> Out : register(u0);
cbuffer P : register(b0) { float Scale; uint Count; };

[numthreads(64, 1, 1)]
void main(uint3 t : SV_DispatchThreadID)
{
    if (t.x >= Count) return;
    float4 v = In[t.x];
    Out[t.x] = float4(v.xyz * Scale, sqrt(dot(v, v)));
}
