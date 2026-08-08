#ifndef NORMAL_MAP_DRAW_COMMON_INCLUDED
#define NORMAL_MAP_DRAW_COMMON_INCLUDED

float3 NmdNormalizeSafe(float3 value)
{
    float lengthSquared = dot(value, value);
    return lengthSquared > 1e-10 && all(abs(value) < 1e20)
        ? value * rsqrt(lengthSquared)
        : float3(0.0, 0.0, 1.0);
}

float3 NmdDecodeNormal(float3 encoded, float directXNegativeY)
{
    float3 normal = encoded * 2.0 - 1.0;
    normal.y = lerp(normal.y, -normal.y, saturate(directXNegativeY));
    return NmdNormalizeSafe(normal);
}

float3 NmdEncodeNormal(float3 normal, float directXNegativeY)
{
    normal = NmdNormalizeSafe(normal);
    normal.y = lerp(normal.y, -normal.y, saturate(directXNegativeY));
    return normal * 0.5 + 0.5;
}

// Reoriented Normal Mapping: a flat base leaves the detail unchanged while
// retaining substantially more detail than linear normal interpolation.
float3 NmdBlendRnm(float3 baseNormal, float3 detailNormal)
{
    baseNormal = NmdNormalizeSafe(baseNormal);
    detailNormal = NmdNormalizeSafe(detailNormal);
    float3 t = baseNormal + float3(0.0, 0.0, 1.0);
    float3 u = detailNormal * float3(-1.0, -1.0, 1.0);
    return NmdNormalizeSafe(t * (dot(t, u) / max(t.z, 1e-5)) - u);
}

float3 NmdHeightNormal(
    Texture2D heightTexture,
    SamplerState heightSampler,
    float2 uv,
    float2 texelSize,
    float strength)
{
    float left = heightTexture.SampleLevel(heightSampler, uv - float2(texelSize.x, 0.0), 0).r;
    float right = heightTexture.SampleLevel(heightSampler, uv + float2(texelSize.x, 0.0), 0).r;
    float down = heightTexture.SampleLevel(heightSampler, uv - float2(0.0, texelSize.y), 0).r;
    float up = heightTexture.SampleLevel(heightSampler, uv + float2(0.0, texelSize.y), 0).r;
    float2 gradient = float2(right - left, up - down) * 0.5 * strength;
    return NmdNormalizeSafe(float3(-gradient.x, -gradient.y, 1.0));
}

float2 NmdSphereUvFromViewNormal(float3 viewNormal)
{
    return NmdNormalizeSafe(viewNormal).xy * 0.5 + 0.5;
}

float3 NmdApplySphereTexture(float3 baseColor, float3 sphereColor, float sphereMode, float strength)
{
    float3 multiplied = baseColor * lerp(1.0.xxx, sphereColor, saturate(strength));
    float3 added = baseColor + sphereColor * max(strength, 0.0);
    return sphereMode < 0.5 ? baseColor : sphereMode < 1.5 ? multiplied : added;
}

#endif
