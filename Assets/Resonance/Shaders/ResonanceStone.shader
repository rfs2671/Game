// Resonance/Stone: realistic stone and concrete for an optical see-through display.
//
// * Object-space triplanar mapping, so procedural and scanned meshes need no UVs and the texture stays glued to
//   objects that move (thrown rocks, columns rising, fold transitions). Texel size is in metres (object scale aware).
// * Packed maps: _MainTex RGB albedo + A ambient occlusion, _DataTex RG normal XY + B roughness (linear).
// * Whiteout-blended triplanar normal mapping, macro variation to hide tiling, wrapped diffuse, roughness-driven
//   specular, the four strongest point lights evaluated per pixel in the base pass (Android quality allows one
//   pixel light), a forward-add pass for any extra pixel light, rim light for the supernatural edge glow, and an
//   optional pulse for "you can lift this" highlights.
// * Black is transparent on the glasses, so _Lift keeps a little of the albedo and fog fades toward black,
//   which dissolves distant geometry into the real room.
// * Single Pass Instanced stereo (XREAL) and GPU instancing ready.
Shader "Resonance/Stone"
{
    Properties
    {
        _Color ("Tint", Color) = (0.5, 0.5, 0.5, 1)
        _MainTex ("Albedo (RGB) AO (A)", 2D) = "white" {}
        _DataTex ("Normal XY (RG) Roughness (B)", 2D) = "bump" {}
        _Tiling ("Metres per tile", Float) = 1.6
        _Saturation ("Saturation", Range(0, 1.5)) = 0.6
        _Contrast ("Contrast", Range(0.5, 2)) = 1.15
        _NormalStrength ("Normal strength", Range(0, 2)) = 1.1
        _Macro ("Macro variation", Range(0, 1)) = 0.35
        _Specular ("Specular", Range(0, 1)) = 0.35
        _Wrap ("Diffuse wrap", Range(0, 1)) = 0.35
        _Lift ("Minimum brightness", Range(0, 0.5)) = 0.05
        _EmissionColor ("Emission", Color) = (0, 0, 0, 0)
        _RimColor ("Rim colour", Color) = (0, 0, 0, 0)
        _RimPower ("Rim power", Range(0.5, 8)) = 3
        _Pulse ("Rim pulse", Range(0, 1)) = 0
        _VeinColor ("Vein glow (cracks in _DataTex A)", Color) = (0, 0, 0, 0)
        _VeinPatch ("Vein patchiness", Range(0, 1)) = 0.55
        _VeinNoise ("Vein fault zones (world noise)", Range(0, 1)) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"
    #include "Lighting.cginc"
    #include "AutoLight.cginc"

    sampler2D _MainTex, _DataTex;
    half4 _Color, _EmissionColor, _RimColor, _VeinColor;
    float _Tiling;
    half _Saturation, _Contrast, _NormalStrength, _Macro, _Specular, _Wrap, _Lift, _RimPower, _Pulse, _VeinPatch, _VeinNoise;

    struct appdata
    {
        float4 vertex : POSITION;
        float3 normal : NORMAL;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct Surf { half3 albedo; half3 normal; half rough; half ao; half vein; };

    // Object-space position in metres (so non-uniformly scaled columns keep square texels).
    float3 ObjectScale()
    {
        return float3(length(unity_ObjectToWorld._m00_m10_m20), length(unity_ObjectToWorld._m01_m11_m21), length(unity_ObjectToWorld._m02_m12_m22));
    }

    half3 UnpackXY(half4 d)
    {
        half3 n;
        n.xy = (d.rg * 2 - 1) * _NormalStrength;
        n.z = sqrt(saturate(1 - dot(n.xy, n.xy)));
        return n;
    }

    // p: object-space position in metres, n: object-space geometric normal. Returns albedo/ao/rough and an
    // object-space shading normal (whiteout blend, Ben Golus' formulation with axis-sign correction).
    Surf SampleSurface(float3 p, half3 n)
    {
        half3 w = pow(abs(n), 6);
        w /= max(1e-4, w.x + w.y + w.z);
        float s = 1.0 / max(0.05, _Tiling);
        float2 uvX = p.zy * s, uvY = p.xz * s, uvZ = p.xy * s;
        half3 axisSign = n < 0 ? -1 : 1;
        uvX.x *= axisSign.x; uvY.x *= axisSign.y; uvZ.x *= -axisSign.z;

        half4 cX = 0, cY = 0, cZ = 0, dX = half4(0.5, 0.5, 0.7, 0), dY = dX, dZ = dX;
        if (w.x > 0.01) { cX = tex2D(_MainTex, uvX); dX = tex2D(_DataTex, uvX); }
        if (w.y > 0.01) { cY = tex2D(_MainTex, uvY); dY = tex2D(_DataTex, uvY); }
        if (w.z > 0.01) { cZ = tex2D(_MainTex, uvZ); dZ = tex2D(_DataTex, uvZ); }

        half4 c = cX * w.x + cY * w.y + cZ * w.z;
        half rough = dX.b * w.x + dY.b * w.y + dZ.b * w.z;

        half3 tX = UnpackXY(dX), tY = UnpackXY(dY), tZ = UnpackXY(dZ);
        tX.x *= axisSign.x; tY.x *= axisSign.y; tZ.x *= -axisSign.z;
        tX = half3(tX.xy + n.zy, abs(tX.z) * n.x);
        tY = half3(tY.xy + n.xz, abs(tY.z) * n.y);
        tZ = half3(tZ.xy + n.xy, abs(tZ.z) * n.z);
        half3 sn = normalize(tX.zyx * w.x + tY.xzy * w.y + tZ.xyz * w.z);

        // Large-scale variation from a very low-res read of the albedo, on the dominant plane only.
        float2 uvM = (w.x > w.y && w.x > w.z) ? uvX : (w.y > w.z ? uvY : uvZ);
        half macro = dot(tex2Dbias(_MainTex, float4(uvM * 0.11 + 0.37, 0, 3)).rgb, half3(0.33, 0.33, 0.34));

        half lum = dot(c.rgb, half3(0.2126, 0.7152, 0.0722));
        half3 alb = lerp(lum.xxx, c.rgb, _Saturation);
        alb = saturate((alb - 0.5) * _Contrast + 0.5);
        alb *= lerp(1, macro * 2, _Macro);

        Surf o;
        o.albedo = alb * _Color.rgb * 2;
        o.normal = sn;
        o.rough = rough;
        o.ao = lerp(1, c.a, 0.85);
        // Veins: the scan's own cracks, gathered into patches by the macro variation so they read as fault zones.
        half crack = dX.a * w.x + dY.a * w.y + dZ.a * w.z;
        o.vein = crack * lerp(1, smoothstep(0.42, 0.62, macro), _VeinPatch);
        return o;
    }

    // Slow energy flow through the veins, travelling up the object.
    half VeinFlow(float3 p)
    {
        return 0.72 + 0.28 * sin(_Time.y * 1.6 + p.y * 2.3 + p.x * 0.7);
    }

    float Hash3(float3 p)
    {
        p = frac(p * 0.3183099 + 0.1);
        p *= 17.0;
        return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
    }

    // Smooth value noise in [0, 1].
    float Noise3(float3 x)
    {
        float3 i = floor(x), f = frac(x);
        f = f * f * (3 - 2 * f);
        return lerp(lerp(lerp(Hash3(i), Hash3(i + float3(1, 0, 0)), f.x),
                         lerp(Hash3(i + float3(0, 1, 0)), Hash3(i + float3(1, 1, 0)), f.x), f.y),
                    lerp(lerp(Hash3(i + float3(0, 0, 1)), Hash3(i + float3(1, 0, 1)), f.x),
                         lerp(Hash3(i + float3(0, 1, 1)), Hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
    }

    // Fault zones for large static surfaces: only some stretches of the cracks carry light, thinner and at varied
    // strength, laid out in world space so neighbouring columns and the two halves of a wall never repeat.
    half VeinZones(half vein, float3 worldPos)
    {
        if (_VeinNoise <= 0.001) return vein;
        float3 q = worldPos * 0.55 + float3(13.1, 7.7, 3.3);
        float zone = Noise3(q) * 0.65 + Noise3(q * 2.3 + 5.1) * 0.35;
        half patch = smoothstep(0.45, 0.57, zone);
        half thin = smoothstep(0.08, 0.5, vein);
        half strength = 0.75 + 1.0 * saturate((zone - 0.5) * 4.0);
        return lerp(vein, thin * patch * strength, _VeinNoise);
    }

    half3 Light1(half3 albedo, half rough, half3 N, half3 V, half3 L, half3 lightCol)
    {
        half ndl = dot(N, L);
        half diff = saturate((ndl + _Wrap) / ((1 + _Wrap) * (1 + _Wrap)));
        half3 H = normalize(L + V);
        half gloss = 1 - rough;
        half specPow = exp2(gloss * 9 + 1);
        half spec = pow(saturate(dot(N, H)), specPow) * _Specular * gloss * saturate(ndl * 4);
        return lightCol * (albedo * diff + spec);
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 200

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 objPos : TEXCOORD0;
                half3 objNormal : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
                half3 ambient : TEXCOORD3;
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.objPos = v.vertex.xyz * ObjectScale();
                o.objNormal = normalize(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.ambient = ShadeSH9(half4(UnityObjectToWorldNormal(v.normal), 1));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                Surf s = SampleSurface(i.objPos, normalize(i.objNormal));
                half3 N = normalize(UnityObjectToWorldNormal(s.normal));
                half3 V = normalize(UnityWorldSpaceViewDir(i.worldPos));

                half3 col = s.albedo * i.ambient * s.ao;
                // (offset keeps normalize() finite when the scene has no directional light)
                col += Light1(s.albedo, s.rough, N, V, normalize(_WorldSpaceLightPos0.xyz + half3(0, 1e-4, 0)), _LightColor0.rgb);
            #ifdef VERTEXLIGHT_ON
                // The four strongest point lights, per pixel.
                float4 lx = unity_4LightPosX0 - i.worldPos.x;
                float4 ly = unity_4LightPosY0 - i.worldPos.y;
                float4 lz = unity_4LightPosZ0 - i.worldPos.z;
                float4 d2 = max(lx * lx + ly * ly + lz * lz, 1e-4);
                float4 atten = 1.0 / (1.0 + d2 * unity_4LightAtten0);
                float4 inv = rsqrt(d2);
                [unroll] for (int k = 0; k < 4; k++)
                {
                    half3 L = half3(lx[k], ly[k], lz[k]) * inv[k];
                    col += Light1(s.albedo, s.rough, N, V, L, unity_LightColor[k].rgb * atten[k]) * s.ao;
                }
            #endif
                half rim = pow(1 - saturate(dot(N, V)), _RimPower);
                half pulse = 1 + _Pulse * (sin(_Time.y * 6.0) * 0.45 - 0.2);
                col += _RimColor.rgb * rim * pulse + _EmissionColor.rgb;
                col = max(col, s.albedo * _Lift);
                col += _VeinColor.rgb * (VeinZones(s.vein, i.worldPos) * VeinFlow(i.objPos) * pulse);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return half4(col, 1);
            }
            ENDCG
        }

        Pass
        {
            Tags { "LightMode" = "ForwardAdd" }
            Blend One One
            ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdadd
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 objPos : TEXCOORD0;
                half3 objNormal : TEXCOORD1;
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
                o.objPos = v.vertex.xyz * ObjectScale();
                o.objNormal = normalize(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                Surf s = SampleSurface(i.objPos, normalize(i.objNormal));
                half3 N = normalize(UnityObjectToWorldNormal(s.normal));
                half3 V = normalize(UnityWorldSpaceViewDir(i.worldPos));
                half3 L = normalize(UnityWorldSpaceLightDir(i.worldPos));
                UNITY_LIGHT_ATTENUATION(atten, i, i.worldPos);
                half3 col = Light1(s.albedo, s.rough, N, V, L, _LightColor0.rgb * atten) * s.ao;
                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, half4(0, 0, 0, 0));
                return half4(col, 1);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
