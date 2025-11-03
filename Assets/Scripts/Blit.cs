using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Cyan
{
    [System.Serializable]
    public class Blit : ScriptableRendererFeature
    {
        [System.Serializable]
        public class BlitSettings
        {
            public RenderPassEvent Event = RenderPassEvent.AfterRenderingOpaques;

            public Material blitMaterial = null;
            public int blitMaterialPassIndex = 0;
            public bool setInverseViewMatrix = false;
            public bool requireDepthNormals = false;

            public Target srcType = Target.CameraColor;
            public string srcTextureId = "_CameraColorTexture";
            public RenderTexture srcTextureObject;

            public Target dstType = Target.CameraColor;
            public string dstTextureId = "_BlitPassTexture";
            public RenderTexture dstTextureObject;

            public bool overrideGraphicsFormat = false;
            public UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat;
        }

        public enum Target
        {
            CameraColor,
            TextureID,
            RenderTextureObject
        }

        public BlitSettings settings = new BlitSettings();
        private BlitPass blitPass;

        public override void Create()
        {
            var passIndex = settings.blitMaterial != null ? settings.blitMaterial.passCount - 1 : 1;
            settings.blitMaterialPassIndex = Mathf.Clamp(settings.blitMaterialPassIndex, -1, passIndex);
            blitPass = new BlitPass(settings.Event, settings, name);

            if (settings.graphicsFormat == UnityEngine.Experimental.Rendering.GraphicsFormat.None)
            {
                settings.graphicsFormat = SystemInfo.GetGraphicsFormat(UnityEngine.Experimental.Rendering.DefaultFormat.LDR);
            }
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (settings.blitMaterial == null)
            {
                Debug.LogWarningFormat("Missing Blit Material. {0} blit pass will not execute.", GetType().Name);
                return;
            }

            blitPass.Setup(renderer);
            renderer.EnqueuePass(blitPass);
        }

        public class BlitPass : ScriptableRenderPass
        {
            private readonly BlitSettings settings;
            private readonly string profilerTag;
            private Material blitMaterial;
            private FilterMode filterMode = FilterMode.Bilinear;

            private RenderTargetIdentifier source;
            private RenderTargetIdentifier destination;

            private int tempColorId = Shader.PropertyToID("_TempColorTexture");
            private int tempDestId = -1;

            public BlitPass(RenderPassEvent renderPassEvent, BlitSettings settings, string tag)
            {
                this.renderPassEvent = renderPassEvent;
                this.settings = settings;
                this.blitMaterial = settings.blitMaterial;
                this.profilerTag = tag;
            }

            public void Setup(ScriptableRenderer renderer)
            {
                if (settings.requireDepthNormals)
                    ConfigureInput(ScriptableRenderPassInput.Normal);
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                var renderer = renderingData.cameraData.renderer;
                CommandBuffer cmd = CommandBufferPool.Get(profilerTag);
                RenderTextureDescriptor opaqueDesc = renderingData.cameraData.cameraTargetDescriptor;
                opaqueDesc.depthBufferBits = 0;

                // --- Source setup ---
                switch (settings.srcType)
                {
                    case Target.CameraColor:
                        source = renderer.cameraColorTargetHandle.nameID;
                        break;
                    case Target.TextureID:
                        source = new RenderTargetIdentifier(settings.srcTextureId);
                        break;
                    case Target.RenderTextureObject:
                        source = new RenderTargetIdentifier(settings.srcTextureObject);
                        break;
                }

                switch (settings.dstType)
                {
                    case Target.CameraColor:
                        destination = renderer.cameraColorTargetHandle.nameID;
                        break;
                    case Target.TextureID:
                        destination = new RenderTargetIdentifier(settings.dstTextureId);
                        break;
                    case Target.RenderTextureObject:
                        destination = new RenderTargetIdentifier(settings.dstTextureObject);
                        break;
                }


                if (settings.setInverseViewMatrix)
                {
                    Shader.SetGlobalMatrix("_InverseView", renderingData.cameraData.camera.cameraToWorldMatrix);
                }

                // If writing to a texture, allocate temporary RT
                if (settings.dstType == Target.TextureID)
                {
                    if (settings.overrideGraphicsFormat)
                        opaqueDesc.graphicsFormat = settings.graphicsFormat;

                    tempDestId = Shader.PropertyToID(settings.dstTextureId);
                    cmd.GetTemporaryRT(tempDestId, opaqueDesc, filterMode);
                }

                // --- Blit logic ---
                if (source == destination ||
                    (settings.srcType == settings.dstType && settings.srcType == Target.CameraColor))
                {
                    cmd.GetTemporaryRT(tempColorId, opaqueDesc, filterMode);
                    cmd.Blit(source, tempColorId, blitMaterial, settings.blitMaterialPassIndex);
                    cmd.Blit(tempColorId, destination);
                }
                else
                {
                    cmd.Blit(source, destination, blitMaterial, settings.blitMaterialPassIndex);
                }

                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }

            public override void FrameCleanup(CommandBuffer cmd)
            {
                if (settings.dstType == Target.TextureID && tempDestId != -1)
                {
                    cmd.ReleaseTemporaryRT(tempDestId);
                    tempDestId = -1;
                }

                cmd.ReleaseTemporaryRT(tempColorId);
            }
        }
    }
}
