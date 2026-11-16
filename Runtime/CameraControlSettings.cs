// Vinyl - vinyl.dev

using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace Vinyl.CameraControl
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Vinyl/CameraControl Settings")]
    public sealed class CameraControlSettings : MonoBehaviour, IEditorOnly
    {
        [Tooltip("Capture resolution. UHD 4K is 3840 x 2160.")]
        public Vector2Int resolution = new Vector2Int(3840, 2160);
        [Tooltip("Camera presets available in the in-game menu.")]
        public List<CameraControlModule> Modules;
        [Tooltip("Camera selected when the avatar loads. Off disables the camera output.")]
        public int DefaultCamera;

        [HideInInspector]
        public int SchemaVersion;
        [HideInInspector]
        public Transform GeneratedRig;
        [HideInInspector]
        public Object GeneratedControllerComponent;
        [HideInInspector]
        public Object ExpressionMenu;
        [HideInInspector]
        public string GeneratedAssetDirectory;
        [HideInInspector]
        public string GeneratedPrefabPath;
        [HideInInspector]
        public List<string> GeneratedMenuPaths = new List<string>();

        [HideInInspector]
        public bool matchVRCCameraFov = true;
        [HideInInspector]
        public float fieldOfView = 60;

        [HideInInspector]
        public HumanBodyBones thirdPersonAttachment = HumanBodyBones.Head;
        [HideInInspector]
        public Vector3 thirdPersonPosition = new Vector3(0.65f, 0.45f, -1.6f);
        [HideInInspector]
        public Vector3 thirdPersonRotation = new Vector3(10, -12, 0);
        [HideInInspector]
        public float thirdPersonLag = 0.2f;
        [HideInInspector]
        public float thirdPersonWallPadding = 0.1f;

        [HideInInspector]
        public HumanBodyBones firstPersonAttachment = HumanBodyBones.Head;
        [HideInInspector]
        public Vector3 firstPersonPosition = new Vector3(0, 0.08f, 0.08f);
        [HideInInspector]
        public Vector3 firstPersonRotation;

        [Tooltip("Closest visible distance from the camera, in metres.")]
        [Min(0.001f)]
        public float nearClip = 0.01f;

        [Tooltip("Centre of the output coverage sphere, in avatar metres.")]
        public Vector3 outputPosition = Vector3.zero;
        [Tooltip("Output coverage radius in avatar metres. The VRChat camera receives the feed anywhere inside.")]
        [Min(0.1f)]
        public float outputRadius = 10f;

        [HideInInspector]
        public Transform thirdPersonMount;
        [HideInInspector]
        public Transform thirdPersonFollow;
        [HideInInspector]
        public Transform thirdPersonWallProbe;
        [HideInInspector]
        public Transform thirdPersonWallResult;
        [HideInInspector]
        public Transform firstPersonMount;
        [HideInInspector]
        public Camera thirdPersonCamera;
        [HideInInspector]
        public Camera firstPersonCamera;

        [HideInInspector]
        public MeshRenderer outputSphere;
        [HideInInspector]
        public RenderTexture renderTexture;
        [HideInInspector]
        public Material outputMaterial;
        [HideInInspector]
        public RuntimeAnimatorController controller;
        [HideInInspector]
        public Object expressionParameters;
    }
}
