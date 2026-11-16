// Vinyl - vinyl.dev

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Vinyl.CameraControl.Editor
{
    internal sealed class CameraControlAssets
    {
        public readonly string Directory;

        public readonly AnimatorController Controller;
        public readonly VRCExpressionParameters Parameters;

        public readonly RenderTexture Texture;
        public readonly RenderTexture DepthTexture;
        public readonly Material Material;

        public readonly List<string> MenuPaths = new List<string>();

        public CameraControlAssets(string directory, Vector2Int resolution, bool bNeedsDepth = false)
        {
            Directory = directory;
            EnsureDirectory(directory);
            Controller = Get("CameraControlFX.controller", () => new AnimatorController());
            Parameters = Get("Parameters.asset", ScriptableObject.CreateInstance<VRCExpressionParameters>);
            Texture = Get("Capture.renderTexture", () => new RenderTexture(resolution.x, resolution.y, 24));
            if (bNeedsDepth)
            {
                DepthTexture = Get("Depth.renderTexture", () => new RenderTexture(resolution.x, resolution.y, 24,
                    RenderTextureFormat.Depth, RenderTextureReadWrite.Linear));
                ConfigureDepthTexture(DepthTexture, resolution);
            }

            Shader shader = Shader.Find("Vinyl/CameraControl/Camera Output");
            if (!shader)
            {
                throw new InvalidOperationException("The CameraControl output shader is missing.");
            }

            Material = Get("Output.mat", () => new Material(shader));
            ConfigureTexture(Texture, resolution);
            Material.shader = shader;
            Material.mainTexture = Texture;
            Material.SetTexture("_DepthTex", DepthTexture);
            Material.SetFloat("_CaptureFov", CameraControlPackage.CaptureFov);
            Material.SetFloat("_SourceAspect", (float)resolution.x / resolution.y);
            Material.SetFloat("_ZoomOffset", 0);
            Material.SetFloat("_Preview", 0);
            Material.SetFloat("_Cull", 1);
            CameraControlPackage.ConfigureLens(Material, null, 0.01f);
        }

        public static void EnsureDirectory(string directory)
        {
            string[] parts = directory.Split('/');
            if (parts[0] != "Assets")
            {
                throw new InvalidOperationException("Generated CameraControl assets must be stored in Assets.");
            }

            string parent = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                string path = parent + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(path))
                {
                    AssetDatabase.CreateFolder(parent, parts[index]);
                }

                parent = path;
            }
        }

        public T Get<T>(string filename, Func<T> create) where T : UnityEngine.Object
        {
            string path = Directory + "/" + filename;
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
            {
                if (AssetDatabase.LoadMainAssetAtPath(path))
                {
                    throw new InvalidOperationException("A different asset already exists at " + path);
                }

                asset = create();
                asset.name = System.IO.Path.GetFileNameWithoutExtension(filename);
                AssetDatabase.CreateAsset(asset, path);
            }
            else if (!AssetDatabase.IsOpenForEdit(asset))
            {
                throw new InvalidOperationException("Generated asset is read-only: " + path);
            }

            return asset;
        }

        public VRCExpressionsMenu Menu(string filename)
        {
            MenuPaths.Add(Directory + "/" + filename);
            VRCExpressionsMenu menu = Get(filename, ScriptableObject.CreateInstance<VRCExpressionsMenu>);
            menu.controls = new List<VRCExpressionsMenu.Control>();
            return menu;
        }

        public void ResetController()
        {
            Controller.layers = Array.Empty<AnimatorControllerLayer>();
            Controller.parameters = Array.Empty<AnimatorControllerParameter>();
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(Controller)))
            {
                if (asset && asset != Controller)
                {
                    UnityEngine.Object.DestroyImmediate(asset, true);
                }
            }
        }

        public T Add<T>(T asset) where T : UnityEngine.Object
        {
            AssetDatabase.AddObjectToAsset(asset, Controller);
            return asset;
        }

        public void Save()
        {
            foreach (UnityEngine.Object asset in new UnityEngine.Object[] { Controller, Parameters, Texture, DepthTexture, Material })
            {
                if (!asset)
                {
                    continue;
                }

                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
            }

            foreach (string path in MenuPaths)
            {
                UnityEngine.Object menu = AssetDatabase.LoadMainAssetAtPath(path);
                EditorUtility.SetDirty(menu);
                AssetDatabase.SaveAssetIfDirty(menu);
            }
        }

        public static void ConfigureDepthTexture(RenderTexture texture, Vector2Int resolution)
        {
            if (texture.width != resolution.x || texture.height != resolution.y || texture.format != RenderTextureFormat.Depth
                || texture.depth < 24 || texture.antiAliasing != 1)
            {
                texture.Release();
                texture.width = resolution.x;
                texture.height = resolution.y;
                texture.format = RenderTextureFormat.Depth;
                texture.depth = 24;
                texture.antiAliasing = 1;
            }

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
        }

        public static void ConfigureTexture(RenderTexture texture, Vector2Int resolution)
        {
            RenderTextureDescriptor descriptor = texture.descriptor;
            if (texture.width == resolution.x && texture.height == resolution.y && texture.depth >= 24
                && texture.graphicsFormat == GraphicsFormat.R8G8B8A8_SRGB
                && (descriptor.flags & RenderTextureCreationFlags.SRGB) != 0)
            {
                return;
            }

            texture.Release();
            GraphicsFormat depth = descriptor.depthStencilFormat;
            descriptor.width = resolution.x;
            descriptor.height = resolution.y;
            descriptor.graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB;
            descriptor.depthStencilFormat = depth;
            if (texture.depth < 24)
            {
                descriptor.depthBufferBits = 24;
            }

            texture.descriptor = descriptor;
        }
    }
}
