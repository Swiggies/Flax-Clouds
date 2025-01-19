#pragma once

#include "Engine/Scripting/Script.h"

class GPUTexture;

API_CLASS() class GAME_API CloudDebug : public Script
{
API_AUTO_SERIALIZATION();
DECLARE_SCRIPTING_TYPE(CloudDebug);


    // [Script]
public:
    void DebugTexture3D(GPUTexture* texture);
};
