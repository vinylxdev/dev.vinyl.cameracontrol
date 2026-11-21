// Vinyl - vinyl.dev

using System;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Serialization;
using VRC.SDK3.Avatars.Components;
using AnimatorControllerParameterType = UnityEngine.AnimatorControllerParameterType;

namespace Vinyl.CameraControl.Editor
{
    [CustomEditor(typeof(CameraControlSettings))]
    public sealed class CameraControlSettingsEditor : UnityEditor.Editor
    {
        private static readonly Vector2Int[] ResolutionPresets =
        {
            new Vector2Int(1920, 1080),
            new Vector2Int(2560, 1440),
            new Vector2Int(3840, 2160)
        };
        private static readonly GUIContent[] ResolutionLabels =
        {
            new GUIContent("1080p", "Capture at 1920 × 1080 pixels."),
            new GUIContent("1440p", "Capture at 2560 × 1440 pixels."),
            new GUIContent("4K UHD", "Capture at 3840 × 2160 pixels."),
            new GUIContent("Custom", "Enter your own capture width and height.")
        };
        private static readonly GUIContent[] ZoomParameterTypes =
        {
            new GUIContent("Float", "Decimal parameter value."),
            new GUIContent("Int", "Whole-number parameter value."),
            new GUIContent("Bool", "True or false parameter value.")
        };
        private static readonly int[] ZoomParameterTypeValues =
        {
            (int)AnimatorControllerParameterType.Float,
            (int)AnimatorControllerParameterType.Int,
            (int)AnimatorControllerParameterType.Bool
        };
        private static readonly GUIContent[] ZoomComparisons =
        {
            new GUIContent(">", "Greater than the threshold."),
            new GUIContent(">=", "Greater than or equal to the threshold."),
            new GUIContent("<", "Less than the threshold."),
            new GUIContent("<=", "Less than or equal to the threshold."),
            new GUIContent("==", "Equal to the threshold."),
            new GUIContent("!=", "Different from the threshold.")
        };
        private static readonly GUIContent[] ZoomJoins =
        {
            new GUIContent("AND", "Require this expression and the preceding expression."),
            new GUIContent("OR", "Accept this expression as an alternative.")
        };

        [SerializeField, FormerlySerializedAs("cameraTab")]
        private int selectedModule;
        [SerializeField, FormerlySerializedAs("showCapture")]
        private bool bShowCapture = true;
        [SerializeField, FormerlySerializedAs("showCoverage")]
        private bool bShowCoverage;
        [SerializeField, FormerlySerializedAs("showAdvanced")]
        private bool bShowAdvanced;
        [SerializeField, FormerlySerializedAs("customResolution")]
        private bool bUseCustomResolution;
        [SerializeField]
        private bool bShowPreview;

        private ReorderableList moduleList;
        private ReorderableList zoomExpressions;
        private GUIStyle sectionStyle;
        private GUIStyle sectionHeaderStyle;
        private bool bSectionStylesUseProSkin;
        private CameraControlPreview preview;
        private CameraControlModule previewModule;
        private bool bPreviewZoom;
        private double nextPreviewFrame;
        private bool bHasPendingChanges;
        private bool bHidTools;
        private bool bToolsWereHidden;
        private Quaternion rotationDragStart;
        private string feedback;
        private MessageType feedbackType;

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Selection.selectionChanged += RestoreTools;
            var settings = (CameraControlSettings)target;
            bHasPendingChanges |= !settings.GeneratedRig || !settings.controller;
            if (settings.SchemaVersion < CameraControlGenerator.CurrentSchemaVersion)
            {
                Undo.RecordObject(settings, "Upgrade CameraControl settings");
                CameraControlGenerator.EnsureConfiguration(settings);
                EditorUtility.SetDirty(settings);
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
                bHasPendingChanges = true;
            }

            serializedObject.Update();
            moduleList = new ReorderableList(serializedObject, serializedObject.FindProperty("Modules"), true, true, true, true);
            moduleList.index = Mathf.Clamp(selectedModule, 0, settings.Modules.Count - 1);
            moduleList.onSelectCallback = list => SceneView.RepaintAll();
            moduleList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Camera modules");
            moduleList.drawElementCallback = (rect, index, bIsActive, bIsFocused) =>
            {
                SerializedProperty module = moduleList.serializedProperty.GetArrayElementAtIndex(index);
                rect.y += 2;
                rect.height = EditorGUIUtility.singleLineHeight;
                var name = new Rect(rect.x, rect.y, Mathf.Max(80, rect.width - 70), rect.height);
                Field(name, module.FindPropertyRelative("Name"), "");
                EditorGUI.LabelField(
                    new Rect(name.xMax + 5, rect.y, 65, rect.height),
                    "Mode " + module.FindPropertyRelative("ModeValue").intValue,
                    EditorStyles.miniLabel);
            };
            moduleList.onAddDropdownCallback = (rect, list) =>
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("Third-person camera"), false, () => AddModule(false));
                menu.AddItem(new GUIContent("First-person camera"), false, () => AddModule(true));
                menu.DropDown(rect);
            };
            moduleList.onCanAddCallback = list => list.count < 255;
            moduleList.onRemoveCallback = list =>
            {
                ReorderableList.defaultBehaviours.DoRemoveButton(list);
                serializedObject.ApplyModifiedProperties();
                if (!settings.Modules.Any(module => module.ModeValue == settings.DefaultCamera))
                {
                    settings.DefaultCamera = 0;
                    EditorUtility.SetDirty(settings);
                }

                serializedObject.Update();
                bHasPendingChanges = true;
                feedback = null;
                SceneView.RepaintAll();
            };
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Selection.selectionChanged -= RestoreTools;
            RestoreTools();
            ReleasePreview();
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            RestoreTools();
            ReleasePreview();
        }

        private void RestoreTools()
        {
            if (bHidTools)
            {
                Tools.hidden = bToolsWereHidden;
                bHidTools = false;
            }
        }

        private void ReleasePreview()
        {
            preview?.Dispose();
            preview = null;
            previewModule = null;
            bPreviewZoom = false;
            nextPreviewFrame = 0;
        }

        public override bool RequiresConstantRepaint()
        {
            return bShowPreview && preview != null && !EditorApplication.isPlayingOrWillChangePlaymode && target
                && moduleList != null && moduleList.index >= 0 && moduleList.index < moduleList.count;
        }

        private void AddModule(bool bIsFirstPerson)
        {
            serializedObject.ApplyModifiedProperties();
            var settings = (CameraControlSettings)target;
            Undo.RecordObject(settings, "Add camera module");
            int mode = CameraControlGenerator.NextModeValue(settings);
            CameraControlModule module = bIsFirstPerson
                ? CameraControlModule.CreateFirstPerson(mode)
                : CameraControlModule.CreateThirdPerson(mode);
            string name = module.Name;
            int number = 2;
            while (settings.Modules.Any(existing => existing.Name == module.Name))
            {
                module.Name = name + " " + number++;
            }

            settings.Modules.Add(module);
            EditorUtility.SetDirty(settings);
            PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            serializedObject.Update();
            moduleList.index = settings.Modules.Count - 1;
            bHasPendingChanges = true;
            feedback = null;
            Repaint();
        }

        public override void OnInspectorGUI()
        {
            var settings = (CameraControlSettings)target;
            float oldWidth = EditorGUIUtility.labelWidth;
            bool bOldWideMode = EditorGUIUtility.wideMode;
            try
            {
                EditorGUIUtility.wideMode = EditorGUIUtility.currentViewWidth >= 360;
                EditorGUIUtility.labelWidth = Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.4f, 110, 165);
                serializedObject.Update();
                var titleStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 20
                };
                EditorGUILayout.LabelField("Camera Control", titleStyle, GUILayout.Height(22));
                EditorGUILayout.LabelField("By Vinyl", EditorStyles.miniLabel);
                EditorGUILayout.Space(5);
                DrawCapture();
                EditorGUILayout.Space(5);
                moduleList.DoLayoutList();
                selectedModule = moduleList.index;
                if (selectedModule >= 0 && selectedModule < moduleList.count)
                {
                    DrawModule(moduleList.serializedProperty.GetArrayElementAtIndex(selectedModule));
                }
                else
                {
                    ReleasePreview();
                }

                EditorGUILayout.Space(4);
                DrawCoverage();
                DrawAdvanced(settings);
                if (serializedObject.ApplyModifiedProperties())
                {
                    bHasPendingChanges = true;
                    feedback = null;
                    SceneView.RepaintAll();
                }

                string error = CameraControlGenerator.GetValidationError(settings);
                if (error != null)
                {
                    EditorGUILayout.HelpBox(error, MessageType.Warning);
                }

                DrawApply(settings, error);
            }
            finally
            {
                EditorGUIUtility.labelWidth = oldWidth;
                EditorGUIUtility.wideMode = bOldWideMode;
            }
        }

        private void DrawCapture()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bShowCapture = Header(bShowCapture, "Capture");
                if (!bShowCapture)
                {
                    return;
                }

                using (BeginSectionPanel())
                {
                    SerializedProperty resolution = serializedObject.FindProperty("resolution");
                    int preset = bUseCustomResolution ? -1 : Array.IndexOf(ResolutionPresets, resolution.vector2IntValue);
                    if (preset < 0)
                    {
                        preset = ResolutionPresets.Length;
                    }

                    int next = EditorGUILayout.Popup(
                        new GUIContent("Resolution preset", "Choose a capture size, or Custom to enter width and height."),
                        preset, ResolutionLabels);
                    if (next != preset)
                    {
                        bUseCustomResolution = next == ResolutionPresets.Length;
                        if (!bUseCustomResolution)
                        {
                            resolution.vector2IntValue = ResolutionPresets[next];
                        }
                    }

                    if (next == ResolutionPresets.Length)
                    {
                        Field(resolution, "Resolution (px)");
                    }
                    else
                    {
                        EditorGUILayout.LabelField("Capture size", resolution.vector2IntValue.x + " × " + resolution.vector2IntValue.y + " px");
                    }

                    var settings = (CameraControlSettings)target;
                    GUIContent[] names = new[] { new GUIContent("Off", "Start with camera output disabled.") }
                        .Concat(settings.Modules.Select(module => new GUIContent(module.Name, "Start with this camera active."))).ToArray();
                    int[] values = new[] { 0 }.Concat(settings.Modules.Select(module => module.ModeValue)).ToArray();
                    SerializedProperty selected = serializedObject.FindProperty("DefaultCamera");
                    selected.intValue = EditorGUILayout.IntPopup(
                        new GUIContent("Default camera", selected.tooltip), selected.intValue, names, values);
                }
            }
        }

        private void DrawModule(SerializedProperty module)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(module.FindPropertyRelative("Name").stringValue, EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        bShowPreview = GUILayout.Toggle(bShowPreview,
                            new GUIContent("Preview", "Show a live editor preview of this camera."),
                            EditorStyles.miniButton, GUILayout.Width(65));
                    }

                    if (module.FindPropertyRelative("View").intValue == (int)CameraControlView.FirstPerson)
                    {
                        GUILayout.Label("Head won't be visible in game.", EditorStyles.wordWrappedMiniLabel);
                    }
                    else
                    {
                        GUILayout.FlexibleSpace();
                    }
                }

                DrawPreview();

                using (BeginSection("Capture and visibility"))
                {
                    Field(module.FindPropertyRelative("View"), "Capture view");
                    DrawCullingMask(module);
                }

                using (BeginSection("Attachment and placement"))
                {
                    Field(module.FindPropertyRelative("Attachment"), "Attach to");
                    Field(module.FindPropertyRelative("bLockPitch"), "Lock pitch (X)");
                    Field(module.FindPropertyRelative("bLockYaw"), "Lock yaw (Y)");
                    Field(module.FindPropertyRelative("bLockRoll"), "Lock roll (Z)");
                    Field(module.FindPropertyRelative("BasePosition"), "Position (m)");
                    if (module.FindPropertyRelative("View").intValue == (int)CameraControlView.FirstPerson)
                    {
                        DrawViewpointButton(module);
                    }

                    Field(module.FindPropertyRelative("Rotation"), "Rotation (°)");
                }

                using (BeginSection("Field of view"))
                {
                    Field(module.FindPropertyRelative("bMatchVRCCameraFov"), "Match VRChat lens");
                    DrawRange(module.FindPropertyRelative("Fov"), "FOV (°)");
                }

                using (BeginSection("Depth of field"))
                {
                    DrawDepthOfField(module);
                }

                using (BeginSection("Zoom"))
                {
                    DrawZoom(module);
                }

                using (BeginSection("Camera follow"))
                {
                    Field(module.FindPropertyRelative("bExposeLag"), "In-game lag slider");
                    DrawRange(module.FindPropertyRelative("Lag"), "Lag");
                }

                using (BeginSection("Wall avoidance"))
                {
                    SerializedProperty wall = module.FindPropertyRelative("bEnableWallProbe");
                    Field(wall, "Wall probe");
                    if (wall.boolValue)
                    {
                        DrawRange(module.FindPropertyRelative("WallClearance"), "Clearance (m)");
                    }
                }

                using (BeginSection("Position offset ranges (m)"))
                {
                    DrawOffsetRange(module.FindPropertyRelative("OffsetX"), "X");
                    DrawOffsetRange(module.FindPropertyRelative("OffsetY"), "Y");
                    DrawOffsetRange(module.FindPropertyRelative("OffsetZ"), "Z");
                }
            }
        }

        private void DrawViewpointButton(SerializedProperty module)
        {
            var settings = (CameraControlSettings)target;
            VRCAvatarDescriptor avatar = settings.GetComponentInParent<VRCAvatarDescriptor>();
            using (new EditorGUI.DisabledScope(!avatar || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button(new GUIContent("Move to avatar viewpoint", avatar
                    ? "Move this camera to the View Position on the avatar descriptor."
                    : "Place CameraControl beneath a VRChat avatar descriptor to use its viewpoint.")))
                {
                    serializedObject.ApplyModifiedProperties();
                    Matrix4x4 attachment = CameraControlGenerator.AttachmentMatrix(settings, settings.Modules[selectedModule]);
                    Vector3 position = avatar.transform.position + avatar.ViewPosition;
                    module.FindPropertyRelative("BasePosition").vector3Value = attachment.inverse.MultiplyPoint3x4(position);
                    Undo.SetCurrentGroupName("Move camera to avatar viewpoint");
                    bHasPendingChanges = true;
                    feedback = null;
                    nextPreviewFrame = 0;
                    SceneView.RepaintAll();
                }
            }
        }

        private EditorGUILayout.VerticalScope BeginSection(string label)
        {
            EditorGUILayout.VerticalScope section = BeginSectionPanel();
            GUILayout.Label(label, sectionHeaderStyle, GUILayout.ExpandWidth(true));
            EditorGUILayout.Space(3);
            return section;
        }

        private EditorGUILayout.VerticalScope BeginSectionPanel()
        {
            bool bIsProSkin = EditorGUIUtility.isProSkin;
            if (sectionStyle == null || sectionHeaderStyle == null || bSectionStylesUseProSkin != bIsProSkin)
            {
                sectionStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    padding = new RectOffset(8, 8, 5, 7),
                    margin = new RectOffset(0, 0, 0, 0)
                };
                sectionHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter
                };
                bSectionStylesUseProSkin = bIsProSkin;
            }

            EditorGUILayout.Space(4);
            var section = new EditorGUILayout.VerticalScope(sectionStyle);
            if (Event.current.type == EventType.Repaint)
            {
                Rect background = section.rect;
                background.xMin += 1;
                background.xMax -= 1;
                background.yMin += 1;
                background.yMax -= 1;
                EditorGUI.DrawRect(background, SectionBackgroundColor);
            }

            return section;
        }

        private static Color SectionBackgroundColor => EditorGUIUtility.isProSkin
            ? new Color(0.19f, 0.19f, 0.19f)
            : new Color(0.82f, 0.82f, 0.82f);

        private static void DrawCullingMask(SerializedProperty module)
        {
            SerializedProperty customMask = module.FindPropertyRelative("bUseCustomCullingMask");
            Field(customMask, "Custom culling mask");
            if (customMask.boolValue)
            {
                Field(module.FindPropertyRelative("CullingMask"), "Culling mask");
            }
        }

        private static void DrawDepthOfField(SerializedProperty module)
        {
            SerializedProperty depthOfField = module.FindPropertyRelative("bEnableDepthOfField");
            Field(depthOfField, "Enable depth of field");
            if (depthOfField.boolValue)
            {
                Field(module.FindPropertyRelative("bAutoFocus"), "Autofocus (centre)");
                DrawRange(module.FindPropertyRelative("FocusDistance"), "Focus distance (m)");
                DrawRange(module.FindPropertyRelative("Aperture"), "Aperture (f-number)");
            }
        }

        private static void DrawOffsetRange(SerializedProperty range, string label)
        {
            DrawBounds(range.FindPropertyRelative("x"), range.FindPropertyRelative("y"), label,
                "Minimum offset. " + range.tooltip, "Maximum offset. " + range.tooltip);
        }

        private void DrawZoom(SerializedProperty module)
        {
            SerializedProperty enabled = module.FindPropertyRelative("bEnableZoom");
            Field(enabled, "Enable zoom");
            if (!enabled.boolValue)
            {
                return;
            }

            Field(module.FindPropertyRelative("ZoomAmount"), "Zoom amount (°)");
            Field(module.FindPropertyRelative("ZoomSmoothing"), "Zoom smoothing (s)");
            Field(module.FindPropertyRelative("ZoomHoldTime"), "Zoom hold time (s)");
            SerializedProperty expressions = module.FindPropertyRelative("ZoomExpressions");
            if (zoomExpressions == null || zoomExpressions.serializedProperty.propertyPath != expressions.propertyPath)
            {
                zoomExpressions = new ReorderableList(serializedObject, expressions, true, true, true, true);
                zoomExpressions.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Zoom expressions");
                zoomExpressions.drawElementBackgroundCallback = DrawZoomExpressionBackground;
                zoomExpressions.elementHeightCallback = index =>
                {
                    SerializedProperty expression = zoomExpressions.serializedProperty.GetArrayElementAtIndex(index);
                    int rows = expression.FindPropertyRelative("ParameterType").intValue == (int)AnimatorControllerParameterType.Bool ? 3 : 4;
                    return (rows + (index > 0 ? 1 : 0)) * (EditorGUIUtility.singleLineHeight + 2) + 6;
                };
                zoomExpressions.drawElementCallback = (rect, index, bIsActive, bIsFocused) =>
                    DrawZoomExpression(rect, zoomExpressions.serializedProperty.GetArrayElementAtIndex(index), index);
                zoomExpressions.onAddCallback = list =>
                {
                    int index = list.serializedProperty.arraySize++;
                    SerializedProperty expression = list.serializedProperty.GetArrayElementAtIndex(index);
                    expression.FindPropertyRelative("Join").intValue = (int)CameraControlExpressionJoin.And;
                    expression.FindPropertyRelative("Parameter").stringValue = "";
                    expression.FindPropertyRelative("ParameterType").intValue = (int)AnimatorControllerParameterType.Float;
                    expression.FindPropertyRelative("Comparison").intValue = (int)CameraControlComparison.GreaterOrEqual;
                    expression.FindPropertyRelative("Threshold").floatValue = 0.5f;
                    expression.FindPropertyRelative("BoolValue").boolValue = true;
                    list.index = index;
                };
                zoomExpressions.onReorderCallback = list =>
                {
                    bHasPendingChanges = true;
                    feedback = null;
                };
            }

            zoomExpressions.DoLayoutList();
        }

        private static void DrawZoomExpressionBackground(Rect rect, int index, bool bIsActive, bool bIsFocused)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            EditorGUI.DrawRect(rect, SectionBackgroundColor);
            if (bIsActive)
            {
                ReorderableList.defaultBehaviours.DrawElementBackground(rect, index, bIsActive, bIsFocused, true);
            }
        }

        private static void DrawZoomExpression(Rect rect, SerializedProperty expression, int index)
        {
            rect.y += 3;
            rect.height = EditorGUIUtility.singleLineHeight;
            Rect NextLine()
            {
                Rect line = rect;
                rect.y += rect.height + 2;
                return line;
            }

            if (index > 0)
            {
                SerializedProperty join = expression.FindPropertyRelative("Join");
                join.intValue = EditorGUI.Popup(
                    NextLine(), new GUIContent("Combine", "AND is evaluated before OR."), join.intValue, ZoomJoins);
            }

            Field(NextLine(), expression.FindPropertyRelative("Parameter"), "Parameter name");
            SerializedProperty type = expression.FindPropertyRelative("ParameterType");
            type.intValue = EditorGUI.IntPopup(
                NextLine(), new GUIContent("Parameter type", type.tooltip), type.intValue, ZoomParameterTypes, ZoomParameterTypeValues);
            if (type.intValue == (int)AnimatorControllerParameterType.Bool)
            {
                Field(NextLine(), expression.FindPropertyRelative("BoolValue"), "Required value");
            }
            else
            {
                SerializedProperty comparison = expression.FindPropertyRelative("Comparison");
                comparison.intValue = EditorGUI.Popup(
                    NextLine(), new GUIContent("Comparison", comparison.tooltip), comparison.intValue, ZoomComparisons);
                SerializedProperty threshold = expression.FindPropertyRelative("Threshold");
                if (type.intValue == (int)AnimatorControllerParameterType.Int)
                {
                    threshold.floatValue = EditorGUI.IntField(
                        NextLine(), new GUIContent("Threshold", threshold.tooltip), Mathf.RoundToInt(threshold.floatValue));
                }
                else
                {
                    Field(NextLine(), threshold, "Threshold");
                }
            }
        }

        private void DrawPreview()
        {
            if (!bShowPreview)
            {
                ReleasePreview();
                return;
            }

            var settings = (CameraControlSettings)target;
            CameraControlModule module = settings.Modules.ElementAtOrDefault(selectedModule);
            string error = CameraControlPreview.GetError(settings, module);
            if (error != null)
            {
                ReleasePreview();
                EditorGUILayout.HelpBox(error, MessageType.Info);
                return;
            }

            if (previewModule != module)
            {
                previewModule = module;
                bPreviewZoom = false;
                nextPreviewFrame = 0;
            }

            using (new EditorGUI.DisabledScope(!module.bEnableZoom))
            {
                bool bZoom = GUILayout.Toggle(bPreviewZoom && module.bEnableZoom,
                    new GUIContent("Preview zoom", "Toggle zoom to preview its amount, hold time, and smoothing."),
                    EditorStyles.miniButton, GUILayout.Width(100));
                if (bZoom != bPreviewZoom)
                {
                    bPreviewZoom = bZoom;
                    nextPreviewFrame = 0;
                }
            }

            float aspect = (float)settings.resolution.x / settings.resolution.y;
            float height = Mathf.Clamp((EditorGUIUtility.currentViewWidth - 55) / aspect, 80, 240);
            Rect rect = EditorGUILayout.GetControlRect(false, height, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                if (preview == null)
                {
                    preview = new CameraControlPreview();
                }

                if (EditorApplication.timeSinceStartup >= nextPreviewFrame)
                {
                    preview.Render(settings, module, bPreviewZoom);
                    nextPreviewFrame = EditorApplication.timeSinceStartup + 1d / 30;
                }

                EditorGUI.DrawRect(rect, Color.black);
                if (preview.Texture)
                {
                    EditorGUI.DrawPreviewTexture(rect, preview.Texture, null, ScaleMode.ScaleToFit, aspect);
                }
            }

            float fov = preview != null && preview.Camera ? preview.Camera.fieldOfView : module.Fov.Default;
            EditorGUILayout.LabelField("FOV " + fov.ToString("0.#") + "°", EditorStyles.miniLabel);
            EditorGUILayout.Space(4);
        }

        private static void DrawRange(SerializedProperty range, string label)
        {
            Field(range.FindPropertyRelative("Default"), label + " default", range.tooltip);
            DrawBounds(range.FindPropertyRelative("Min"), range.FindPropertyRelative("Max"), label + " range",
                "Lower limit. " + range.tooltip, "Upper limit. " + range.tooltip);
        }

        private static void DrawBounds(
            SerializedProperty min,
            SerializedProperty max,
            string label,
            string minimumTooltip,
            string maximumTooltip)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                float oldWidth = EditorGUIUtility.labelWidth;
                try
                {
                    EditorGUIUtility.labelWidth = 28;
                    Field(min, "Min", minimumTooltip);
                    Field(max, "Max", maximumTooltip);
                }
                finally
                {
                    EditorGUIUtility.labelWidth = oldWidth;
                }
            }
        }

        private void DrawCoverage()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bShowCoverage = Header(bShowCoverage, "Output coverage");
                if (bShowCoverage)
                {
                    using (BeginSectionPanel())
                    {
                        Field(serializedObject.FindProperty("outputPosition"), "Centre (m)");
                        Field(serializedObject.FindProperty("outputRadius"), "Radius (m)");
                    }
                }
            }
        }

        private void DrawAdvanced(CameraControlSettings settings)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bShowAdvanced = Header(bShowAdvanced, "Advanced");
                if (!bShowAdvanced)
                {
                    return;
                }

                using (BeginSectionPanel())
                {
                    Field(serializedObject.FindProperty("nearClip"), "Near clipping (m)");
                    using (new EditorGUI.DisabledScope(true))
                    {
                        EditorGUILayout.ObjectField("Capture texture", settings.renderTexture, typeof(RenderTexture), false);
                        EditorGUILayout.ObjectField("FX controller", settings.controller, typeof(RuntimeAnimatorController), false);
                        EditorGUILayout.ObjectField("Camera menu", settings.ExpressionMenu, typeof(UnityEngine.Object), false);
                    }
                }
            }
        }

        private void DrawApply(CameraControlSettings settings, string error)
        {
            if (bHasPendingChanges)
            {
                EditorGUILayout.LabelField("Changes waiting to apply", EditorStyles.boldLabel);
            }

            bool bChangedTarget = false;
            Color oldBackgroundColor = GUI.backgroundColor;
            try
            {
                if (bHasPendingChanges)
                {
                    GUI.backgroundColor = new Color(1f, 0.75f, 0.25f);
                }

                using (new EditorGUI.DisabledScope(error != null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(new GUIContent("Apply Settings", "Regenerate the camera rig, assets, and menu using these settings."),
                        new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold }, GUILayout.Height(30)))
                    {
                        try
                        {
                            CameraControlSettings updated = CameraControlGenerator.Apply(settings);
                            bChangedTarget = updated != settings;
                            if (bChangedTarget)
                            {
                                Selection.activeGameObject = updated.gameObject;
                            }
                            else
                            {
                                serializedObject.Update();
                            }

                            bHasPendingChanges = false;
                            feedback = "Assets generated and prefab updated.";
                            feedbackType = MessageType.Info;
                        }
                        catch (Exception exception)
                        {
                            feedback = exception.Message;
                            feedbackType = MessageType.Error;
                            Debug.LogException(exception, settings);
                        }
                    }
                }
            }
            finally
            {
                GUI.backgroundColor = oldBackgroundColor;
            }

            if (bChangedTarget)
            {
                GUIUtility.ExitGUI();
            }

            if (feedback != null)
            {
                EditorGUILayout.HelpBox(feedback, feedbackType);
            }
        }

        public static void Apply(CameraControlSettings settings)
        {
            CameraControlSettings updated = CameraControlGenerator.Apply(settings);
            if (updated != settings)
            {
                Selection.activeGameObject = updated.gameObject;
            }
        }

        private static void Field(SerializedProperty property, string label, string tooltip = null)
        {
            EditorGUILayout.PropertyField(property, new GUIContent(label, tooltip ?? property.tooltip), true);
        }

        private static void Field(Rect rect, SerializedProperty property, string label)
        {
            EditorGUI.PropertyField(rect, property, new GUIContent(label, property.tooltip));
        }

        private static bool Header(bool bIsExpanded, string label)
        {
            Rect rect = EditorGUILayout.GetControlRect();
            rect.xMin += 14;
            bool bShouldExpand = EditorGUI.BeginFoldoutHeaderGroup(rect, bIsExpanded,
                new GUIContent(label, "Show or hide " + label.ToLowerInvariant() + " settings."));
            EditorGUI.EndFoldoutHeaderGroup();
            return bShouldExpand;
        }

        [DrawGizmo(GizmoType.Selected)]
        private static void DrawCoverageGizmo(CameraControlSettings settings, GizmoType _)
        {
            Color oldColor = Gizmos.color;
            Matrix4x4 oldMatrix = Gizmos.matrix;
            try
            {
                Gizmos.color = Color.green;
                Gizmos.matrix = settings.transform.localToWorldMatrix;
                Gizmos.DrawWireSphere(settings.outputPosition, settings.outputRadius);
            }
            finally
            {
                Gizmos.color = oldColor;
                Gizmos.matrix = oldMatrix;
            }
        }

        private void OnSceneGUI()
        {
            var settings = (CameraControlSettings)target;
            int index = moduleList == null ? selectedModule : moduleList.index;
            if (EditorApplication.isPlayingOrWillChangePlaymode || settings.Modules == null || index < 0 || index >= settings.Modules.Count)
            {
                RestoreTools();
                return;
            }

            CameraControlModule module = settings.Modules[index];
            Matrix4x4 pose = CameraControlGenerator.AttachmentMatrix(settings, module);
            Vector3 position = pose.MultiplyPoint3x4(module.BasePosition);
            Quaternion rotation = pose.rotation * Quaternion.Euler(module.Rotation);
            Color color = module.View == CameraControlView.FirstPerson ? new Color(1, 0.65f, 0.2f) : new Color(0.2f, 0.8f, 1);
            bool bShowPositionHandle = Tools.current == Tool.Move || Tools.current == Tool.Transform;
            bool bShowRotationHandle = Tools.current == Tool.Rotate || Tools.current == Tool.Transform;
            if (Selection.activeGameObject == settings.gameObject && (bShowPositionHandle || bShowRotationHandle))
            {
                if (!bHidTools)
                {
                    bToolsWereHidden = Tools.hidden;
                    bHidTools = true;
                }

                Tools.hidden = true;
                using (new Handles.DrawingScope(color, Matrix4x4.identity))
                {
                    EditorGUI.BeginChangeCheck();
                    Quaternion axes = Tools.pivotRotation == PivotRotation.Local ? rotation : Quaternion.identity;
                    if (bShowPositionHandle)
                    {
                        position = Handles.PositionHandle(position, axes);
                    }

                    if (bShowRotationHandle)
                    {
                        if (GUIUtility.hotControl == 0)
                        {
                            rotationDragStart = rotation;
                        }

                        EditorGUI.BeginChangeCheck();
                        Quaternion updatedRotation = Handles.RotationHandle(axes, position);
                        if (EditorGUI.EndChangeCheck())
                        {
                            rotation = Tools.pivotRotation == PivotRotation.Local ? updatedRotation : updatedRotation * rotationDragStart;
                        }
                    }

                    if (EditorGUI.EndChangeCheck())
                    {
                        SetCameraPose(index, position, rotation);
                    }
                }
            }
            else
            {
                RestoreTools();
            }

            using (new Handles.DrawingScope(color, Matrix4x4.TRS(position, rotation, Vector3.one)))
            {
                Handles.Label(Vector3.zero, module.Name);
                float height = Mathf.Tan(module.Fov.Default * Mathf.Deg2Rad * 0.5f) * 0.3f;
                float width = height * settings.resolution.x / Mathf.Max(1f, settings.resolution.y);
                var corners = new[]
                {
                    new Vector3(-width, -height, .3f),
                    new Vector3(width, -height, .3f),
                    new Vector3(width, height, .3f),
                    new Vector3(-width, height, .3f)
                };
                for (int corner = 0; corner < 4; corner++)
                {
                    Handles.DrawLine(Vector3.zero, corners[corner]);
                    Handles.DrawLine(corners[corner], corners[(corner + 1) % 4]);
                }
            }
        }

        internal void SetCameraPose(int index, Vector3 position, Quaternion rotation)
        {
            var settings = (CameraControlSettings)target;
            Matrix4x4 attachment = CameraControlGenerator.AttachmentMatrix(settings, settings.Modules[index]);
            serializedObject.Update();
            SerializedProperty module = serializedObject.FindProperty("Modules").GetArrayElementAtIndex(index);
            module.FindPropertyRelative("BasePosition").vector3Value = attachment.inverse.MultiplyPoint3x4(position);
            module.FindPropertyRelative("Rotation").vector3Value = (Quaternion.Inverse(attachment.rotation) * rotation).eulerAngles;
            Undo.SetCurrentGroupName("Adjust camera placement");
            if (serializedObject.ApplyModifiedProperties())
            {
                bHasPendingChanges = true;
                feedback = null;
                nextPreviewFrame = 0;
                Repaint();
                SceneView.RepaintAll();
            }
        }
    }
}
