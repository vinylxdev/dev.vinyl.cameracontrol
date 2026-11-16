// Vinyl - vinyl.dev

using System.Collections.Generic;
using com.vrcfury.api;
using com.vrcfury.api.Components;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;

namespace Vinyl.CameraControl.Editor
{
    internal static class CameraControlRigBuilder
    {
        internal sealed class ModuleRig
        {
            public CameraControlModule Module;
            public Transform Root;
            public Transform Anchor;
            public Transform Follow;
            public Transform Goal;
            public Camera Camera;
            public Camera DepthCamera;
            public readonly Transform[] PositionAxes = new Transform[3];
            public readonly Transform[] RotationAxes = new Transform[3];
            public readonly Transform[] MetricAxes = new Transform[3];
            public Transform Sum;
            public Transform Clearance;
            public VRCRaycast NearProbe;
            public VRCPositionConstraint CameraPosition;
        }

        public static List<ModuleRig> Build(
            CameraControlSettings settings,
            CameraControlAssets assets,
            Dictionary<int, Matrix4x4> poses)
        {
            RemoveOldRig(settings);
            Transform root = Child("CameraControl Rig", settings.transform);
            settings.GeneratedRig = root;
            GameObject output = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            output.name = "Output";
            output.transform.SetParent(root, false);
            UnityEngine.Object.DestroyImmediate(output.GetComponent<Collider>());
            output.transform.localPosition = settings.outputPosition;
            output.transform.localScale = Vector3.one * settings.outputRadius * 2;
            MeshRenderer renderer = output.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = assets.Material;
            renderer.enabled = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.allowOcclusionWhenDynamic = false;
            settings.outputSphere = renderer;

            var rigs = new List<ModuleRig>();
            foreach (CameraControlModule module in settings.Modules)
            {
                var rig = new ModuleRig { Module = module };
                rig.Anchor = Child("Anchor_" + module.ModeValue, root);
                Matrix4x4 pose = poses[module.ModeValue];
                rig.Anchor.localPosition = pose.MultiplyPoint3x4(Vector3.zero);
                rig.Anchor.localRotation = pose.rotation;
                FuryArmatureLink link = FuryComponents.CreateArmatureLink(rig.Anchor.gameObject);
                link.LinkTo(module.Attachment);
                link.SetAlign(true);
                link.SetRecursive(false);

                rig.Root = Child("Camera_" + module.ModeValue, root);
                rig.Follow = Child("Follow", rig.Root);
                rig.Follow.localPosition = rig.Anchor.localPosition;
                rig.Follow.localRotation = CameraControlGenerator.AttachmentRotation(module, rig.Anchor.localRotation);
                VRCParentConstraint follow = Constraint<VRCParentConstraint>(rig.Follow);
                follow.AffectsRotationX = !module.bLockPitch;
                follow.AffectsRotationY = !module.bLockYaw;
                follow.AffectsRotationZ = !module.bLockRoll;
                follow.Sources.Add(new VRCConstraintSource(rig.Anchor, 1));
                follow.SmoothingFactor = module.Lag.Default;
                VRCScaleConstraint scale = Constraint<VRCScaleConstraint>(rig.Follow);
                scale.ScaleOffset = scale.ScaleAtRest = Vector3.one;
                scale.Sources.Add(new VRCConstraintSource(rig.Anchor, 1));

                Transform positionParent = rig.Follow;
                for (int axis = 0; axis < 3; axis++)
                {
                    Transform position = Child(axis == 2 ? "Goal" : "Offset " + "XYZ"[axis], positionParent);
                    Vector3 offset = Vector3.zero;
                    offset[axis] = module.BasePosition[axis];
                    position.localPosition = offset;
                    rig.PositionAxes[axis] = position;
                    positionParent = position;
                }

                rig.Goal = positionParent;
                rig.Goal.localRotation = Quaternion.Euler(module.Rotation);
                foreach (int axis in new[] { 1, 0, 2 })
                {
                    rig.Goal = Child("Rotation " + "XYZ"[axis], rig.Goal);
                    rig.RotationAxes[axis] = rig.Goal;
                }

                BuildCapture(rig, settings, assets);
                rig.Root.gameObject.SetActive(false);
                rigs.Add(rig);
            }

            for (int start = 0; start < rigs.Count; start += 32)
            {
                VRCHeadChop headChop = Child("Head Chop " + start / 32, root).gameObject.AddComponent<VRCHeadChop>();
                headChop.globalScaleFactor = 1;
                int count = Mathf.Min(32, rigs.Count - start);
                headChop.targetBones = new VRCHeadChop.HeadChopBone[count];
                for (int index = 0; index < count; index++)
                {
                    headChop.targetBones[index] = new VRCHeadChop.HeadChopBone
                    {
                        transform = rigs[start + index].Anchor,
                        scaleFactor = 1
                    };
                }
            }

            return rigs;
        }

        private static void BuildCapture(ModuleRig rig, CameraControlSettings settings, CameraControlAssets assets)
        {
            CameraControlModule module = rig.Module;
            Transform capture = Child("Capture", module.bEnableWallProbe ? rig.Follow : rig.Goal);
            rig.Camera = capture.gameObject.AddComponent<Camera>();
            rig.Camera.enabled = false;
            rig.Camera.fieldOfView = CameraControlPackage.CaptureFov;
            rig.Camera.nearClipPlane = settings.nearClip;
            rig.Camera.farClipPlane = CameraControlPackage.CaptureFar;
            rig.Camera.depth = -10;
            rig.Camera.clearFlags = CameraClearFlags.Skybox;
            rig.Camera.allowHDR = false;
            rig.Camera.allowMSAA = false;
            rig.Camera.stereoTargetEye = StereoTargetEyeMask.None;
            rig.Camera.cullingMask = CameraControlPackage.CaptureMask(module);
            rig.Camera.targetTexture = assets.Texture;
            if (module.bEnableWallProbe)
            {
                BuildWallProbe(rig);
            }

            if (module.bEnableDepthOfField)
            {
                rig.DepthCamera = Child("Depth capture", capture).gameObject.AddComponent<Camera>();
                rig.DepthCamera.CopyFrom(rig.Camera);
                rig.DepthCamera.targetTexture = assets.DepthTexture;
                rig.DepthCamera.clearFlags = CameraClearFlags.SolidColor;
                rig.DepthCamera.depth = rig.Camera.depth - 1;
            }
        }

        private static void BuildWallProbe(ModuleRig rig)
        {
            CameraControlModule module = rig.Module;
            float clearance = module.WallClearance.Default;
            Vector3 position = module.BasePosition;
            Vector3 direction = position.sqrMagnitude > 0.000001f ? position.normalized : Vector3.forward;
            Transform metricParent = rig.Follow;
            for (int axis = 0; axis < 3; axis++)
            {
                Transform metric = Child(axis == 0 ? "Squared position" : "XYZ"[axis].ToString(), metricParent);
                Vector3 scale = Vector3.one;
                scale[axis] = position[axis] * position[axis];
                metric.localScale = scale;
                rig.MetricAxes[axis] = metric;
                metricParent = metric;
            }

            Transform diagonal = Child("Length source", metricParent);
            diagonal.localRotation = Quaternion.FromToRotation(Vector3.right, Vector3.one.normalized);
            rig.Sum = Child("Length and clearance", rig.Follow);
            rig.Sum.localScale = new Vector3(position.magnitude, 1, clearance);

            VRCScaleConstraint length = Constraint<VRCScaleConstraint>(rig.Sum);
            length.AffectsScaleX = true;
            length.AffectsScaleY = length.AffectsScaleZ = false;
            length.ScaleOffset = new Vector3(Mathf.Sqrt(3), 1, 1);
            length.Sources.Add(new VRCConstraintSource(diagonal, 1));
            length.Sources.Add(new VRCConstraintSource(rig.Follow, 1));
            Transform sum = Child("Padded length source", rig.Sum);
            sum.localRotation = Quaternion.FromToRotation(Vector3.forward, new Vector3(1, 0, 1).normalized);

            Transform aim = Child("Direction", rig.Follow);
            aim.localRotation = Quaternion.LookRotation(direction);
            VRCAimConstraint aimConstraint = Constraint<VRCAimConstraint>(aim);
            aimConstraint.AimAxis = Vector3.forward;
            aimConstraint.UpAxis = Vector3.up;
            aimConstraint.RotationAtRest = aim.localEulerAngles;
            aimConstraint.Sources.Add(new VRCConstraintSource(rig.Goal, 1));

            Transform probe = Child("Wall probe", aim);
            VRCScaleConstraint paddedLength = Constraint<VRCScaleConstraint>(probe);
            paddedLength.AffectsScaleX = paddedLength.AffectsScaleY = false;
            paddedLength.AffectsScaleZ = true;
            paddedLength.ScaleOffset = new Vector3(1, 1, 2);
            paddedLength.Sources.Add(new VRCConstraintSource(sum, 1));

            Transform hit = Child("Wall result", rig.Follow);
            hit.localPosition = position + direction * clearance;
            hit.localRotation = aim.localRotation;
            VRCRotationConstraint hitRotation = Constraint<VRCRotationConstraint>(hit);
            hitRotation.Sources.Add(new VRCConstraintSource(aim, 1));
            Raycast(probe, hit, 1, "");
            rig.Clearance = Child("Clearance", hit);
            rig.Clearance.localPosition = Vector3.back * clearance;
            rig.NearProbe = Raycast(Child("Near probe", aim), null, clearance, CameraControlPackage.Parameter(module, "Near"));

            rig.Camera.transform.localPosition = position;
            rig.Camera.transform.localRotation = Quaternion.Euler(module.Rotation);
            rig.CameraPosition = Constraint<VRCPositionConstraint>(rig.Camera.transform);
            rig.CameraPosition.Sources.Add(new VRCConstraintSource(rig.Clearance, 1));
            rig.CameraPosition.Sources.Add(new VRCConstraintSource(rig.Follow, 0));
            VRCRotationConstraint rotation = Constraint<VRCRotationConstraint>(rig.Camera.transform);
            rotation.Sources.Add(new VRCConstraintSource(rig.Goal, 1));
        }

        private static VRCRaycast Raycast(Transform root, Transform result, float distance, string parameter)
        {
            VRCRaycast ray = root.gameObject.AddComponent<VRCRaycast>();
            ray.Version = VRCRaycast.RaycastComponentVersion.Version_1_1;
            ray.RootTransform = root;
            ray.RaycastDirection = Vector3.forward;
            ray.Distance = distance;
            ray.ApplyTransformScale = true;
            ray.RaycastCollisionMode = VRCRaycast.CollisionMode.HitWorlds;
            ray.ResultTransform = result;
            ray.ApplyRotation = false;
            ray.BehaviorOnMiss = VRCRaycast.MissBehavior.SnapToEnd;
            ray.Parameter = parameter;
            return ray;
        }

        private static T Constraint<T>(Transform target) where T : VRCConstraintBase
        {
            T constraint = target.gameObject.AddComponent<T>();
            constraint.IsActive = true;
            constraint.Locked = true;
            constraint.GlobalWeight = 1;
            constraint.Sources.Clear();
            return constraint;
        }

        private static Transform Child(string name, Transform parent)
        {
            Transform child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        private static void RemoveOldRig(CameraControlSettings settings)
        {
            var anchors = new HashSet<Transform> { settings.thirdPersonMount, settings.firstPersonMount };
            foreach (VRCHeadChop headChop in settings.GetComponents<VRCHeadChop>())
            {
                var retained = new List<VRCHeadChop.HeadChopBone>();
                foreach (VRCHeadChop.HeadChopBone bone in headChop.targetBones)
                {
                    if (!anchors.Contains(bone.transform))
                    {
                        retained.Add(bone);
                    }
                }

                if (retained.Count == 0)
                {
                    UnityEngine.Object.DestroyImmediate(headChop);
                }
                else
                {
                    headChop.targetBones = retained.ToArray();
                }
            }

            Transform[] previousTransforms =
            {
                settings.GeneratedRig,
                settings.thirdPersonMount,
                settings.thirdPersonFollow,
                settings.firstPersonMount,
                settings.outputSphere ? settings.outputSphere.transform : null,
                settings.firstPersonCamera ? settings.firstPersonCamera.transform : null,
                settings.thirdPersonCamera ? settings.thirdPersonCamera.transform : null
            };
            foreach (Transform transform in previousTransforms)
            {
                if (transform && transform != settings.transform && transform.IsChildOf(settings.transform))
                {
                    UnityEngine.Object.DestroyImmediate(transform.gameObject);
                }
            }

            settings.thirdPersonMount = settings.thirdPersonFollow = settings.thirdPersonWallProbe
                = settings.thirdPersonWallResult = settings.firstPersonMount = null;
            settings.thirdPersonCamera = settings.firstPersonCamera = null;
        }
    }
}
