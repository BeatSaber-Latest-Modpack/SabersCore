// URP replacement for legacy custom saber shaders that used GrabPass (Custom/Distortion, Custom/ScreenDisplacement 2018,
// Custom/SaberBlade2018, Custom/Marble). GrabPass doesn't exist in URP; this samples the camera Opaque Texture instead,
// so it only distorts opaque geometry. SabersCore maps the original material properties onto these.
Shader "SabersCore/LegacyDistortion"
{
    Properties
    {
        _MainTex ("Displacement Texture", 2D) = "gray" {}
        _Strength ("Displacement Strength (screen UV)", Float) = 0.01
        _ScrollVelocity ("Scroll Velocity", Vector) = (0, 0, 0, 0)
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _UseColorTint ("Tint By Saber Color", Float) = 0
        _AddColor ("Add Color", Color) = (0, 0, 0, 0)
        _Color ("Saber Color", Color) = (1, 1, 1, 1)
        _CustomColors ("Custom Colors", Float) = 1
        _Matcap ("Matcap", 2D) = "black" {}
        _MatcapIntensity ("Matcap Intensity", Float) = 0
        _RimScale ("Rim Scale", Float) = 0
        _RimOffset ("Rim Offset", Float) = 0
        _GlowAlpha ("Glow (alpha)", Float) = 0
        _CullMode ("Cull", Float) = 2
        _ZWrite ("ZWrite", Float) = 1
    }
    SubShader
    {
        // No LightMode tag: rendered like the legacy SRPDefaultUnlit passes that already draw in the game
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+1" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Cull [_CullMode]
            ZWrite [_ZWrite]
            Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_Matcap); SAMPLER(sampler_Matcap);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Strength;
                float4 _ScrollVelocity;
                half4 _Tint;
                half _UseColorTint;
                half4 _AddColor;
                half4 _Color;
                half _CustomColors;
                half _MatcapIntensity;
                half _RimScale;
                half _RimOffset;
                half _GlowAlpha;
                half _CullMode;
                half _ZWrite;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex) + _ScrollVelocity.xy * _Time.y;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 normalWS = normalize(input.normalWS);
                float3 viewDirWS = normalize(input.viewDirWS);
                half ndv = saturate(abs(dot(normalWS, viewDirWS)));

                // Offset the screen sample by the noise; closer surfaces distort more, like the originals
                half2 noise = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rg * 2.0h - 1.0h;
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float depthScale = 1.0 / max(input.positionCS.w, 0.5);
                half3 scene = SampleSceneColor(saturate(screenUV + noise * _Strength * depthScale));

                half3 tint = _Tint.rgb * lerp(half3(1, 1, 1), _Color.rgb, _UseColorTint);
                half3 color = scene * tint + _AddColor.rgb;

                // View-space normal matcap, tinted by the saber color (Custom/Marble)
                float3 normalVS = mul((float3x3)UNITY_MATRIX_V, normalWS);
                half3 matcap = SAMPLE_TEXTURE2D(_Matcap, sampler_Matcap, normalVS.xy * 0.5 + 0.5).rgb;
                color += matcap * _Color.rgb * _MatcapIntensity;

                // Saber-colored rim light (Custom/SaberBlade2018)
                half rim = saturate((1.0h - ndv) * _RimScale + _RimOffset);
                color += _Color.rgb * rim;

                return half4(color, saturate(_GlowAlpha * rim));
            }
            ENDHLSL
        }
    }
}