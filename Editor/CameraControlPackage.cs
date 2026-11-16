// Vinyl - vinyl.dev

using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Vinyl.CameraControl.Editor
{
    public static class CameraControlPackage
    {
        public const string Root = "Packages/dev.vinyl.cameracontrol";
        public const string PrefabPath = Root + "/Prefabs/CameraControl.prefab";
        public const string ModeParameter = "Vinyl/CameraControl/Mode";
        public const string FovParameter = "Vinyl/CameraControl/FOV";
        public const string MatchParameter = "Vinyl/CameraControl/MatchVRCCameraFOV";
        public const string LagParameter = "Vinyl/CameraControl/Lag";
        public const string WallParameter = "Vinyl/CameraControl/Wall";
        public const string WallRatioParameter = WallParameter + "_Ratio";
        public const string CollisionLayer = "CameraControl Wall Clearance";
        public const float CaptureFov = 120;
        public const float CaptureFar = 1000;

        public static string Parameter(CameraControlModule module, string property)
        {
            return "Vinyl/CameraControl/Camera_" + module.ModeValue + "/" + property;
        }

        public static int CaptureMask(bool bIsFirstPerson)
        {
            int mask = ~((1 << 5) | (1 << 10) | (1 << 12) | (1 << 18) | (1 << 19) | (1 << 20) | (1 << 31));
            return mask | (1 << (bIsFirstPerson ? 10 : 18));
        }

        public static int CaptureMask(CameraControlModule module)
        {
            return module.bUseCustomCullingMask ? module.CullingMask.value : CaptureMask(module.View == CameraControlView.FirstPerson);
        }

        internal static void ConfigureLens(Material material, CameraControlModule module, float nearClip)
        {
            material.SetFloat("_DepthOfField", module != null && module.bEnableDepthOfField ? 1 : 0);
            material.SetFloat("_FocusDistance", module == null ? 3 : module.FocusDistance.Default);
            material.SetFloat("_Aperture", module == null ? 5.6f : module.Aperture.Default);
            material.SetFloat("_AutoFocus", module != null && module.bAutoFocus ? 1 : 0);
            material.SetFloat("_CaptureNear", nearClip);
            material.SetFloat("_CaptureFar", CaptureFar);
        }

        [MenuItem("Tools/Vinyl/CameraControl", false, 10)]
        public static void AddToScene()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (!prefab)
            {
                throw new InvalidOperationException("CameraControl prefab is missing from the package.");
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, SceneManager.GetActiveScene());
            Undo.RegisterCreatedObjectUndo(instance, "Add CameraControl");
            Selection.activeGameObject = instance;
        }
    }
}
