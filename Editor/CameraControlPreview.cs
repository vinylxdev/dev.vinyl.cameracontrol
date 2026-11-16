// Vinyl - vinyl.dev

using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Vinyl.CameraControl.Editor
{
    internal sealed class CameraControlPreview : IDisposable
    {
        private Scene previewScene;
        private Camera depthCamera;
        private RenderTexture captureTexture;
        private RenderTexture depthTexture;
        private Material lensMaterial;
        private CameraControlModule zoomModule;
        private float zoomOffset;
        private float zoomFrom;
        private float zoomTarget;
        private float zoomDuration;
        private double zoomStartTime;
        private double zoomConditionStartTime = double.NaN;

        public Camera Camera { get; private set; }
        public RenderTexture Texture { get; private set; }

        public static string GetError(CameraControlSettings settings, CameraControlModule module)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return "Camera preview is available in Edit Mode.";
            }

            if (!settings || module == null)
            {
                return "Select a camera module to preview.";
            }

            if (EditorUtility.IsPersistent(settings) || !settings.gameObject.scene.IsValid() || !settings.gameObject.scene.isLoaded)
            {
                return "Select a scene instance or open Prefab Mode to preview this camera.";
            }

            return CameraControlGenerator.GetValidationError(settings);
        }

        public RenderTexture Render(CameraControlSettings settings, CameraControlModule module, bool bZoom = false)
        {
            if (GetError(settings, module) != null)
            {
                Dispose();
                return null;
            }

            EnsureCamera();

            float scale = Mathf.Min(1, Mathf.Min(640f / settings.resolution.x, 360f / settings.resolution.y));
            int width = Mathf.Max(1, Mathf.RoundToInt(settings.resolution.x * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(settings.resolution.y * scale));
            ResizeTexture(width, height);
            ConfigureCamera(settings, module, bZoom);

            RenderTexture previous = RenderTexture.active;
            try
            {
                if (module.bEnableDepthOfField)
                {
                    PrepareLens(width, height, settings, module);
                    depthCamera.CopyFrom(Camera);
                    depthCamera.scene = Camera.scene;
                    depthCamera.overrideSceneCullingMask = Camera.overrideSceneCullingMask;
                    depthCamera.targetTexture = depthTexture;
                    depthCamera.clearFlags = CameraClearFlags.SolidColor;
                    depthCamera.Render();
                    Camera.targetTexture = captureTexture;
                }
                else
                {
                    ReleaseLens();
                    Camera.targetTexture = Texture;
                }

                Camera.Render();
                if (module.bEnableDepthOfField)
                {
                    RenderLens();
                }
            }
            finally
            {
                RenderTexture.active = previous;
            }

            return Texture;
        }

        private void EnsureCamera()
        {
            if (Camera)
            {
                return;
            }

            previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = EditorUtility.CreateGameObjectWithHideFlags(
                "CameraControl Preview", HideFlags.HideAndDontSave, typeof(Camera));
            SceneManager.MoveGameObjectToScene(root, previewScene);
            Camera = root.GetComponent<Camera>();
            Camera.enabled = false;
            Camera.cameraType = CameraType.Preview;
            Camera.allowHDR = false;
            Camera.allowMSAA = false;
            Camera.stereoTargetEye = StereoTargetEyeMask.None;
            Camera.clearFlags = CameraClearFlags.Skybox;
        }

        private void ResizeTexture(int width, int height)
        {
            if (Texture && Texture.width == width && Texture.height == height)
            {
                return;
            }

            ReleaseTexture();
            Texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "CameraControl Preview",
                hideFlags = HideFlags.HideAndDontSave
            };
        }

        private void ConfigureCamera(CameraControlSettings settings, CameraControlModule module, bool bZoom)
        {
            Matrix4x4 attachment = CameraControlGenerator.AttachmentMatrix(settings, module);
            Camera.transform.SetPositionAndRotation(
                attachment.MultiplyPoint3x4(module.BasePosition),
                attachment.rotation * Quaternion.Euler(module.Rotation));
            Camera.fieldOfView = Mathf.Clamp(module.Fov.Default + UpdateZoom(module, bZoom, EditorApplication.timeSinceStartup), 1, 179);
            Camera.aspect = (float)settings.resolution.x / settings.resolution.y;
            Camera.nearClipPlane = settings.nearClip;
            Camera.farClipPlane = CameraControlPackage.CaptureFar;
            Camera.cullingMask = CameraControlPackage.CaptureMask(module);
            Scene targetScene = settings.gameObject.scene;
            Camera.scene = EditorSceneManager.IsPreviewScene(targetScene) ? targetScene : default;
            Camera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(targetScene);
        }

        private void PrepareLens(int width, int height, CameraControlSettings settings, CameraControlModule module)
        {
            if (!captureTexture || captureTexture.width != width || captureTexture.height != height)
            {
                ReleaseLens();
                captureTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = "CameraControl Preview Capture",
                    hideFlags = HideFlags.HideAndDontSave
                };
                depthTexture = new RenderTexture(width, height, 24, RenderTextureFormat.Depth, RenderTextureReadWrite.Linear)
                {
                    name = "CameraControl Preview Depth",
                    hideFlags = HideFlags.HideAndDontSave
                };
                CameraControlAssets.ConfigureDepthTexture(depthTexture, new Vector2Int(width, height));
                depthCamera = EditorUtility.CreateGameObjectWithHideFlags(
                    "CameraControl Preview Depth", HideFlags.HideAndDontSave, typeof(Camera)).GetComponent<Camera>();
                depthCamera.transform.SetParent(Camera.transform, false);
                lensMaterial = new Material(Shader.Find("Vinyl/CameraControl/Camera Output"))
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
            }

            CameraControlPackage.ConfigureLens(lensMaterial, module, settings.nearClip);
            lensMaterial.SetFloat("_Preview", 1);
            lensMaterial.SetFloat("_Cull", 0);
            lensMaterial.SetFloat("_FieldOfView", Camera.fieldOfView);
            lensMaterial.SetFloat("_SourceAspect", (float)width / height);
            lensMaterial.SetTexture("_DepthTex", depthTexture);
        }

        private void RenderLens()
        {
            bool bPreviousSRGB = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.Blit(captureTexture, Texture, lensMaterial);
            }
            finally
            {
                GL.sRGBWrite = bPreviousSRGB;
            }
        }

        private void ReleaseLens()
        {
            if (depthCamera)
            {
                depthCamera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(depthCamera.gameObject);
            }

            if (Camera)
            {
                Camera.targetTexture = null;
            }

            foreach (UnityEngine.Object asset in new UnityEngine.Object[] { captureTexture, depthTexture, lensMaterial })
            {
                if (asset)
                {
                    UnityEngine.Object.DestroyImmediate(asset);
                }
            }

            depthCamera = null;
            captureTexture = depthTexture = null;
            lensMaterial = null;
        }

        internal float UpdateZoom(CameraControlModule module, bool bZoom, double time)
        {
            if (zoomModule != module)
            {
                zoomModule = module;
                zoomOffset = zoomFrom = zoomTarget = 0;
                zoomStartTime = time;
                zoomDuration = module.ZoomSmoothing;
                zoomConditionStartTime = double.NaN;
            }

            zoomOffset = zoomDuration <= 0 ? zoomTarget
                : Mathf.Lerp(zoomFrom, zoomTarget, (float)((time - zoomStartTime) / zoomDuration));
            bool bConditionMet = module.bEnableZoom && bZoom;
            if (!bConditionMet)
            {
                zoomConditionStartTime = double.NaN;
            }
            else if (double.IsNaN(zoomConditionStartTime))
            {
                zoomConditionStartTime = time;
            }

            float target = bConditionMet && time - zoomConditionStartTime >= module.ZoomHoldTime ? -module.ZoomAmount : 0;
            if (target != zoomTarget || zoomDuration != module.ZoomSmoothing)
            {
                zoomFrom = zoomOffset;
                zoomTarget = target;
                zoomStartTime = time;
                zoomDuration = module.ZoomSmoothing;
            }

            if (zoomDuration <= 0)
            {
                zoomOffset = zoomTarget;
            }

            return zoomOffset;
        }

        private void ReleaseTexture()
        {
            ReleaseLens();
            if (Camera)
            {
                Camera.targetTexture = null;
            }

            if (Texture)
            {
                Texture.Release();
                UnityEngine.Object.DestroyImmediate(Texture);
            }

            Texture = null;
        }

        public void Dispose()
        {
            ReleaseTexture();
            if (Camera)
            {
                UnityEngine.Object.DestroyImmediate(Camera.gameObject);
            }

            Camera = null;
            if (previewScene.IsValid())
            {
                EditorSceneManager.ClosePreviewScene(previewScene);
            }

            previewScene = default;
            zoomModule = null;
            zoomOffset = zoomFrom = zoomTarget = zoomDuration = 0;
            zoomStartTime = 0;
            zoomConditionStartTime = double.NaN;
        }
    }
}
