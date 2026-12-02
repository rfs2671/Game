// Resonance/Shaft: additive volumetric light shaft for cone meshes (uv.y = 0 at the lamp, 1 at the far end).
// Soft edges come from the view angle (fresnel), the beam fades along its length and near the camera so the
// player can walk through it. Additive, so on the glasses it reads as real light hanging in the room.
Shader "Resonance/Shaft"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 0.9, 0.75, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0.6
        _EdgePower ("Edge softness", Range(0.5, 6)) = 2.2
        _LengthPower ("Length falloff", Range(0.3, 4)) = 1.4
        _NearFade ("Near fade distance", Float) = 0.8
        _Flicker ("Dust shimmer", Range(0, 1)) = 0.25
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            half4 _Color;
            half _Intensity, _EdgePower, _LengthPower, _NearFade, _Flicker;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 worldNormal : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
                UNITY_FOG_COORDS(3)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 V = normalize(UnityWorldSpaceViewDir(i.worldPos));
                half facing = abs(dot(normalize(i.worldNormal), V));
                half edge = pow(facing, _EdgePower);
                half along = pow(saturate(1 - i.uv.y), _LengthPower) * saturate(i.uv.y * 12);
                half nearFade = saturate(distance(_WorldSpaceCameraPos, i.worldPos) / max(0.01, _NearFade) - 0.15);
                half dust = 1 + _Flicker * (sin(i.uv.y * 23 - _Time.y * 0.7 + i.uv.x * 40) * sin(i.uv.y * 9 + _Time.y * 0.4) );
                half3 col = _Color.rgb * (_Intensity * edge * along * nearFade * dust);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, half4(0, 0, 0, 0));
                return half4(col, 1);
            }
            ENDCG
        }
    }
}
