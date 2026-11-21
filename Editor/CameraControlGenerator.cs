// Vinyl - vinyl.dev

using System;
using System.Collections.Generic;
using System.Linq;
using com.vrcfury.api;
using com.vrcfury.api.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Vinyl.CameraControl.Editor
{
    public static class CameraControlGenerator
    {
        public const int CurrentSchemaVersion = 2;
        private const string AssetRoot = "Assets/Vinyl/CameraControl";

        public static void EnsureConfiguration(CameraControlSettings settings)
        {
            if (settings.SchemaVersion >= 1)
            {
                if (settings.Modules == null)
                {
                    settings.Modules = new List<CameraControlModule>();
                }
            }
            else
            {
                CameraControlModule third = CameraControlModule.CreateThirdPerson();
                third.bEnableDepthOfField = false;
                third.bEnableZoom = false;
                third.ZoomAmount = 20;
                third.ZoomExpressions.Clear();
                third.Attachment = settings.thirdPersonAttachment;
                third.BasePosition = settings.thirdPersonPosition;
                third.Rotation = settings.thirdPersonRotation;
                third.Lag.Default = settings.thirdPersonLag;
                third.WallClearance.Default = settings.thirdPersonWallPadding;
                CameraControlModule first = CameraControlModule.CreateFirstPerson();
                first.Attachment = settings.firstPersonAttachment;
                first.BasePosition = settings.firstPersonPosition;
                first.Rotation = settings.firstPersonRotation;
                foreach (CameraControlModule module in new[] { third, first })
                {
                    module.bMatchVRCCameraFov = settings.matchVRCCameraFov;
                    module.Fov.Default = settings.fieldOfView;
                }

                settings.Modules = new List<CameraControlModule> { third, first };
                settings.SchemaVersion = 1;
            }

            if (settings.SchemaVersion < CurrentSchemaVersion)
            {
                foreach (CameraControlModule module in settings.Modules)
                {
                    if (module != null)
                    {
                        MigrateZoomExpressions(module);
                    }
                }

                settings.SchemaVersion = CurrentSchemaVersion;
            }
        }

        internal static void MigrateZoomExpressions(CameraControlModule module)
        {
            if (module.ZoomExpressions == null)
            {
                module.ZoomExpressions = new List<CameraControlExpression>();
            }

            if (module.ZoomExpressions.Count > 0)
            {
                return;
            }

            if (module.ZoomLeftGesture != -1)
            {
                module.ZoomExpressions.Add(new CameraControlExpression
                {
                    Parameter = "GestureLeft",
                    ParameterType = AnimatorControllerParameterType.Int,
                    Comparison = CameraControlComparison.Equal,
                    Threshold = module.ZoomLeftGesture
                });
            }

            if (module.ZoomRightGesture != -1)
            {
                module.ZoomExpressions.Add(new CameraControlExpression
                {
                    Join = module.bZoomGestureCombo ? CameraControlExpressionJoin.And : CameraControlExpressionJoin.Or,
                    Parameter = "GestureRight",
                    ParameterType = AnimatorControllerParameterType.Int,
                    Comparison = CameraControlComparison.Equal,
                    Threshold = module.ZoomRightGesture
                });
            }

            if (module.bZoomUseParameter)
            {
                module.ZoomExpressions.Add(new CameraControlExpression
                {
                    Join = CameraControlExpressionJoin.Or,
                    Parameter = module.ZoomParameter,
                    ParameterType = module.ZoomParameterType,
                    Comparison = module.ZoomComparison,
                    Threshold = module.ZoomThreshold,
                    BoolValue = module.bZoomBoolValue
                });
            }
        }

        public static int NextModeValue(CameraControlSettings settings)
        {
            for (int value = 1; value <= 255; value++)
            {
                if (settings.Modules.All(module => module.ModeValue != value))
                {
                    return value;
                }
            }

            throw new InvalidOperationException("The camera selector supports at most 255 modules.");
        }

        public static string GetValidationError(CameraControlSettings settings)
        {
            if (settings.GetComponent<VRCAvatarDescriptor>())
            {
                return "Place CameraControl on its own child object beneath the avatar.";
            }

            if (settings.resolution.x < 64 || settings.resolution.y < 64
                || settings.resolution.x > 8192 || settings.resolution.y > 8192)
            {
                return "Capture dimensions must be between 64 and 8192 pixels.";
            }

            if (!IsFinite(settings.nearClip) || settings.nearClip <= 0
                || !IsFinite(settings.outputRadius) || settings.outputRadius < 0.1f)
            {
                return "Choose positive camera clipping and an output radius of at least 0.1 m.";
            }

            if (!IsFinite(settings.outputPosition))
            {
                return "Output coverage needs a finite centre position.";
            }

            if (settings.Modules == null)
            {
                return "The camera module list has not been initialized.";
            }

            var values = new HashSet<int>();
            var zoomParameters = new Dictionary<string, AnimatorControllerParameterType>
            {
                { "IsLocal", AnimatorControllerParameterType.Bool },
                { "GestureLeft", AnimatorControllerParameterType.Int },
                { "GestureRight", AnimatorControllerParameterType.Int }
            };
            foreach (CameraControlModule module in settings.Modules)
            {
                if (module == null || string.IsNullOrWhiteSpace(module.Name))
                {
                    return "Give every camera module a name.";
                }

                if (module.ModeValue < 1 || module.ModeValue > 255 || !values.Add(module.ModeValue))
                {
                    return "Camera selector values must be unique and between 1 and 255.";
                }

                if (module.Attachment < HumanBodyBones.Hips || module.Attachment >= HumanBodyBones.LastBone)
                {
                    return module.Name + ": choose a valid humanoid attachment bone.";
                }

                if (!IsFinite(module.BasePosition) || !IsFinite(module.Rotation))
                {
                    return module.Name + ": camera placement and rotation must be finite.";
                }

                if (!IsValid(module.Fov) || module.Fov.Min <= 0 || module.Fov.Max > CameraControlPackage.CaptureFov)
                {
                    return module.Name + ": FOV defaults must lie within a positive range no wider than 120 degrees.";
                }

                if (module.bEnableZoom)
                {
                    string zoomError = GetZoomValidationError(module);
                    if (zoomError != null)
                    {
                        return module.Name + ": " + zoomError;
                    }

                    foreach (CameraControlExpression expression in module.ZoomExpressions)
                    {
                        if (zoomParameters.TryGetValue(expression.Parameter, out AnimatorControllerParameterType type)
                            && type != expression.ParameterType)
                        {
                            return module.Name + ": zoom parameter '" + expression.Parameter + "' must use type " + type + ".";
                        }
                        zoomParameters[expression.Parameter] = expression.ParameterType;
                    }
                }

                string lensError = GetLensValidationError(module);
                if (lensError != null)
                {
                    return module.Name + ": " + lensError;
                }

                if (!IsValid(module.Lag) || module.Lag.Min < 0)
                {
                    return module.Name + ": lag defaults must lie within a non-negative range.";
                }

                if (module.bEnableWallProbe && (!IsValid(module.WallClearance) || module.WallClearance.Min <= 0))
                {
                    return module.Name + ": wall clearance needs a positive range containing its default.";
                }

                if (!IsOffsetRange(module.OffsetX) || !IsOffsetRange(module.OffsetY) || !IsOffsetRange(module.OffsetZ))
                {
                    return module.Name + ": each offset range must include zero.";
                }
            }

            if (settings.DefaultCamera != 0 && !values.Contains(settings.DefaultCamera))
            {
                return "Select an existing default camera or Off.";
            }

            VRCAvatarDescriptor avatar = settings.GetComponentInParent<VRCAvatarDescriptor>();
            int otherRays = avatar
                ? avatar.GetComponentsInChildren<VRCRaycast>(true).Count(ray => !ray.transform.IsChildOf(settings.transform))
                : 0;
            if (otherRays + settings.Modules.Count(module => module.bEnableWallProbe) * 2 > 80)
            {
                return "The selected wall probes exceed the avatar's 80-raycast limit.";
            }

            int otherHeadChops = avatar
                ? avatar.GetComponentsInChildren<VRCHeadChop>(true).Count(headChop => !headChop.transform.IsChildOf(settings.transform))
                : 0;
            if (otherHeadChops + (settings.Modules.Count + 31) / 32 > 16)
            {
                return "The camera anchors exceed the avatar's 16 Head Chop component limit.";
            }

            return null;
        }

        internal static string GetLensValidationError(CameraControlModule module)
        {
            if (!module.bEnableDepthOfField)
            {
                return null;
            }

            if (!IsValid(module.FocusDistance) || module.FocusDistance.Min < 0.01f
                || module.FocusDistance.Max > CameraControlPackage.CaptureFar)
            {
                return "focus distance must lie within a range between 0.01 and 1000 metres.";
            }

            if (!IsValid(module.Aperture) || module.Aperture.Min < 0.7f || module.Aperture.Max > 64)
            {
                return "aperture must lie within a range between f/0.7 and f/64.";
            }

            return null;
        }

        internal static string GetZoomValidationError(CameraControlModule module)
        {
            if (!IsFinite(module.ZoomAmount) || module.ZoomAmount < 0 || module.ZoomAmount > CameraControlPackage.CaptureFov)
            {
                return "zoom amount must be between 0 and 120 degrees.";
            }

            if (!IsFinite(module.ZoomSmoothing) || module.ZoomSmoothing < 0)
            {
                return "zoom smoothing must be a finite, non-negative duration in seconds.";
            }

            if (!IsFinite(module.ZoomHoldTime) || module.ZoomHoldTime < 0)
            {
                return "zoom hold time must be a finite, non-negative duration in seconds.";
            }

            if (module.ZoomExpressions == null || module.ZoomExpressions.Count == 0)
            {
                return "add at least one zoom expression.";
            }

            for (int index = 0; index < module.ZoomExpressions.Count; index++)
            {
                CameraControlExpression expression = module.ZoomExpressions[index];
                string error = GetExpressionValidationError(expression);
                if (error != null)
                {
                    return "zoom expression " + (index + 1) + ": " + error;
                }

                if (index > 0 && expression.Join != CameraControlExpressionJoin.And && expression.Join != CameraControlExpressionJoin.Or)
                {
                    return "zoom expression " + (index + 1) + ": choose AND or OR.";
                }
            }

            return null;
        }

        private static string GetExpressionValidationError(CameraControlExpression expression)
        {
            if (expression == null || string.IsNullOrWhiteSpace(expression.Parameter))
            {
                return "enter the existing animator parameter's name.";
            }

            if (expression.ParameterType != AnimatorControllerParameterType.Float
                && expression.ParameterType != AnimatorControllerParameterType.Int
                && expression.ParameterType != AnimatorControllerParameterType.Bool)
            {
                return "zoom parameters must be Float, Int, or Bool.";
            }

            if (expression.ParameterType != AnimatorControllerParameterType.Bool)
            {
                if (expression.Comparison < CameraControlComparison.Greater || expression.Comparison > CameraControlComparison.NotEqual
                    || !IsFinite(expression.Threshold) || Math.Abs(expression.Threshold) == float.MaxValue)
                {
                    return "choose a valid comparison and finite zoom threshold.";
                }

                if (expression.ParameterType == AnimatorControllerParameterType.Int
                    && (Math.Abs(expression.Threshold) > 16777215 || expression.Threshold != Math.Truncate(expression.Threshold)))
                {
                    return "integer zoom thresholds must be whole numbers between -16777215 and 16777215.";
                }
            }

            return null;
        }

        private static bool IsValid(CameraControlRange range)
        {
            return range != null && IsFinite(range.Min) && IsFinite(range.Max) && IsFinite(range.Default)
                && range.Min <= range.Max && range.Default >= range.Min && range.Default <= range.Max;
        }

        private static bool IsOffsetRange(Vector2 range)
        {
            return IsFinite(range.x) && IsFinite(range.y) && range.x <= 0 && range.y >= 0;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        public static CameraControlSettings Apply(CameraControlSettings settings)
        {
            EnsureConfiguration(settings);
            string error = GetValidationError(settings);
            if (error != null)
            {
                throw new InvalidOperationException(error);
            }

            string sourcePath = GetSourcePrefabPath(settings);
            string prefabPath = sourcePath;
            if (string.IsNullOrEmpty(prefabPath) || prefabPath == CameraControlPackage.PrefabPath
                || !AssetDatabase.IsOpenForEdit(prefabPath))
            {
                prefabPath = settings.GeneratedPrefabPath;
                if (string.IsNullOrEmpty(prefabPath) || !prefabPath.StartsWith(AssetRoot + "/", StringComparison.Ordinal))
                {
                    CameraControlAssets.EnsureDirectory(AssetRoot);
                    prefabPath = AssetDatabase.GenerateUniqueAssetPath(AssetRoot + "/CameraControl.prefab");
                }
            }

            string directory = settings.GeneratedPrefabPath == prefabPath ? settings.GeneratedAssetDirectory : null;
            if (string.IsNullOrEmpty(directory))
            {
                string owner = AssetDatabase.AssetPathToGUID(prefabPath);
                directory = AssetRoot + "/Generated/" + (string.IsNullOrEmpty(owner) ? Guid.NewGuid().ToString("N") : owner);
            }

            var poses = new Dictionary<int, Matrix4x4>();
            foreach (CameraControlModule module in settings.Modules)
            {
                poses.Add(module.ModeValue, settings.transform.worldToLocalMatrix * AttachmentMatrix(settings, module, false));
            }

            GameObject clone = UnityEngine.Object.Instantiate(settings.gameObject);
            clone.name = settings.gameObject.name;
            clone.hideFlags = HideFlags.HideAndDontSave;
            clone.transform.SetParent(null, false);
            clone.transform.localPosition = settings.transform.localPosition;
            clone.transform.localRotation = settings.transform.localRotation;
            clone.transform.localScale = settings.transform.localScale;
            if (PrefabUtility.IsPartOfPrefabInstance(clone))
            {
                PrefabUtility.UnpackPrefabInstance(clone, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }

            try
            {
                CameraControlSettings generated = clone.GetComponent<CameraControlSettings>();
                var assets = new CameraControlAssets(
                    directory, settings.resolution, generated.Modules.Any(module => module.bEnableDepthOfField));
                VRCExpressionsMenu menu = CameraControlMenuBuilder.Build(generated, assets);
                List<CameraControlRigBuilder.ModuleRig> rigs = CameraControlRigBuilder.Build(generated, assets, poses);
                CameraControlAnimatorBuilder.Build(generated, assets, rigs);
                InstallController(generated, assets, menu);
                CameraControlModule defaultModule = generated.Modules.FirstOrDefault(module => module.ModeValue == generated.DefaultCamera)
                    ?? generated.Modules.FirstOrDefault();
                assets.Material.SetFloat("_FieldOfView", defaultModule == null ? 60 : defaultModule.Fov.Default);
                assets.Material.SetFloat("_MatchVRCCameraFov", defaultModule == null || defaultModule.bMatchVRCCameraFov ? 1 : 0);
                CameraControlPackage.ConfigureLens(assets.Material, defaultModule, generated.nearClip);
                generated.controller = assets.Controller;
                generated.expressionParameters = assets.Parameters;
                generated.ExpressionMenu = menu;
                generated.renderTexture = assets.Texture;
                generated.outputMaterial = assets.Material;
                generated.GeneratedAssetDirectory = directory;
                generated.GeneratedPrefabPath = prefabPath;
                List<string> previousMenus = generated.GeneratedMenuPaths ?? new List<string>();
                generated.GeneratedMenuPaths = assets.MenuPaths;
                assets.Save();

                clone.hideFlags = HideFlags.None;
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(clone, prefabPath);
                if (!prefab)
                {
                    throw new InvalidOperationException("Could not save the generated CameraControl prefab.");
                }

                foreach (string oldMenu in previousMenus)
                {
                    if (oldMenu.StartsWith(directory + "/", StringComparison.Ordinal) && !assets.MenuPaths.Contains(oldMenu))
                    {
                        AssetDatabase.DeleteAsset(oldMenu);
                    }
                }

                if (EditorUtility.IsPersistent(settings))
                {
                    return prefab.GetComponent<CameraControlSettings>();
                }

                if (sourcePath == prefabPath && PrefabUtility.IsPartOfPrefabInstance(settings))
                {
                    PrefabUtility.RevertObjectOverride(settings, InteractionMode.AutomatedAction);
                    SceneView.RepaintAll();
                    return settings;
                }

                Transform parent = settings.transform.parent;
                Vector3 position = settings.transform.localPosition;
                Quaternion rotation = settings.transform.localRotation;
                Vector3 scale = settings.transform.localScale;
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, settings.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(instance, "Generate CameraControl");
                instance.transform.SetParent(parent, false);
                instance.transform.localPosition = position;
                instance.transform.localRotation = rotation;
                instance.transform.localScale = scale;
                Undo.DestroyObjectImmediate(settings.gameObject);
                return instance.GetComponent<CameraControlSettings>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clone);
            }
        }

        public static Matrix4x4 AttachmentMatrix(
            CameraControlSettings settings,
            CameraControlModule module,
            bool bApplyRotationLocks = true)
        {
            Matrix4x4 attachment = settings.transform.localToWorldMatrix * Matrix4x4.Translate(
                new Vector3(0, module.Attachment == HumanBodyBones.Head ? 1.65f : 1.3f, 0));
            Animator animator = settings.GetComponentInParent<Animator>();
            if (animator && animator.isHuman && module.Attachment >= HumanBodyBones.Hips && module.Attachment < HumanBodyBones.LastBone)
            {
                Transform bone = animator.GetBoneTransform(module.Attachment);
                if (bone)
                {
                    attachment = bone.localToWorldMatrix;
                }
            }

            if (!bApplyRotationLocks || !(module.bLockPitch || module.bLockYaw || module.bLockRoll))
            {
                return attachment;
            }

            Matrix4x4 local = settings.transform.worldToLocalMatrix * attachment;
            return settings.transform.localToWorldMatrix * Matrix4x4.TRS(
                local.MultiplyPoint3x4(Vector3.zero), AttachmentRotation(module, local.rotation), local.lossyScale);
        }

        internal static Quaternion AttachmentRotation(CameraControlModule module, Quaternion rotation)
        {
            if (!(module.bLockPitch || module.bLockYaw || module.bLockRoll))
            {
                return rotation;
            }

            Vector3 angles = rotation.eulerAngles;
            if (module.bLockPitch)
            {
                angles.x = 0;
            }

            if (module.bLockYaw)
            {
                angles.y = 0;
            }

            if (module.bLockRoll)
            {
                angles.z = 0;
            }

            return Quaternion.Euler(angles);
        }

        private static string GetSourcePrefabPath(CameraControlSettings settings)
        {
            CameraControlSettings source = EditorUtility.IsPersistent(settings)
                ? settings
                : PrefabUtility.GetCorrespondingObjectFromSource(settings);
            string path = source ? AssetDatabase.GetAssetPath(source) : "";
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot == settings.gameObject)
            {
                path = stage.assetPath;
            }

            GameObject root = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return root && root.GetComponent<CameraControlSettings>() ? path : "";
        }

        private static void InstallController(CameraControlSettings settings, CameraControlAssets assets, VRCExpressionsMenu menu)
        {
            foreach (MonoBehaviour component in settings.GetComponents<MonoBehaviour>())
            {
                if (!component || component.GetType().FullName != "VF.Model.VRCFury")
                {
                    continue;
                }

                SerializedProperty content = new SerializedObject(component).FindProperty("content");
                if (!content.managedReferenceFullTypename.EndsWith("VF.Model.Feature.FullController", StringComparison.Ordinal))
                {
                    continue;
                }

                SerializedProperty menus = content.FindPropertyRelative("menus");
                bool bOwned = component == settings.GeneratedControllerComponent;
                for (int index = 0; index < menus.arraySize; index++)
                {
                    bOwned |= menus.GetArrayElementAtIndex(index).FindPropertyRelative("prefix").stringValue == "Vinyl/CameraControl";
                }

                if (bOwned)
                {
                    UnityEngine.Object.DestroyImmediate(component);
                }
            }

            FuryFullController fury = FuryComponents.CreateFullController(settings.gameObject);
            fury.AddController(assets.Controller);
            fury.AddParams(assets.Parameters);
            fury.AddMenu(menu, "Vinyl/CameraControl");
            foreach (AnimatorControllerParameter parameter in assets.Controller.parameters)
            {
                if (parameter.name != "IsLocal")
                {
                    fury.AddGlobalParam(parameter.name);
                }
            }

            settings.GeneratedControllerComponent = settings.GetComponents<MonoBehaviour>()
                .Last(component => component && component.GetType().FullName == "VF.Model.VRCFury");
        }
    }
}
