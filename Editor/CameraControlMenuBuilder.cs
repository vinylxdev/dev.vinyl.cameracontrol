// Vinyl - vinyl.dev

using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Vinyl.CameraControl.Editor
{
    internal static class CameraControlMenuBuilder
    {
        public static VRCExpressionsMenu Build(CameraControlSettings settings, CameraControlAssets assets)
        {
            var parameters = new List<VRCExpressionParameters.Parameter>
            {
                Parameter(CameraControlPackage.ModeParameter, VRCExpressionParameters.ValueType.Int, settings.DefaultCamera)
            };
            var rootControls = new List<VRCExpressionsMenu.Control>
            {
                Toggle("Off", CameraControlPackage.ModeParameter, 0)
            };
            foreach (CameraControlModule module in settings.Modules)
            {
                VRCExpressionsMenu camera = assets.Menu("Camera_" + module.ModeValue + ".asset");
                camera.controls.Add(Toggle("Active camera", CameraControlPackage.ModeParameter, module.ModeValue));
                string match = CameraControlPackage.Parameter(module, "MatchVRCCameraFOV");
                parameters.Add(Parameter(match, VRCExpressionParameters.ValueType.Bool, module.bMatchVRCCameraFov ? 1 : 0));
                camera.controls.Add(Toggle("Match VRChat lens", match, 1));
                AddSlider(camera, parameters, module, "FOV", "FOV", module.Fov.NormalizedDefault);
                if (module.bExposeLag)
                {
                    AddSlider(camera, parameters, module, "Camera lag", "Lag", module.Lag.NormalizedDefault);
                }

                if (module.bEnableWallProbe)
                {
                    AddSlider(camera, parameters, module, "Wall clearance", "Clearance", module.WallClearance.NormalizedDefault);
                }

                VRCExpressionsMenu offsets = assets.Menu("Offsets_" + module.ModeValue + ".asset");
                AddSlider(offsets, parameters, module, "X offset", "X", NormalizeZero(module.OffsetX));
                AddSlider(offsets, parameters, module, "Y offset", "Y", NormalizeZero(module.OffsetY));
                AddSlider(offsets, parameters, module, "Z offset", "Z", NormalizeZero(module.OffsetZ));
                camera.controls.Add(Submenu("Position offsets", offsets));

                VRCExpressionsMenu rotations = assets.Menu("RotationOffsets_" + module.ModeValue + ".asset");
                AddSlider(rotations, parameters, module, "X rotation", "RotationX", 0.5f);
                AddSlider(rotations, parameters, module, "Y rotation", "RotationY", 0.5f);
                AddSlider(rotations, parameters, module, "Z rotation", "RotationZ", 0.5f);
                camera.controls.Add(Submenu("Rotation offsets", rotations));

                if (module.bEnableDepthOfField)
                {
                    VRCExpressionsMenu lens = assets.Menu("Lens_" + module.ModeValue + ".asset");
                    AddSlider(lens, parameters, module, "Focus distance", "Focus", module.FocusDistance.NormalizedDefault);
                    AddSlider(lens, parameters, module, "Aperture", "Aperture", module.Aperture.NormalizedDefault);
                    string autofocus = CameraControlPackage.Parameter(module, "AutoFocus");
                    parameters.Add(Parameter(autofocus, VRCExpressionParameters.ValueType.Bool, module.bAutoFocus ? 1 : 0));
                    lens.controls.Add(Toggle("Autofocus", autofocus, 1));
                    camera.controls.Add(Submenu("Focus and aperture", lens));
                }

                rootControls.Add(Submenu(module.Name, camera));
            }

            assets.Parameters.parameters = parameters.ToArray();
            VRCExpressionsMenu root = assets.Menu("Menu.asset");
            VRCExpressionsMenu page = root;
            int index = 0;
            int pageNumber = 1;
            while (index < rootControls.Count)
            {
                int capacity = rootControls.Count - index > 8 ? 7 : 8;
                for (int count = 0; count < capacity && index < rootControls.Count; count++)
                {
                    page.controls.Add(rootControls[index++]);
                }

                if (index < rootControls.Count)
                {
                    VRCExpressionsMenu next = assets.Menu("Menu_Page_" + pageNumber++ + ".asset");
                    page.controls.Add(Submenu("More", next));
                    page = next;
                }
            }

            return root;
        }

        public static float NormalizeZero(Vector2 range)
        {
            return range.x == range.y ? 0 : Mathf.InverseLerp(range.x, range.y, 0);
        }

        private static void AddSlider(VRCExpressionsMenu menu, List<VRCExpressionParameters.Parameter> parameters,
            CameraControlModule module, string label, string suffix, float defaultValue)
        {
            string name = CameraControlPackage.Parameter(module, suffix);
            parameters.Add(Parameter(name, VRCExpressionParameters.ValueType.Float, defaultValue));
            menu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = label,
                type = VRCExpressionsMenu.Control.ControlType.RadialPuppet,
                parameter = new VRCExpressionsMenu.Control.Parameter(),
                subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = name } }
            });
        }

        private static VRCExpressionParameters.Parameter Parameter(string name, VRCExpressionParameters.ValueType type, float value)
        {
            return new VRCExpressionParameters.Parameter
            {
                name = name,
                valueType = type,
                defaultValue = value,
                saved = name != CameraControlPackage.ModeParameter,
                networkSynced = false
            };
        }

        private static VRCExpressionsMenu.Control Toggle(string label, string parameter, int value)
        {
            return new VRCExpressionsMenu.Control
            {
                name = label,
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = parameter },
                value = value
            };
        }

        private static VRCExpressionsMenu.Control Submenu(string label, VRCExpressionsMenu menu)
        {
            return new VRCExpressionsMenu.Control
            {
                name = label,
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                parameter = new VRCExpressionsMenu.Control.Parameter(),
                subMenu = menu
            };
        }
    }
}
