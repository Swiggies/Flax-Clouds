#include "./Flax/Common.hlsl"
#include "Content/noise.hlsl"

META_CB_BEGIN(0, ComputeData)
float4 ChannelMask;
uint cellsA, cellsB, cellsC;
uint imgSize;
float persistence;
META_CB_END

StructuredBuffer<float3> pointsA : register(t3);
StructuredBuffer<float3> pointsB : register(t4);
StructuredBuffer<float3> pointsC : register(t5);

RWTexture3D<float4> Result : register(u0);

static const int3 offsets[] =
{
    // centre
    int3(0,0,0),
    // front face
    int3(0,0,1),
    int3(-1,1,1),
    int3(-1,0,1),
    int3(-1,-1,1),
    int3(0,1,1),
    int3(0,-1,1),
    int3(1,1,1),
    int3(1,0,1),
    int3(1,-1,1),
    // back face
    int3(0,0,-1),
    int3(-1,1,-1),
    int3(-1,0,-1),
    int3(-1,-1,-1),
    int3(0,1,-1),
    int3(0,-1,-1),
    int3(1,1,-1),
    int3(1,0,-1),
    int3(1,-1,-1),
    // ring around centre
    int3(-1,1,0),
    int3(-1,0,0),
    int3(-1,-1,0),
    int3(0,1,0),
    int3(0,-1,0),
    int3(1,1,0),
    int3(1,0,0),
    int3(1,-1,0)
};

float maxComponent(float3 vec) {
    return max(vec.x, max(vec.y, vec.z));
}

float minComponent(float3 vec) {
    return min(vec.x, min(vec.y, vec.z));
}

float worley(float3 currentPos, float divisions, StructuredBuffer<float3> points)
{
    float dist = imgSize;
    uint cellNum = divisions;
    int3 currentCell = floor((currentPos / float(imgSize)) * float(cellNum));
    int currCellIndex = (currentCell.x + cellNum * (currentCell.y + currentCell.z * cellNum));

    for (uint i = 0; i < 27; i++)
    {
        float3 offset = float3(0, 0, 0);
        int3 adjCell = currentCell + offsets[i];
        if (adjCell.x == cellNum)
        {
            adjCell.x = 0;
            offset.x += imgSize;
        }
        if (adjCell.y == cellNum)
        {
            adjCell.y = 0;
            offset.y += imgSize;
        }
        if (adjCell.z == cellNum)
        {
            adjCell.z = 0;
            offset.z += imgSize;
        }
        if (adjCell.x < 0)
        {
            adjCell.x = cellNum - 1;
            offset.x -= imgSize;
        }
        if (adjCell.y < 0)
        {
            adjCell.y = cellNum - 1;
            offset.y -= imgSize;
        }
        if (adjCell.z < 0)
        {
            adjCell.z = cellNum - 1;
            offset.z -= imgSize;
        }
        int adjCellIndex = adjCell.x + cellNum * (adjCell.y + cellNum * adjCell.z);
        float3 adjPos = points[adjCellIndex] + offset;
        dist = min(dist, distance(currentPos, adjPos) / imgSize);
    }
    dist *= cellNum;
    return dist;
}

META_CS(true, FEATURE_LEVEL_SM5)
[numthreads(8,8,8)]
void CS_Worley3D(uint3 groupID : SV_DispatchThreadID)
{
    float3 currentPos = groupID;

    float layerA = worley(currentPos, cellsA, pointsA);
    float layerB = worley(currentPos, cellsB, pointsB);
    float layerC = worley(currentPos, cellsC, pointsC);

    float noiseSum = layerA + (layerB * persistence) + (layerC * persistence * persistence);
    float maxVal = 1 + (persistence) + (persistence * persistence);

    noiseSum /= maxVal;
    noiseSum = 1 - noiseSum;

    // float4 newColor = float4(noiseSum * ChannelMask.x, noiseSum * ChannelMask.y, noiseSum * ChannelMask.z, noiseSum * ChannelMask.w);
    float3 index = groupID;
    Result[index.xyz] = Result[index.xyz] * (1-ChannelMask) + noiseSum * ChannelMask;
}

// Fragment Shader start
#define MAX_STEPS 100
#define MAX_DIST 100
#define SURF_DIST 0.01

#define LCG(k) k = (65 * k) % 1021
#define lr(k) float(k)/1021.

META_CB_BEGIN(1, RenderData)
float4x4 InvViewMatrix;
float4x4 WorldMatrix;
float4x4 CamToWorld;
float4x4 InvViewProjMatrix;
float4 ViewInfo;
float3 CameraPos;
float Time;
float3 CameraDir;
float buffer0;
float3 SunDir;
float buffer1;
float2 ProjectionAB;
float2 ScreenSize;
META_CB_END

// Texture3D<float4> _NoiseTex;
// SamplerState sampler_NoiseTex;
// Texture3D<float4> _DetailNoiseTex;
// SamplerState sampler_DetailNoiseTex;

META_CB_BEGIN(2, CloudParams)
float4 PhaseParams;
float4 ShapeNoiseWeights;
float4 CloudColor;
float3 DetailNoiseWeights;
float DetailNoiseWeight;
float3 BoundsMin;
float CloudScale;
float3 BoundsMax;
float DetailCloudScale;
float3 CloudOffset;
float buffer3;
float2 EdgeFade;
float DensityThreshold;
float DensityMultiplier;
float LightAbsorbtion;
float DarknessThreshold;
float LightAbsorptionThroughCloud;
int Steps;
int LightSteps;
float RayOffsetStrength;
META_CB_END

Texture2D Input : register(t0);
Texture2D Depth : register(t1);
Texture3D<float4> Cloud : register(t2);
Texture3D<float4> DetailCloud : register(t3);
Texture2D<float> BlueNoise : register(t4);

int permp(int i1, int i2)
{
   int t = (i1 + i2) & 255;

   return ((112 * t + 153) * t + 151) & 255;
}

float sdfSphere(float3 p, float3 c, float r)
{
   return distance(p, c) - r;
}

float remap(float v, float minOld, float maxOld, float minNew, float maxNew)
{
    return minNew + (v-minOld) * (maxNew - minNew) / (maxOld-minOld);
}

// float Raymarch(float3 position, float3 direction)
// {
//    for (int i = 0; i < MAX_STEPS; i++)
//    {
//        float distance = GetDist(position);
//        if (distance < SURF_DIST)
//            return i / (float)MAX_STEPS;

//        position += distance * direction;
//    }

//    return 0;
// }

// Henyey-Greenstein
float hg(float a, float g) {
   float g2 = g * g;
   return (1 - g2) / (4 * 3.1415 * pow(1 + g2 - 2 * g * (a), 1.5));
}

float phase(float a) {
   float blend = 0.5;
   float hgBlend = hg(a, PhaseParams.x) * (1 - blend) + hg(a, - PhaseParams.y) * blend;
   return PhaseParams.z + hgBlend * PhaseParams.w;
}

// float SampleDensity(float3 position, float3 entry) {
//    Sample 1
//    float3 uvw1 = position * _CloudScale * 0.01 + _CloudOffset * 0.1;
//    float shape = -_NoiseTex.SampleLevel(sampler_NoiseTex, uvw1, 0);

//    Sample 2
//    float3 uvw2 = position * _DetailCloudScale * 0.0001 + _CloudOffset * 0.1;
//    shape -= _DetailNoiseTex.SampleLevel(sampler_DetailNoiseTex, uvw2, 0);

//    float density = max(0, shape - _DensityThreshold) * _DensityMultiplier;
//    return 1;
// }

float2 RayBoxDst(float3 boundsMin, float3 boundsMax, float3 rayOrigin, float3 rayDir)
{
    float3 t0 = (boundsMin - rayOrigin) / rayDir;
    float3 t1 = (boundsMax - rayOrigin) / rayDir;
    float3 tMin = min(t0, t1);
    float3 tMax = max(t0, t1);

    float dstA = max(max(tMin.x, tMin.y), tMin.z);
    float dstB = min(tMax.x, min(tMax.y, tMax.z));

    float dstToBox = max(0, dstA);
    float dstInsideBox = max(0, dstB - dstToBox);
    return float2(dstToBox, dstInsideBox);
}

float SampleDensity(float3 position, float3 entry)
{
    const float baseScale = 1/1000.0;
    float3 size = BoundsMax - BoundsMin;
    float3 boundsCenter = (BoundsMin + BoundsMax) * 0.5;

    const float edgeFadeDst = EdgeFade.x;
    float dstFromEdgeX = min(edgeFadeDst, min(position.x - BoundsMin.x, BoundsMax.x - position.x));
    float dstFromEdgeZ = min(edgeFadeDst, min(position.z - BoundsMin.z, BoundsMax.z - position.z));
    float edgeWeight = min(dstFromEdgeZ, dstFromEdgeX) / edgeFadeDst;

    float gMin = .2;
    float gMax = .7;
    float heightPercent = (position.y - BoundsMin.y) / size.y;
    float heightGradient = saturate(remap(heightPercent, 0.0, gMin, 0, 1)) * saturate(remap(heightPercent, 1, gMax, 0, 1));
    heightGradient *= edgeWeight;

    float3 uvw = (position * baseScale) + CloudOffset;

    // float4 shape = 1 - Cloud.SampleLevel(SamplerLinearWrap, uvw, 0);
    // float4 density = max(0, shape - DensityThreshold) * DensityMultiplier;

    // Calculate base shape density
    float4 shapeNoise = Cloud.SampleLevel(SamplerLinearWrap, uvw * CloudScale, 0);
    float4 normalizedShapeWeights = ShapeNoiseWeights / dot(ShapeNoiseWeights, 1);
    float shapeFBM = dot(shapeNoise, normalizedShapeWeights) * heightGradient;
    float baseShapeDensity = shapeFBM + DensityThreshold * .1;

    // Save sampling from detail tex if shape density <= 0
    if (baseShapeDensity > 0.01) {
        // Sample detail noise
        float3 detailSamplePos = uvw * DetailCloudScale;
        float4 detailNoise = DetailCloud.SampleLevel(SamplerLinearWrap, detailSamplePos, 0);
        float3 normalizedDetailWeights = DetailNoiseWeights / dot(DetailNoiseWeights, 1);
        float detailFBM = dot(detailNoise, normalizedDetailWeights);

        // Subtract detail noise from base shape (weighted by inverse density so that edges get eroded more than centre)
        float oneMinusShape = 1 - shapeFBM;
        float detailErodeWeight = oneMinusShape * oneMinusShape * oneMinusShape;
        float cloudDensity = baseShapeDensity - (1-detailFBM) * detailErodeWeight * DetailNoiseWeight;
    
        return cloudDensity * DensityMultiplier * 0.1;
    }
    return 0;

}

float LightMarch(float3 position, float3 entry)
{
   float3 dirToLight = SunDir.xyz;
   float dstInsideBox = RayBoxDst(BoundsMin, BoundsMax, position, 1.0 / dirToLight).y;
   float stepSize = dstInsideBox / LightSteps;
   float totalDensity = 0;
   for (int step = 0; step < LightSteps; step++) {
       position += dirToLight * stepSize;
       totalDensity += max(0, SampleDensity(position, entry));
   }

   float transmittance = exp(-totalDensity * LightAbsorbtion);
   return DarknessThreshold + transmittance * (1 - DarknessThreshold);
}

// Converts z-buffer depth to linear view-space depth
float LinearDepth(in float zBufferDepth)
{
   return ProjectionAB.y / (zBufferDepth - ProjectionAB.x);
}

// Gets world space position at given pixel coordinate with given device depth
float3 GetWorldPos(float2 uv, float deviceDepth)
{
	float4 clipPos = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), deviceDepth, 1.0);
	float4 wsPos = mul(clipPos, InvViewProjMatrix);
	return wsPos.xyz / wsPos.w;
}

float LinearizeDepth(float4 depth){
   return ViewInfo.w / (((float)depth.x).x - ViewInfo.z);
}

float2 squareUV(float2 uv) {
    float width =  ScreenSize.x;
    float height = ScreenSize.y;
    //float minDim = min(width, height);
    float scale = 1000;
    float x = uv.x * width;
    float y = uv.y * height;
    return float2 (x/scale, y/scale);
}

META_PS(true, FEATURE_LEVEL_SM5)
float4 PS_Fullscreen(Quad_VS2PS i) : SV_Target0
{
    float2 uv = i.TexCoord;
    float4 depth = Depth.Sample(SamplerLinearWrap, uv);
    float d = LinearizeDepth(depth);
    float3 worldPos = GetWorldPos(uv, depth);
    float3 main = Input.SampleLevel(SamplerLinearClamp, uv, 0).rgb;
    float3 startPos = CameraPos;
    float3 rayVector = worldPos - startPos;
    float3 rayDir = normalize(rayVector);
    float rayLength = length(rayVector);

    float2 boxInfo = RayBoxDst(BoundsMin, BoundsMax, startPos, rayDir);
    float4 output = float4(main, 1);

    float3 entry = startPos.xyz + rayDir.xyz * boxInfo.x;

    float randomOffset = BlueNoise.SampleLevel(SamplerLinearWrap, squareUV(uv*3 + Time), 0);
    randomOffset *= RayOffsetStrength;

    float distTravelled = randomOffset;
    float stepSize = boxInfo.y / Steps;
    float distLimit = boxInfo.y;

    float cosAngle = dot(rayDir.xyz, SunDir.xyz);
    float phaseVal = phase(cosAngle);

    float lightEnergy = 0;
    float transmittance = 1;
    float3 rayPos = startPos;

    bool hasHit = false;

    while (distTravelled < distLimit)
    {
        // float3 rayPos = startPos + rayDir * (boxInfo.x + distTravelled);
        rayPos = entry + rayDir * distTravelled;

        float density = SampleDensity(rayPos, entry);

        if (density > 0) {

            if (!hasHit)
            {
                hasHit = true;
                stepSize *= 0.25;
                distTravelled -= (stepSize * 3.0);
            }

            float lightTransmittance = LightMarch(rayPos, entry);
            lightEnergy += density * stepSize * transmittance * lightTransmittance * phaseVal;
            transmittance *= exp(-density * stepSize * LightAbsorptionThroughCloud);

            if (transmittance < 0.01) break;
        }


        distTravelled += stepSize;
    }

    float3 cloudCol = lightEnergy * CloudColor;
    float3 col = main * transmittance + cloudCol;

    output = float4(col, 1);
    output = float4(lerp(main.rgb, col.rgb, d), 1);
    return output;
}

