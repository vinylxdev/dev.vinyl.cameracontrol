// Vinyl - vinyl.dev

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vinyl.CameraControl
{
    public enum CameraControlView
    {
        ThirdPerson,
        FirstPerson
    }

    public enum CameraControlComparison
    {
        Greater,
        GreaterOrEqual,
        Less,
        LessOrEqual,
        Equal,
        NotEqual
    }

    [Serializable]
    public sealed class CameraControlModule
    {
        [Tooltip("Name shown in the camera list and in-game menu.")]
        public string Name;
        [HideInInspector]
        public int ModeValue;
        [Tooltip("Choose first-person or third-person visibility for the capture.")]
        public CameraControlView View;

        [Tooltip("Use your layer selection instead of the capture view's default layers.")]
        public bool bUseCustomCullingMask;
        [Tooltip("Layers rendered by this camera when the custom culling mask is enabled.")]
        public LayerMask CullingMask = ~0;

        [Tooltip("Humanoid bone that this camera follows.")]
        public HumanBodyBones Attachment;
        [Tooltip("Ignore pitch from the attachment bone.")]
        public bool bLockPitch;
        [Tooltip("Ignore yaw from the attachment bone.")]
        public bool bLockYaw;
        [Tooltip("Ignore roll from the attachment bone.")]
        public bool bLockRoll;
        [Tooltip("Camera rotation relative to its attachment, in degrees.")]
        public Vector3 Rotation;

        [Tooltip("Follow the VRChat camera's field of view instead of the manual FOV.")]
        public bool bMatchVRCCameraFov = true;
        [Tooltip("Manual vertical field of view, in degrees.")]
        public CameraControlRange Fov = new CameraControlRange(60, 20, 120);

        [Tooltip("Blur out-of-focus surfaces. Adds one depth render while this camera is active.")]
        public bool bEnableDepthOfField;
        [Tooltip("Manual focus distance in metres. Autofocus overrides this while enabled.")]
        public CameraControlRange FocusDistance = new CameraControlRange(3, 0.1f, 50);
        [Tooltip("Lens f-number. Lower values produce a shallower depth of field.")]
        public CameraControlRange Aperture = new CameraControlRange(5.6f, 1, 22);
        [Tooltip("Continuously focus on the visible surface at the centre of the frame.")]
        public bool bAutoFocus;

        [Tooltip("Zoom while the configured expressions match.")]
        public bool bEnableZoom;
        [Tooltip("FOV reduction in degrees while the zoom expressions match.")]
        [Min(0)]
        public float ZoomAmount = 20;
        [Tooltip("Seconds to blend zoom in or out. Zero switches instantly.")]
        [Min(0)]
        public float ZoomSmoothing = 0.2f;
        [Tooltip("Seconds the zoom conditions must stay true before activation. Zero disables the delay.")]
        [Min(0)]
        public float ZoomHoldTime = 0.25f;
        [Tooltip("Animator parameter conditions that activate zoom.")]
        public List<CameraControlExpression> ZoomExpressions = new List<CameraControlExpression>();

        [HideInInspector]
        public int ZoomLeftGesture = -1;
        [HideInInspector]
        public int ZoomRightGesture = -1;
        [HideInInspector]
        public bool bZoomGestureCombo;
        [HideInInspector]
        public bool bZoomUseParameter;
        [HideInInspector]
        public string ZoomParameter;
        [HideInInspector]
        public AnimatorControllerParameterType ZoomParameterType = AnimatorControllerParameterType.Float;
        [HideInInspector]
        public CameraControlComparison ZoomComparison = CameraControlComparison.GreaterOrEqual;
        [HideInInspector]
        public float ZoomThreshold = 0.5f;
        [HideInInspector]
        public bool bZoomBoolValue = true;

        [Tooltip("Add a camera-follow delay wheel to the in-game menu.")]
        public bool bExposeLag;
        [Tooltip("Camera-follow delay, in seconds.")]
        public CameraControlRange Lag = new CameraControlRange(0.03f, 0, 1);

        [Tooltip("Move the camera inward when a world wall blocks its position.")]
        public bool bEnableWallProbe;
        [Tooltip("Space kept between the camera and walls, in metres.")]
        public CameraControlRange WallClearance = new CameraControlRange(0.1f, 0.001f, 0.5f);

        [Tooltip("Extra movement along the attachment's X axis, in metres.")]
        public Vector2 OffsetX = new Vector2(-0.5f, 0.5f);
        [Tooltip("Extra movement along the attachment's Y axis, in metres.")]
        public Vector2 OffsetY = new Vector2(-0.5f, 0.5f);
        [Tooltip("Extra movement along the attachment's Z axis, in metres.")]
        public Vector2 OffsetZ = new Vector2(-0.5f, 0.5f);
        [Tooltip("Camera position relative to its attachment, in metres.")]
        [HideInInspector]
        public Vector3 BasePosition;

        public static CameraControlModule CreateThirdPerson(int modeValue = 1)
        {
            return new CameraControlModule
            {
                Name = "Third Person",
                ModeValue = modeValue,
                View = CameraControlView.ThirdPerson,
                Attachment = HumanBodyBones.Head,
                bLockRoll = true,
                BasePosition = new Vector3(0.3590659f, 0.04177483f, -0.369516f),
                Rotation = new Vector3(10.17529f, 351.9801f, 1.10122f),
                bMatchVRCCameraFov = false,
                Fov = new CameraControlRange(90, 20, 120),
                bEnableDepthOfField = true,
                bEnableZoom = true,
                ZoomAmount = 40,
                ZoomExpressions = new List<CameraControlExpression>
                {
                    new CameraControlExpression { Parameter = "EyeClosedLeft" }
                },
                bExposeLag = true,
                Lag = new CameraControlRange(0.2f, 0, 1),
                bEnableWallProbe = true
            };
        }

        public static CameraControlModule CreateFirstPerson(int modeValue = 2)
        {
            return new CameraControlModule
            {
                Name = "First Person",
                ModeValue = modeValue,
                View = CameraControlView.FirstPerson,
                Attachment = HumanBodyBones.Head,
                BasePosition = new Vector3(0, 0.08f, 0.08f)
            };
        }
    }
}
