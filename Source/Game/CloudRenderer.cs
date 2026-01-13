using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FlaxEditor;
using FlaxEngine;
using FlaxEngine.GUI;
using FlaxEngine.Tools;
using static Game.CloudRenderer;

namespace Game
{
    [StructLayout(LayoutKind.Sequential)]
    public struct ComputeData
    {
        [HideInEditor] public Float4 ChannelMask;
        public uint cellsA, cellsB, cellsC;
        [HideInEditor] public uint imgSize;
        [Range(0.0f, 1.0f)]public float persistence;
    }

    public class CloudData
    {
        [HideInEditor]public GPUTexture cloudTexture;
        [HideInEditor]public GPUBuffer pointsABuffer;
        [HideInEditor]public GPUBuffer pointsBBuffer;
        [HideInEditor]public GPUBuffer pointsCBuffer;
        [Limit(8, 512, 8*2)]
        public uint Resoultion = 8;

        public ComputeData[] ComputeData = new Game.ComputeData[4];

        public void Cleanup()
        {
            cloudTexture?.ReleaseGPU();
            pointsABuffer?.ReleaseGPU();
            pointsBBuffer?.ReleaseGPU();
            pointsCBuffer?.ReleaseGPU();

            GPUTexture.Destroy(ref cloudTexture);
            GPUBuffer.Destroy(ref pointsABuffer);
            GPUBuffer.Destroy(ref pointsBBuffer);
            GPUBuffer.Destroy(ref pointsCBuffer);
        }
    }

    /// <summary>
    /// CloudRenderer Script.
    /// </summary>
    public class CloudRenderer : PostProcessEffect
    {
        private GPUPipelineState _psFullscreen;
        private Shader _shader;
        public bool generateNoise = false;
        public Actor Sun;
        public BoxCollider CloudBounds;
        [Header("Cloud Settings")]
        [Range(0,100)]
        public int Steps;
        public Float4 PhaseParams;
        [Limit(0, 1, sliderSpeed: 0.01f)]
        public Float4 ShapeNoiseWeights;
        [Limit(0, 1, sliderSpeed: 0.01f)]
        public Float3 DetailNoiseWeights;
        public Float3 CloudOffset;
        [Range(0, 0.01f)]
        public float CloudScale;
        [Limit(0, sliderSpeed:0.01f)]
        public float DetailCloudScale;
        [Limit(-10, sliderSpeed: 0.05f)]
        public float DensityThreshold;
        [Range(-1, 1)]
        public float DensityMultiplier;
        public float LightAbsorbtion;
        public float DarknessThreshold;
        public float LightAbsorptionThroughCloud;
        public int LightSteps;
        public float DetailNoiseWeight;
        public Float2 EdgeFade;
        public float RayOffsetStrength;
        public Texture BlueNoiseTexture;
        public Color CloudColor;

        public CloudData[] CloudsData = new CloudData[2];

        public Shader Shader
        {
            get => _shader;
            set
            {
                if (_shader != value)
                {
                    _shader = value;
                    ReleaseShader();
                }
            }
        }



        [StructLayout(LayoutKind.Sequential)]
        struct RenderData
        {
            public Matrix InvViewMatrix;
            public Matrix WorldMatrix;
            public Matrix CamToWorld;
            public Matrix InvViewProjMatrix;
            public Float4 ViewInfo;
            public Float3 CameraPos;
            public float Time;
            public Float3 CameraDir;
            public float buffer0;
            public Float3 SunDir;
            public float buffer1;
            public Float2 ProjectionAB;
            public Float2 ScreenSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct CloudParams
        {
            public Float4 PhaseParams;
            public Float4 ShapeNoiseWeights;
            public Float4 CloudColor;
            public Float3 DetailNoiseWeights;
            public float DetailNoiseWeight;
            public Float3 BoundsMin;
            public float CloudScale;
            public Float3 BoundsMax;
            public float DetailCloudScale;
            public Float3 CloudOffset;
            public float buffer3;
            public Float2 EdgeFade;
            public float DensityThreshold;
            public float DensityMultiplier;
            public float LightAbsorbtion;
            public float DarknessThreshold;
            public float LightAbsorptionThroughCloud;
            public int Steps;
            public int LightSteps;
            public float RayOffsetStrength;
        }

        public override void OnEnable()
        {
#if FLAX_EDITOR
            // Register for asset reloading event and dispose resources that use shader
            Content.AssetReloading += OnAssetReloading;
#endif

            // Register postFx to game view
            MainRenderTask.Instance.AddCustomPostFx(this);
        }

#if FLAX_EDITOR
        private void OnAssetReloading(Asset asset)
        {
            // Shader will be hot-reloaded
            if (asset == Shader)
                ReleaseShader();
        }
#endif

        public override void OnDisable()
        {
            // Remember to unregister from events and release created resources (it's gamedev, not webdev)
            MainRenderTask.Instance.RemoveCustomPostFx(this);
#if FLAX_EDITOR
            Content.AssetReloading -= OnAssetReloading;
#endif
            ReleaseShader();
        }

        private void ReleaseShader()
        {
            // Release resources using shader
            Destroy(ref _psFullscreen);
        }

        public override bool CanRender()
        {
            return base.CanRender() && Shader && Shader.IsLoaded;
        }

        public static void GenerateWorleyPoints(ref Float3[] points, int divisions, int imgSize)
        {
            // Setting positions for the worley
            for (int x = 0; x < divisions; x++)
            {
                for (int y = 0; y < divisions; y++)
                {
                    for (int z = 0; z < divisions; z++)
                    {
                        Random r = new Random();
                        int randX = r.Next((x * imgSize) / divisions, ((x + 1) * imgSize) / divisions);
                        int randY = r.Next((y * imgSize) / divisions, ((y + 1) * imgSize) / divisions);
                        int randZ = r.Next((z * imgSize) / divisions, (z + 1) * imgSize / divisions);
                        points[To1D(x, y, z, divisions)] = new Vector3(randX, randY, randZ);
                    }
                }
            }
        }

        public static int To1D(int x, int y, int z, int cellNum)
        {
            return (z * cellNum * cellNum) + (y * cellNum) + x;
        }

        public override unsafe void Render(GPUContext context, ref RenderContext renderContext, GPUTexture input, GPUTexture output)
        {
            // Here we perform custom rendering on top of the in-build drawing
            Profiler.BeginEventGPU("Volumetric Clouds");
            // Setup missing resources
            if (!_psFullscreen)
            {
                _psFullscreen = new GPUPipelineState();
                var desc = GPUPipelineState.Description.DefaultFullscreenTriangle;
                desc.PS = Shader.GPU.GetPS("PS_Fullscreen");
                _psFullscreen.Init(ref desc);
            }


            // Set constant buffer data (memory copy is used under the hood to copy raw data from CPU to GPU memory)
            if (generateNoise)
            {
                for (int y = 0; y < 2; y++)
                {
                    var cb = Shader.GPU.GetCB(0);
                    if (cb != IntPtr.Zero)
                    {
                        CloudsData[y].Cleanup();

                        Debug.Log(CloudsData[y].Resoultion);

                        var texDesc = GPUTextureDescription.New3D(Vector3.One * CloudsData[y].Resoultion, PixelFormat.R16G16B16A16_Float, GPUTextureFlags.UnorderedAccess | GPUTextureFlags.ShaderResource);
                        CloudsData[y].cloudTexture = new GPUTexture();
                        CloudsData[y].cloudTexture.Name = $"Cloud Texture {y}";
                        CloudsData[y].cloudTexture.Init(ref texDesc);

                        CloudsData[y].pointsABuffer = GPUDevice.Instance.CreateBuffer($"Points A {y}");
                        CloudsData[y].pointsBBuffer = GPUDevice.Instance.CreateBuffer($"Points B {y}");
                        CloudsData[y].pointsCBuffer = GPUDevice.Instance.CreateBuffer($"Points C {y}");

                        Debug.Log(y);
                        for (int x = 0; x < 4; x++)
                        {
                            Debug.Log(x);
                            ComputeData computeData = CloudsData[y].ComputeData[x];
                            computeData.imgSize = CloudsData[y].Resoultion;

                            if (x == 0)
                                computeData.ChannelMask = new Float4(1,0,0,0);
                            else if (x == 1)
                                computeData.ChannelMask = new Float4(0, 1, 0, 0);
                            else if (x == 2)
                                computeData.ChannelMask = new Float4(0, 0, 1, 0);
                            else if (x == 3)
                                computeData.ChannelMask = new Float4(0, 0, 0, 1);

                            Float3[] pointsA = new Float3[computeData.cellsA * computeData.cellsA * computeData.cellsA];
                            GenerateWorleyPoints(ref pointsA, (int)computeData.cellsA, (int)computeData.imgSize);
                            Float3[] pointsB = new Float3[computeData.cellsB * computeData.cellsB * computeData.cellsB];
                            GenerateWorleyPoints(ref pointsB, (int)computeData.cellsB, (int)computeData.imgSize);
                            Float3[] pointsC = new Float3[computeData.cellsC * computeData.cellsC * computeData.cellsC];
                            GenerateWorleyPoints(ref pointsC, (int)computeData.cellsC, (int)computeData.imgSize);
                       
                            GPUBufferDescription Adesc = GPUBufferDescription.Buffer(pointsA.Length * sizeof(float) * 3, GPUBufferFlags.Structured | GPUBufferFlags.ShaderResource, PixelFormat.R32G32B32_Float, 0, sizeof(float) * 3);
                            CloudsData[y].pointsABuffer.Init(ref Adesc);
                            fixed (Float3* ptr = pointsA)
                            {
                                context.UpdateBuffer(CloudsData[y].pointsABuffer, new IntPtr(ptr), (uint)(sizeof(float) * 3 * pointsA.Length));
                            }

                            GPUBufferDescription Bdesc = GPUBufferDescription.Buffer(pointsB.Length * sizeof(float) * 3, GPUBufferFlags.Structured | GPUBufferFlags.ShaderResource, PixelFormat.R32G32B32_Float, 0, sizeof(float) * 3);
                            CloudsData[y].pointsBBuffer.Init(ref Bdesc);
                            fixed (Float3* ptr = pointsB)
                            {
                                context.UpdateBuffer(CloudsData[y].pointsBBuffer, new IntPtr(ptr), (uint)(sizeof(float) * 3 * pointsB.Length));
                            }

                            GPUBufferDescription Cdesc = GPUBufferDescription.Buffer(pointsC.Length * sizeof(float) * 3, GPUBufferFlags.Structured | GPUBufferFlags.ShaderResource, PixelFormat.R32G32B32_Float, 0, sizeof(float) * 3);
                            CloudsData[y].pointsCBuffer.Init(ref Cdesc);
                            fixed (Float3* ptr = pointsC)
                            {
                                context.UpdateBuffer(CloudsData[y].pointsCBuffer, new IntPtr(ptr), (uint)(sizeof(float) * 3 * pointsC.Length));
                            }

                            uint numThreadGroups = (uint)Mathf.CeilToInt(computeData.imgSize / 8.0f);

                            var csWorley = Shader.GPU.GetCS("CS_Worley3D");

                            context.UpdateCB(cb, new IntPtr(&computeData));
                            context.BindCB(0, cb);
                            if (CloudsData[y].cloudTexture.IsAllocated)
                                context.BindUA(0, CloudsData[y].cloudTexture.ViewVolume());
                            context.BindSR(3, CloudsData[y].pointsABuffer.View());
                            context.BindSR(4, CloudsData[y].pointsBBuffer.View());
                            context.BindSR(5, CloudsData[y].pointsCBuffer.View());
                            context.Dispatch(csWorley, numThreadGroups, numThreadGroups, numThreadGroups);
                        }
                        context.ResetUA();
                        context.ResetSR();
                    }
                }
                generateNoise = false;
            }

            var cb1 = Shader.GPU.GetCB(1);
            if (cb1 != IntPtr.Zero)
            {
                RenderData renderData;
                Camera cam = renderContext.Task.Camera;

                Matrix v, p, ivp = Matrix.Default;
                Viewport viewport = cam.Viewport;
                cam.GetMatrices(out v, out p, ref viewport);
                Matrix.Multiply(ref v, ref p, out ivp);
                ivp.Invert();
                Matrix.Transpose(ref renderContext.View.IVP, out renderData.InvViewProjMatrix);
                p.Invert();
                Matrix.Transpose(ref renderContext.View.IV, out renderData.InvViewMatrix);
                renderData.WorldMatrix = cam.WorldToLocalMatrix;
                renderData.CamToWorld = cam.LocalToWorldMatrix;
                renderData.ViewInfo = renderContext.View.ViewInfo;
                renderData.SunDir = Sun != null ? -Sun.Direction : Vector3.One;
                renderData.CameraPos = cam.Position;
                renderData.CameraDir = cam.Direction;
                renderData.ProjectionAB = new Float2(cam.NearPlane, cam.FarPlane);
                renderData.Time = Time.TimeSinceStartup;
                renderData.ScreenSize = Screen.Size;

                context.UpdateCB(cb1, new IntPtr(&renderData));
            }

            var cb2 = Shader.GPU.GetCB(2);
            if (cb2 != IntPtr.Zero)
            {
                CloudParams cloudParams;
                cloudParams.BoundsMin = CloudBounds.Position - CloudBounds.Size / 2;
                cloudParams.BoundsMax = CloudBounds.Position + CloudBounds.Size / 2;
                cloudParams.Steps = Steps;
                cloudParams.PhaseParams = PhaseParams;
                cloudParams.DarknessThreshold = DarknessThreshold;
                cloudParams.DensityMultiplier = DensityMultiplier;
                cloudParams.LightSteps = LightSteps;
                cloudParams.CloudOffset = CloudOffset;
                cloudParams.CloudScale = CloudScale;
                cloudParams.DetailCloudScale = DetailCloudScale;
                cloudParams.LightAbsorbtion = LightAbsorbtion;
                cloudParams.LightAbsorptionThroughCloud = LightAbsorptionThroughCloud;
                cloudParams.DensityThreshold = DensityThreshold;
                cloudParams.EdgeFade = EdgeFade;
                cloudParams.ShapeNoiseWeights = ShapeNoiseWeights;
                cloudParams.DetailNoiseWeights = DetailNoiseWeights;
                cloudParams.DetailNoiseWeight = DetailNoiseWeight;
                cloudParams.RayOffsetStrength = RayOffsetStrength;
                cloudParams.CloudColor = CloudColor;
                context.UpdateCB(cb2, new IntPtr(&cloudParams));
            }

            // Draw fullscreen triangle using custom Pixel Shader
            context.BindCB(1, cb1);
            context.BindCB(2, cb2);
            context.BindSR(0, input);
            context.BindSR(1, renderContext.Buffers.DepthBuffer);
            if (CloudsData[0].cloudTexture != null)
                context.BindSR(2, CloudsData[0].cloudTexture.ViewVolume());
            if (CloudsData[1].cloudTexture != null)
                context.BindSR(3, CloudsData[1].cloudTexture.ViewVolume());
            context.BindSR(4, BlueNoiseTexture.Texture.View());
            context.SetState(_psFullscreen);
            context.SetRenderTarget(output.View());
            context.DrawFullscreenTriangle();
            Profiler.EndEventGPU();
        }
    }
}