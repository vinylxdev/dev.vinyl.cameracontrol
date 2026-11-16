// Vinyl - vinyl.dev

using System;
using UnityEngine;

namespace Vinyl.CameraControl
{
    public enum CameraControlExpressionJoin
    {
        And,
        Or
    }

    [Serializable]
    public sealed class CameraControlExpression
    {
        [Tooltip("Combine with the preceding expression. AND is evaluated before OR.")]
        public CameraControlExpressionJoin Join;
        [Tooltip("The existing avatar animator parameter's exact name.")]
        public string Parameter;
        [Tooltip("Value type of the existing animator parameter.")]
        public AnimatorControllerParameterType ParameterType = AnimatorControllerParameterType.Float;
        [Tooltip("How the parameter value is compared with the threshold.")]
        public CameraControlComparison Comparison = CameraControlComparison.GreaterOrEqual;
        [Tooltip("Value the parameter must meet to satisfy this expression.")]
        public float Threshold = 0.5f;
        [Tooltip("Boolean value required to satisfy this expression.")]
        public bool BoolValue = true;
    }
}
