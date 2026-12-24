#ifndef TOYS_PLAYER_ICE_SLIDE_WARP
#define TOYS_PLAYER_ICE_SLIDE_WARP

float4 _IceSlidePose;
float4 _IceSlideUv;
float4 _IceSlidePivot;

float IceInfluence(float2 samplePosition, float2 center, float2 radius)
{
    float2 q = (samplePosition - center) / radius;
    return exp(-dot(q, q));
}

float2 IceSlideUv(float2 uv)
{
    float strength = _IceSlidePose.x;
    float2 samplePosition = (uv - _IceSlideUv.xy) / _IceSlideUv.zw;
    samplePosition = _IceSlidePivot.xy + (samplePosition - _IceSlidePivot.xy) * (1.0 + 0.08 * strength);
    float balance = _IceSlidePose.y;
    float2 facing = _IceSlidePose.zw;
    float upper = smoothstep(0.23, 0.66, samplePosition.y);
    float left = IceInfluence(samplePosition, float2(0.375, 0.30), float2(0.095, 0.105));
    float right = IceInfluence(samplePosition, float2(0.625, 0.30), float2(0.095, 0.105));
    float footL = IceInfluence(samplePosition, float2(0.425, 0.17), float2(0.090, 0.055));
    float footR = IceInfluence(samplePosition, float2(0.575, 0.17), float2(0.090, 0.055));
    float profile = 1.0 - 0.38 * abs(facing.x);
    float2 shift;
    shift.x = upper * (0.014 * balance - 0.014 * facing.x)
        + profile * (0.041 * (right - left) + 0.015 * (footR - footL));
    shift.y = upper * (-0.024 - 0.008 * facing.y)
        + 0.027 * (left + right) + 0.011 * balance * (right - left);
    samplePosition -= strength * shift;
    clip(min(min(samplePosition.x, samplePosition.y), min(1.0-samplePosition.x, 1.0-samplePosition.y)));
    return _IceSlideUv.xy + samplePosition * _IceSlideUv.zw;
}
#endif
