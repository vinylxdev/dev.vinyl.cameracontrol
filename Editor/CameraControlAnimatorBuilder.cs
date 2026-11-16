// Vinyl - vinyl.dev

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;

namespace Vinyl.CameraControl.Editor
{
    internal sealed class CameraControlAnimatorBuilder
    {
        private readonly CameraControlSettings settings;
        private readonly CameraControlAssets assets;
        private readonly List<CameraControlRigBuilder.ModuleRig> rigs;

        private CameraControlAnimatorBuilder(
            CameraControlSettings settings,
            CameraControlAssets assets,
            List<CameraControlRigBuilder.ModuleRig> rigs)
        {
            this.settings = settings;
            this.assets = assets;
            this.rigs = rigs;
        }

        public static void Build(
            CameraControlSettings settings,
            CameraControlAssets assets,
            List<CameraControlRigBuilder.ModuleRig> rigs)
        {
            new CameraControlAnimatorBuilder(settings, assets, rigs).Build();
        }

        private void Build()
        {
            assets.ResetController();
            foreach (VRCExpressionParameters.Parameter parameter in assets.Parameters.parameters)
            {
                AnimatorControllerParameterType type = parameter.valueType == VRCExpressionParameters.ValueType.Int
                    ? AnimatorControllerParameterType.Int
                    : parameter.valueType == VRCExpressionParameters.ValueType.Bool
                        ? AnimatorControllerParameterType.Bool
                        : AnimatorControllerParameterType.Float;
                assets.Controller.AddParameter(new AnimatorControllerParameter
                {
                    name = parameter.name,
                    type = type,
                    defaultInt = (int)parameter.defaultValue,
                    defaultBool = parameter.defaultValue != 0,
                    defaultFloat = parameter.defaultValue
                });
            }

            assets.Controller.AddParameter("IsLocal", AnimatorControllerParameterType.Bool);
            BuildModes();
            BuildLens();
            if (rigs.Exists(rig => rig.Module.bEnableDepthOfField))
            {
                BuildLensRange("Focus", "_FocusDistance", module => module.FocusDistance);
                BuildLensRange("Aperture", "_Aperture", module => module.Aperture);
                BuildAutoFocus();
            }

            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    BuildOffset(rig, axis);
                    BuildRotationOffset(rig, axis);
                }

                if (rig.Module.bExposeLag)
                {
                    string property = "SmoothingFactor";
                    FloatLayer(rig, "Lag", rig.Module.Lag, (clip, value) => Curve<VRCParentConstraint>(clip, rig.Follow, property, value));
                }

                if (rig.Module.bEnableWallProbe)
                {
                    BuildClearance(rig);
                }
            }

            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                if (rig.Module.bEnableZoom)
                {
                    BuildZoom(rig.Module);
                }
            }
        }

        private void BuildModes()
        {
            AnimatorStateMachine machine = Layer("Camera selection");
            AnimatorState off = State(machine, "Off", Activation(null, false));
            machine.defaultState = off;
            ExitInvalidModes(machine, off);
            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                foreach (bool bMatch in new[] { false, true })
                {
                    AnimatorState state = State(machine,
                        rig.Module.Name + (bMatch ? " matched lens" : " manual lens"), Activation(rig, bMatch));
                    AnimatorStateTransition transition = Select(machine, state, rig.Module.ModeValue);
                    transition.AddCondition(bMatch ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0,
                        CameraControlPackage.Parameter(rig.Module, "MatchVRCCameraFOV"));
                }
            }
        }

        private AnimationClip Activation(CameraControlRigBuilder.ModuleRig active, bool bMatch)
        {
            AnimationClip clip = Clip(active == null ? "Off" : "Select " + active.Module.ModeValue + " " + bMatch);
            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                float value = rig == active ? 1 : 0;
                Curve<GameObject>(clip, rig.Root, "m_IsActive", value);
                Curve<Camera>(clip, rig.Camera.transform, "m_Enabled", value);
                if (rig.DepthCamera)
                {
                    Curve<Camera>(clip, rig.DepthCamera.transform, "m_Enabled", value);
                }
            }

            Curve<MeshRenderer>(clip, settings.outputSphere.transform, "m_Enabled", active == null ? 0 : 1);
            Curve<MeshRenderer>(clip, settings.outputSphere.transform, "material._MatchVRCCameraFov", bMatch ? 1 : 0);
            Curve<MeshRenderer>(clip, settings.outputSphere.transform, "material._DepthOfField",
                active != null && active.Module.bEnableDepthOfField ? 1 : 0);
            return clip;
        }

        private void BuildLens()
        {
            AnimatorStateMachine machine = Layer("Camera field of view");
            AnimatorState off = State(machine, "Off", Clip("Inactive lens"));
            machine.defaultState = off;
            ExitInvalidModes(machine, off);
            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                AnimationClip min = Clip("FOV minimum " + rig.Module.ModeValue);
                AnimationClip max = Clip("FOV maximum " + rig.Module.ModeValue);
                Curve<MeshRenderer>(min, settings.outputSphere.transform, "material._FieldOfView", rig.Module.Fov.Min);
                Curve<MeshRenderer>(max, settings.outputSphere.transform, "material._FieldOfView", rig.Module.Fov.Max);
                BlendTree tree = LinearTree(CameraControlPackage.Parameter(rig.Module, "FOV"), min, max);
                Select(machine, State(machine, rig.Module.Name, tree), rig.Module.ModeValue);
            }
        }

        private void BuildLensRange(string suffix, string property, Func<CameraControlModule, CameraControlRange> getRange)
        {
            AnimatorStateMachine machine = Layer("Camera " + suffix);
            AnimatorState off = State(machine, "Off", Clip("Inactive " + suffix));
            ExitInvalidModes(machine, off);
            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                if (!rig.Module.bEnableDepthOfField)
                {
                    Select(machine, off, rig.Module.ModeValue);
                    continue;
                }

                CameraControlRange range = getRange(rig.Module);
                string parameter = CameraControlPackage.Parameter(rig.Module, suffix);
                AnimationClip min = Clip(parameter + " minimum");
                AnimationClip max = Clip(parameter + " maximum");
                Curve<MeshRenderer>(min, settings.outputSphere.transform, "material." + property, range.Min);
                Curve<MeshRenderer>(max, settings.outputSphere.transform, "material." + property, range.Max);
                Select(machine, State(machine, rig.Module.Name, LinearTree(parameter, min, max)), rig.Module.ModeValue);
            }
        }

        private void BuildAutoFocus()
        {
            AnimatorStateMachine machine = Layer("Camera autofocus");
            AnimationClip inactive = Clip("Inactive autofocus");
            Curve<MeshRenderer>(inactive, settings.outputSphere.transform, "material._AutoFocus", 0);
            AnimatorState off = State(machine, "Off", inactive);
            ExitInvalidModes(machine, off);
            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                if (!rig.Module.bEnableDepthOfField)
                {
                    Select(machine, off, rig.Module.ModeValue);
                    continue;
                }

                foreach (bool bAuto in new[] { false, true })
                {
                    AnimationClip clip = Clip("Autofocus " + rig.Module.ModeValue + " " + bAuto);
                    Curve<MeshRenderer>(clip, settings.outputSphere.transform, "material._AutoFocus", bAuto ? 1 : 0);
                    AnimatorState state = State(machine, rig.Module.Name + (bAuto ? " autofocus" : " manual focus"), clip);
                    Select(machine, state, rig.Module.ModeValue).AddCondition(bAuto ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot,
                        0, CameraControlPackage.Parameter(rig.Module, "AutoFocus"));
                }
            }
        }

        private void BuildOffset(CameraControlRigBuilder.ModuleRig rig, int axis)
        {
            Vector2 range = axis == 0 ? rig.Module.OffsetX : axis == 1 ? rig.Module.OffsetY : rig.Module.OffsetZ;
            float start = rig.Module.BasePosition[axis] + range.x;
            float end = rig.Module.BasePosition[axis] + range.y;
            float delta = end - start;
            string component = "xyz"[axis].ToString();
            string parameter = CameraControlPackage.Parameter(rig.Module, "XYZ"[axis].ToString());
            AnimationClip clip = Clip("Offset " + parameter);
            AnimationUtility.SetEditorCurve(clip, Binding<Transform>(rig.PositionAxes[axis], "m_LocalPosition." + component),
                new AnimationCurve(new Keyframe(0, start, delta, delta), new Keyframe(1, end, delta, delta)));
            if (rig.MetricAxes[axis])
            {
                AnimationUtility.SetEditorCurve(clip, Binding<Transform>(rig.MetricAxes[axis], "m_LocalScale." + component),
                    new AnimationCurve(new Keyframe(0, start * start, 2 * start * delta, 2 * start * delta),
                        new Keyframe(1, end * end, 2 * end * delta, 2 * end * delta)));
            }

            AnimatorState state = State(Layer("Camera " + rig.Module.ModeValue + " offset " + component), "Offset", clip);
            state.timeParameter = parameter;
            state.timeParameterActive = true;
        }

        private void BuildRotationOffset(CameraControlRigBuilder.ModuleRig rig, int axis)
        {
            string component = "xyz"[axis].ToString();
            string parameter = CameraControlPackage.Parameter(rig.Module, "Rotation" + "XYZ"[axis]);
            AnimationClip clip = Clip("Rotation " + parameter);
            for (int channel = 0; channel < 3; channel++)
            {
                AnimationCurve curve = channel == axis
                    ? AnimationCurve.Linear(0, -180, 1, 180)
                    : AnimationCurve.Constant(0, 1, 0);
                AnimationUtility.SetEditorCurve(clip,
                    Binding<Transform>(rig.RotationAxes[axis], "localEulerAnglesRaw." + "xyz"[channel]), curve);
            }

            AnimatorState state = State(Layer("Camera " + rig.Module.ModeValue + " rotation " + component), "Rotation", clip);
            state.timeParameter = parameter;
            state.timeParameterActive = true;
        }

        private void BuildZoom(CameraControlModule module)
        {
            foreach (CameraControlExpression expression in module.ZoomExpressions)
            {
                EnsureParameter(expression.Parameter, expression.ParameterType);
            }

            AnimationClip reference = Clip("Zoom reference " + module.ModeValue);
            Curve<MeshRenderer>(reference, settings.outputSphere.transform, "material._ZoomOffset", 0);
            AnimationClip inactive = Clip("Zoom off " + module.ModeValue);
            Curve<MeshRenderer>(inactive, settings.outputSphere.transform, "material._ZoomOffset", 0);
            AnimationUtility.SetAdditiveReferencePose(inactive, reference, 0);
            AnimationClip zoom = Clip("Zoom on " + module.ModeValue);
            Curve<MeshRenderer>(zoom, settings.outputSphere.transform, "material._ZoomOffset", -module.ZoomAmount);
            AnimationUtility.SetAdditiveReferencePose(zoom, reference, 0);

            AnimatorStateMachine machine = Layer("Camera " + module.ModeValue + " zoom", AnimatorLayerBlendingMode.Additive);
            AnimatorState off = State(machine, "Off", inactive);
            AnimatorState on = State(machine, "Zoom", zoom);
            AnimatorState enter = on;
            if (module.ZoomHoldTime > 0)
            {
                AnimationClip hold = Clip("Zoom hold " + module.ModeValue);
                AnimationUtility.SetEditorCurve(hold, Binding<MeshRenderer>(settings.outputSphere.transform, "material._ZoomOffset"),
                    AnimationCurve.Constant(0, module.ZoomHoldTime, 0));
                AnimationUtility.SetAdditiveReferencePose(hold, reference, 0);
                enter = State(machine, "Hold", hold);
                foreach (AnimatorCondition[] conditions in ZoomConditions(module, false))
                {
                    Transition(enter, off, module.ZoomSmoothing).conditions = conditions;
                }

                foreach (AnimatorCondition[] conditions in ZoomConditions(module, true))
                {
                    AnimatorStateTransition ready = Transition(enter, on, module.ZoomSmoothing);
                    ready.hasExitTime = true;
                    ready.exitTime = 1;
                    ready.conditions = conditions;
                }
            }

            foreach (AnimatorCondition[] conditions in ZoomConditions(module, true))
            {
                AnimatorStateTransition transition = Transition(off, enter, module.ZoomSmoothing);
                transition.AddCondition(AnimatorConditionMode.If, 0, "IsLocal");
                transition.AddCondition(AnimatorConditionMode.Equals, module.ModeValue, CameraControlPackage.ModeParameter);
                transition.conditions = Combine(transition.conditions, conditions);
            }

            Any(machine, off).AddCondition(AnimatorConditionMode.IfNot, 0, "IsLocal");
            Any(machine, off).AddCondition(AnimatorConditionMode.NotEqual, module.ModeValue, CameraControlPackage.ModeParameter);
            foreach (AnimatorCondition[] conditions in ZoomConditions(module, false))
            {
                Transition(on, off, module.ZoomSmoothing).conditions = conditions;
            }
        }

        private void EnsureParameter(string name, AnimatorControllerParameterType type)
        {
            foreach (AnimatorControllerParameter parameter in assets.Controller.parameters)
            {
                if (parameter.name == name)
                {
                    if (parameter.type != type)
                    {
                        throw new InvalidOperationException("Zoom parameter '" + name + "' is already used with type " + parameter.type + ".");
                    }

                    return;
                }
            }

            assets.Controller.AddParameter(name, type);
        }

        internal static List<AnimatorCondition[]> ZoomConditions(CameraControlModule module, bool bIsActive)
        {
            List<AnimatorCondition[]> result = bIsActive ? new List<AnimatorCondition[]>() : Rule();
            if (module.ZoomExpressions == null || module.ZoomExpressions.Count == 0)
            {
                return result;
            }

            var groups = new List<List<CameraControlExpression>>();
            var group = new List<CameraControlExpression>();
            groups.Add(group);
            foreach (CameraControlExpression expression in module.ZoomExpressions)
            {
                if (group.Count > 0 && expression.Join == CameraControlExpressionJoin.Or)
                {
                    group = new List<CameraControlExpression>();
                    groups.Add(group);
                }

                group.Add(expression);
            }

            foreach (List<CameraControlExpression> expressions in groups)
            {
                List<AnimatorCondition[]> groupRules = bIsActive ? Rule() : new List<AnimatorCondition[]>();
                foreach (CameraControlExpression expression in expressions)
                {
                    List<AnimatorCondition[]> rules = ZoomParameterConditions(expression, bIsActive);
                    if (bIsActive)
                    {
                        groupRules = AndRules(groupRules, rules);
                    }
                    else
                    {
                        groupRules.AddRange(rules);
                    }
                }

                if (bIsActive)
                {
                    result.AddRange(groupRules);
                }
                else
                {
                    result = AndRules(result, groupRules);
                }
            }

            return result;
        }

        private static List<AnimatorCondition[]> AndRules(List<AnimatorCondition[]> first, List<AnimatorCondition[]> second)
        {
            var result = new List<AnimatorCondition[]>();
            foreach (AnimatorCondition[] left in first)
            {
                foreach (AnimatorCondition[] right in second)
                {
                    result.Add(Combine(left, right));
                }
            }

            return result;
        }

        private static List<AnimatorCondition[]> ZoomParameterConditions(CameraControlExpression expression, bool bIsActive)
        {
            string name = expression.Parameter;
            if (expression.ParameterType == AnimatorControllerParameterType.Bool)
            {
                return Rule(Condition(name, bIsActive == expression.BoolValue ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot));
            }

            CameraControlComparison comparison = expression.Comparison;
            if (!bIsActive)
            {
                switch (comparison)
                {
                    case CameraControlComparison.Greater:
                        comparison = CameraControlComparison.LessOrEqual;
                        break;
                    case CameraControlComparison.GreaterOrEqual:
                        comparison = CameraControlComparison.Less;
                        break;
                    case CameraControlComparison.Less:
                        comparison = CameraControlComparison.GreaterOrEqual;
                        break;
                    case CameraControlComparison.LessOrEqual:
                        comparison = CameraControlComparison.Greater;
                        break;
                    case CameraControlComparison.Equal:
                        comparison = CameraControlComparison.NotEqual;
                        break;
                    case CameraControlComparison.NotEqual:
                        comparison = CameraControlComparison.Equal;
                        break;
                }
            }

            float threshold = expression.Threshold;
            bool bInteger = expression.ParameterType == AnimatorControllerParameterType.Int;
            float below = bInteger ? threshold - 1 : AdjacentFloat(threshold, false);
            float above = bInteger ? threshold + 1 : AdjacentFloat(threshold, true);
            switch (comparison)
            {
                case CameraControlComparison.Greater:
                    return Rule(Condition(name, AnimatorConditionMode.Greater, threshold));
                case CameraControlComparison.GreaterOrEqual:
                    return Rule(Condition(name, AnimatorConditionMode.Greater, below));
                case CameraControlComparison.Less:
                    return Rule(Condition(name, AnimatorConditionMode.Less, threshold));
                case CameraControlComparison.LessOrEqual:
                    return Rule(Condition(name, AnimatorConditionMode.Less, above));
                case CameraControlComparison.Equal:
                    return bInteger ? Rule(Condition(name, AnimatorConditionMode.Equals, threshold)) : Rule(
                        Condition(name, AnimatorConditionMode.Greater, below), Condition(name, AnimatorConditionMode.Less, above));
                case CameraControlComparison.NotEqual:
                    return bInteger ? Rule(Condition(name, AnimatorConditionMode.NotEqual, threshold)) : new List<AnimatorCondition[]>
                    {
                        new[] { Condition(name, AnimatorConditionMode.Less, threshold) },
                        new[] { Condition(name, AnimatorConditionMode.Greater, threshold) }
                    };
                default:
                    throw new InvalidOperationException("Choose a valid zoom parameter comparison.");
            }
        }

        private static List<AnimatorCondition[]> Rule(params AnimatorCondition[] conditions)
        {
            return new List<AnimatorCondition[]> { conditions };
        }

        private static AnimatorCondition Condition(string parameter, AnimatorConditionMode mode, float threshold = 0)
        {
            return new AnimatorCondition { parameter = parameter, mode = mode, threshold = threshold };
        }

        private static AnimatorCondition[] Combine(AnimatorCondition[] first, AnimatorCondition[] second)
        {
            var result = new AnimatorCondition[first.Length + second.Length];
            Array.Copy(first, result, first.Length);
            Array.Copy(second, 0, result, first.Length, second.Length);
            return result;
        }

        private static float AdjacentFloat(float value, bool bGreater)
        {
            if (value == 0)
            {
                return bGreater ? float.Epsilon : -float.Epsilon;
            }

            int bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
            bits += (value > 0) == bGreater ? 1 : -1;
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        private static AnimatorStateTransition Transition(AnimatorState from, AnimatorState to, float duration)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
            transition.interruptionSource = TransitionInterruptionSource.Destination;
            transition.orderedInterruption = false;
            return transition;
        }

        private void BuildClearance(CameraControlRigBuilder.ModuleRig rig)
        {
            CameraControlModule module = rig.Module;
            string prefix = CameraControlPackage.Parameter(module, "Near");
            assets.Controller.AddParameter(prefix + "_Hit", AnimatorControllerParameterType.Bool);
            assets.Controller.AddParameter(prefix + "_Ratio", AnimatorControllerParameterType.Float);
            assets.Controller.AddParameter(prefix + "_Distance", AnimatorControllerParameterType.Float);
            FloatLayer(rig, "Clearance", module.WallClearance, (clip, value) =>
            {
                Curve<Transform>(clip, rig.Sum, "m_LocalScale.z", value);
                Curve<Transform>(clip, rig.Clearance, "m_LocalPosition.z", -value);
                Curve<VRCRaycast>(clip, rig.NearProbe.transform, "distance", value);
            });

            AnimatorStateMachine machine = Layer("Camera " + module.ModeValue + " close walls");
            foreach (bool bIsClose in new[] { false, true })
            {
                AnimationClip clip = Clip("Close wall " + module.ModeValue + " " + bIsClose);
                Curve<VRCPositionConstraint>(clip, rig.Camera.transform, "Sources.source0.Weight", bIsClose ? 0 : 1);
                Curve<VRCPositionConstraint>(clip, rig.Camera.transform, "Sources.source1.Weight", bIsClose ? 1 : 0);
                AnimatorState state = State(machine, bIsClose ? "At origin" : "Behind wall", clip);
                Any(machine, state).AddCondition(bIsClose ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, prefix + "_Hit");
            }
        }

        private void FloatLayer(
            CameraControlRigBuilder.ModuleRig rig,
            string suffix,
            CameraControlRange range,
            Action<AnimationClip, float> animate)
        {
            string parameter = CameraControlPackage.Parameter(rig.Module, suffix);
            AnimationClip min = Clip(parameter + " minimum");
            AnimationClip max = Clip(parameter + " maximum");
            animate(min, range.Min);
            animate(max, range.Max);
            State(Layer("Camera " + rig.Module.ModeValue + " " + suffix), suffix, LinearTree(parameter, min, max));
        }

        private BlendTree LinearTree(string parameter, AnimationClip min, AnimationClip max)
        {
            return assets.Add(new BlendTree
            {
                name = parameter,
                blendType = BlendTreeType.Simple1D,
                blendParameter = parameter,
                useAutomaticThresholds = false,
                children = new[]
                {
                    new ChildMotion { motion = min, threshold = 0, timeScale = 1 },
                    new ChildMotion { motion = max, threshold = 1, timeScale = 1 }
                }
            });
        }

        private AnimatorStateMachine Layer(string name, AnimatorLayerBlendingMode blendingMode = AnimatorLayerBlendingMode.Override)
        {
            AnimatorStateMachine machine = assets.Add(new AnimatorStateMachine { name = name });
            assets.Controller.AddLayer(new AnimatorControllerLayer
            {
                name = name,
                defaultWeight = 1,
                stateMachine = machine,
                blendingMode = blendingMode
            });
            return machine;
        }

        private static AnimatorState State(AnimatorStateMachine machine, string name, Motion motion)
        {
            AnimatorState state = machine.AddState(name);
            state.motion = motion;
            state.writeDefaultValues = false;
            if (!machine.defaultState)
            {
                machine.defaultState = state;
            }

            return state;
        }

        private static AnimatorStateTransition Any(AnimatorStateMachine machine, AnimatorState state)
        {
            AnimatorStateTransition transition = machine.AddAnyStateTransition(state);
            transition.hasExitTime = false;
            transition.duration = 0;
            transition.canTransitionToSelf = false;
            return transition;
        }

        private static AnimatorStateTransition Select(AnimatorStateMachine machine, AnimatorState state, int mode)
        {
            AnimatorStateTransition transition = Any(machine, state);
            transition.AddCondition(AnimatorConditionMode.If, 0, "IsLocal");
            transition.AddCondition(AnimatorConditionMode.Equals, mode, CameraControlPackage.ModeParameter);
            return transition;
        }

        private void ExitInvalidModes(AnimatorStateMachine machine, AnimatorState off)
        {
            Any(machine, off).AddCondition(AnimatorConditionMode.IfNot, 0, "IsLocal");
            if (rigs.Count == 0)
            {
                return;
            }

            AnimatorStateTransition invalid = Any(machine, off);
            foreach (CameraControlRigBuilder.ModuleRig rig in rigs)
            {
                invalid.AddCondition(AnimatorConditionMode.NotEqual, rig.Module.ModeValue, CameraControlPackage.ModeParameter);
            }
        }

        private AnimationClip Clip(string name)
        {
            return assets.Add(new AnimationClip { name = name, frameRate = 60, wrapMode = WrapMode.ClampForever });
        }

        private EditorCurveBinding Binding<T>(Transform target, string property)
        {
            return EditorCurveBinding.FloatCurve(
                AnimationUtility.CalculateTransformPath(target, settings.transform), typeof(T), property);
        }

        private void Curve<T>(AnimationClip clip, Transform target, string property, float value)
        {
            AnimationUtility.SetEditorCurve(clip, Binding<T>(target, property), AnimationCurve.Constant(0, 1, value));
        }
    }
}
