// Vinyl - vinyl.dev

using System;
using UnityEngine;

namespace Vinyl.CameraControl
{
    [Serializable]
    public sealed class CameraControlRange
    {
        [Tooltip("Starting value for this camera.")]
        public float Default;
        [Tooltip("Lowest value available on the in-game wheel.")]
        public float Min;
        [Tooltip("Highest value available on the in-game wheel.")]
        public float Max;

        public CameraControlRange(float defaultValue, float min, float max)
        {
            Default = defaultValue;
            Min = min;
            Max = max;
        }

        public float NormalizedDefault => Min == Max ? 0 : Mathf.InverseLerp(Min, Max, Default);
    }
}
