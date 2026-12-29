// The whole island body is one signed-distance shape: a main pill and a bubble
// joined by a smooth minimum, so they pull apart like liquid when it splits.
cbuffer Params : register(b0)
{
    float4 A;        // main: centre xy, half size xy (pixels)
    float4 B;        // bubble: same
    float ra, rb, k, n;          // radii, goo amount, corner exponent
    float4 glow;     // rgb, strength
    float opacity, rim, shadow, scale;
    float2 size; float hasB; float fill;
    float4 sweep;    // angle, amount, width, card amount (0 pill, 1 card)
};
Texture2D content : register(t0);
SamplerState samp : register(s0);

struct VOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

VOut vs(uint id : SV_VertexID)
{
    VOut o;
    o.uv = float2((id << 1) & 2, id & 2);
    o.pos = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float corner(float2 v) { return pow(pow(v.x, n) + pow(v.y, n), 1 / n); }
float box(float2 p, float2 h, float r)
{
    float2 q = abs(p) - h + r;
    return min(max(q.x, q.y), 0) + corner(max(q, 1e-4)) - r;
}
float shape(float2 p)
{
    float d = box(p - A.xy, A.zw, ra);
    if (hasB > 0)
    {
        float e = box(p - B.xy, B.zw, rb);
        float h = max(k - abs(d - e), 0) / max(k, 1e-3);
        d = min(d, e) - h * h * k * 0.25;
    }
    return d;
}

float4 ps(VOut i) : SV_Target
{
    float2 p = i.pos.xy;
    float d = shape(p);
    float g = max(length(float2(ddx(d), ddy(d))), 1e-3);
    float cov = saturate(0.5 - d / g);

    float ds = shape(p - float2(0, 5 * scale));
    float s = saturate(1 - (ds + 5 * scale) / (24 * scale));
    float sh = shadow * s * s * s;

    // Position around the edge, evened out so the light keeps its pace on a wide shape.
    float2 q = (p - A.xy) / A.zw;
    float around = atan2(q.y, q.x) - sweep.x;
    around -= 6.2831853 * round(around / 6.2831853);
    float beam = sweep.y * exp(-around * around / (sweep.z * sweep.z));

    float gl = (glow.a + beam * 0.5) * exp(-max(d, 0) / (7 * scale));

    float4 c = content.Sample(samp, i.uv);
    // A card is lit very faintly from above; the small pill stays pure black.
    float lift = sweep.w * 0.030 * saturate(1 - (p.y - (A.y - A.w)) / (2 * A.w));
    float3 body = (fill + lift) * (1 - c.a) + c.rgb;
    float edge = saturate(1 - abs(d + 0.7 * scale) / (0.8 * scale));
    float ny = saturate(0.5 - 0.5 * q.y);                    // brighter along the top, like a real bevel
    body += edge * rim * (0.55 + 0.9 * ny * ny);
    body += glow.rgb * (edge * (glow.a + beam * 0.95) + beam * 0.10 * saturate(1 + d / (7 * scale)));

    float outA = (1 - cov) * saturate(sh + gl * 0.5);
    float3 rgb = body * cov + (1 - cov) * glow.rgb * gl * 0.5;
    return float4(rgb, cov + outA) * opacity;
}
