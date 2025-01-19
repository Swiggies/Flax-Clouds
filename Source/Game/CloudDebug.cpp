#include "CloudDebug.h"
#include "Engine/Graphics/Textures/GPUTexture.h"
#include "Engine/Graphics/Textures/TextureData.h"
//#include "Engine/Graphics/Textures/Texture.h"

CloudDebug::CloudDebug(const SpawnParams& params)
    : Script(params)
{
    // Enable ticking OnUpdate function
    _tickUpdate = true;
}

void CloudDebug::DebugTexture3D(GPUTexture* texture)
{

}
