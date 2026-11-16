// Vinyl - vinyl.dev

Shader "Vinyl/CameraControl/Camera Output"
{
    Properties
    {
        _MainTex ("Camera Render Texture", 2D) = "black" {}
        [HideInInspector] _DepthTex ("Capture Depth", 2D) = "white" {}
        [Toggle] _MatchVRCCameraFov ("Match VRChat Camera FOV", Float) = 1
        _FieldOfView ("Manual Vertical FOV", Range(20, 120)) = 60
        [HideInInspector] _ZoomOffset ("Zoom FOV Offset", Float) = 0
        [HideInInspector] _CaptureFov ("Capture Vertical FOV", Float) = 120
        [HideInInspector] _SourceAspect ("Capture Aspect", Float) = 1.7777778
        [Toggle] _DepthOfField ("Depth Of Field", Float) = 0
        _FocusDistance ("Focus Distance (m)", Float) = 3
        _Aperture ("Aperture (f-number)", Float) = 5.6
        [Toggle] _AutoFocus ("Autofocus", Float) = 0
        [HideInInspector] _CaptureNear ("Capture Near", Float) = 0.01
        [HideInInspector] _CaptureFar ("Capture Far", Float) = 1000
        [HideInInspector] _Preview ("Editor Preview", Float) = 0
        [HideInInspector] _Cull ("Cull", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay+100"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "VRCFallback" = "Hidden"
        }

        Pass
        {
            Cull [_Cull]
            ZWrite Off
            ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D_float _DepthTex;
            float4 _DepthTex_TexelSize;
            float _MatchVRCCameraFov, _FieldOfView, _ZoomOffset, _CaptureFov, _SourceAspect;
            float _DepthOfField, _FocusDistance, _Aperture, _AutoFocus, _CaptureNear, _CaptureFar, _Preview;
            float _VRChatCameraMode, _VRChatMirrorMode;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screen : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base v)
            {
                v2f o;

                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.pos.z = o.pos.w * 0.5;
                o.screen = ComputeScreenPos(o.pos);

                return o;
            }

            float CaptureDepth(float2 uv)
            {
                #if UNITY_UV_STARTS_AT_TOP
                    if ((_MainTex_TexelSize.y < 0) != (_DepthTex_TexelSize.y < 0))
                    {
                        uv.y = 1 - uv.y;
                    }
                #endif

                float depth = tex2D(_DepthTex, saturate(uv)).r;

                #if defined(UNITY_REVERSED_Z)
                    depth = 1 - depth;
                #endif

                return (_CaptureNear * _CaptureFar) / max(_CaptureFar - depth * (_CaptureFar - _CaptureNear), 0.00001);
            }

            float CircleOfConfusion(float depth, float focus, float focalLength)
            {
                // Thin-lens circle radius as a fraction of a 24 mm sensor's height.
                return (focalLength * focalLength * (depth - focus)) / (2 * 0.024 * max(_Aperture, 0.7) * max(depth, _CaptureNear) * max(focus - focalLength, 0.001));
            }

            float3 LensColor(float2 uv, float2 scale, float desiredTan)
            {
                float3 color = tex2D(_MainTex, uv).rgb;

                [branch]
                if (_DepthOfField < 0.5)
                {
                    return color;
                }

                float focus = _AutoFocus > 0.5 ? CaptureDepth(float2(0.5, 0.5)) : _FocusDistance;
                float focalLength = 0.012 / max(desiredTan, 0.001);
                float radius = min(abs(CircleOfConfusion(CaptureDepth(uv), focus, focalLength)), 0.02) * abs(scale.y);
                float pixelRadius = abs(_MainTex_TexelSize.y);

                [branch]
                if (radius < pixelRadius * 0.5)
                {
                    return color;
                }

                float weightSum = 1;
                float2 direction = float2(1, 0);

                [unroll]
                for (int tap = 0; tap < 16; tap++)
                {
                    // Golden-angle disk samples; depth weighting keeps sharp surfaces from bleeding across edges.
                    float distance = sqrt((tap + 0.5) / 16.0) * radius;
                    float2 sampleUV = saturate(uv + float2(direction.x / _SourceAspect, direction.y) * distance);
                    float sampleRadius = min(abs(CircleOfConfusion(CaptureDepth(sampleUV), focus, focalLength)), 0.02) * abs(scale.y);
                    float weight = saturate((sampleRadius - distance) / max(pixelRadius, 0.000001) + 1);
                    color += tex2D(_MainTex, sampleUV).rgb * weight;
                    weightSum += weight;
                    direction = float2(-0.7373689 * direction.x - 0.6754903 * direction.y, 0.6754903 * direction.x - 0.7373689 * direction.y);
                }

                return color / weightSum;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                if (_Preview < 0.5)
                {
                    clip(_VRChatCameraMode - 0.5);
                    clip(0.5 - _VRChatMirrorMode);
                    float3 localCamera = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
                    clip(0.25 - dot(localCamera, localCamera));
                }

                float2 uv = i.screen.xy / i.screen.w;
                float captureTan = tan(radians(_CaptureFov) * 0.5);
                float desiredTan = tan(radians(clamp(_FieldOfView + _ZoomOffset, 1, 179)) * 0.5);
                float2 scale = float2(1, 1);

                if (_Preview < 0.5 && _MatchVRCCameraFov > 0.5)
                {
                    float cameraTan = rcp(abs(UNITY_MATRIX_P._m11));
                    float cameraFov = degrees(2 * atan(cameraTan));
                    desiredTan = tan(radians(clamp(cameraFov + _ZoomOffset, 1, 179)) * 0.5);
                    scale = float2(rcp(abs(UNITY_MATRIX_P._m00)) / _SourceAspect,
                                   cameraTan) * (desiredTan / cameraTan) / captureTan;
                }
                else if (_Preview < 0.5)
                {
                    float destinationAspect = abs(UNITY_MATRIX_P._m11 / UNITY_MATRIX_P._m00);
                    scale = (desiredTan / captureTan) * float2(destinationAspect / _SourceAspect, 1);
                }

                uv = (uv - 0.5) * scale + 0.5;

                if (any(uv < 0) || any(uv > 1))
                {
                    return fixed4(0, 0, 0, 1);
                }

                #if UNITY_UV_STARTS_AT_TOP
                    if (_MainTex_TexelSize.y < 0)
                    {
                        uv.y = 1 - uv.y;
                    }
                #endif

                return fixed4(LensColor(uv, scale, desiredTan), 1);
            }
            ENDCG
        }
    }
    
    Fallback Off
}
