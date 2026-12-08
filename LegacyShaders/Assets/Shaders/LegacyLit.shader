// URP replacement for legacy custom saber shaders whose drawing passes were built-in-pipeline only (ForwardBase)
// and that also had a GrabPass: BeatSaber/Uber, BeatSaber/Standard, BeatSaber/GlassRefraction, Purp1e/Fresnel,
// Mawntee Surface Rain, Particles/Standard Unlit, and as a fallback any other GrabPass shader. URP never runs
// ForwardBase passes, so those materials drew nothing and only logged GrabPass errors.
// Every feature is switched by a material value rather than a keyword, so one variant serves all of them.
// SabersCore (Models/Legacy/LegacyShaderReplacement.cs) maps the original material properties onto these.
Shader "SabersCore/LegacyLit"
{
    Properties
    {
        // Surface
        _MainTex ("Albedo", 2D) = "white" {}
        _AlbedoColor ("Albedo Color", Color) = (1, 1, 1, 1)
        _UseVertexColor ("Multiply By Vertex Color", Float) = 0

        // Saber color: SabersCore sets _Color when _CustomColors (or _Glow) is above 0
        _Color ("Saber Color", Color) = (1, 1, 1, 1)
        _CustomColors ("Custom Colors", Float) = 0
        _CustomColorsAlbedo ("Tint Albedo By Saber Color", Float) = 0
        _CustomColorsEmissive ("Tint Emission By Saber Color", Float) = 0

        // Fake directional light, as the legacy shaders had (world space); _Lit 0 is unlit
        _Lit ("Lit", Float) = 1
        _LightDir ("Light Direction", Vector) = (0, 1, 1, 0)
        _LightColor ("Light Color", Color) = (1, 1, 1, 1)
        _AmbientLight ("Ambient Light", Color) = (0.25, 0.25, 0.25, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        _UseMetallicGlossMap ("Use Metallic Map", Float) = 0
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 0

        // Emission and bloom (the game's bloom reads the alpha channel)
        _EmissionMap ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        _Glow ("Glow (alpha)", Float) = 0
        _GlowFromEmission ("Glow Only Where Emissive", Float) = 0

        // Fresnel rim: color * saturate(bias + scale * (1 - N.V)^power)
        _RimColor ("Rim Color", Color) = (0, 0, 0, 0)
        _RimTintBySaber ("Tint Rim By Saber Color", Float) = 0
        _RimBias ("Rim Bias", Float) = 0
        _RimScale ("Rim Scale", Float) = 0
        _RimPower ("Rim Power", Float) = 2
        _RimAlpha ("Rim Drives Alpha", Float) = 0

        // Refraction of the scene behind (URP Opaque Texture), replacing GrabPass
        _Refraction ("Refraction", Float) = 0
        _DistortionMap ("Distortion Map", 2D) = "gray" {}
        _DistortionStrength ("Distortion (screen UV)", Float) = 0
        _ProceduralNoise ("Procedural Distortion", Float) = 0
        _PanSpeed ("Distortion Scroll", Vector) = (0, 0, 0, 0)
        _SceneTint ("Scene Tint", Color) = (1, 1, 1, 1)
        _Cubemap ("Reflection Cubemap", Cube) = "black" {}
        _ReflectionStrength ("Reflection Strength", Float) = 0

        // Render state
        _AlphaTest ("Alpha Test", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _SrcBlend ("Src Blend", Float) = 1
        _DstBlend ("Dst Blend", Float) = 0
        _SrcBlendA ("Src Blend Alpha", Float) = 1
        _DstBlendA ("Dst Blend Alpha", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
        _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        // No LightMode tag: rendered like the legacy SRPDefaultUnlit passes that already draw in the game
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend], [_SrcBlendA] [_DstBlendA]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap); SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
            TEXTURE2D(_DistortionMap); SAMPLER(sampler_DistortionMap);
            TEXTURECUBE(_Cubemap); SAMPLER(sampler_Cubemap);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _DistortionMap_ST;
                half4 _AlbedoColor;
                half _UseVertexColor;
                half4 _Color;
                half _CustomColors;
                half _CustomColorsAlbedo;
                half _CustomColorsEmissive;
                half _Lit;
                float4 _LightDir;
                half4 _LightColor;
                half4 _AmbientLight;
                half _BumpScale;
                half _UseMetallicGlossMap;
                half _Metallic;
                half _Smoothness;
                half _OcclusionStrength;
                half4 _EmissionColor;
                half _Glow;
                half _GlowFromEmission;
                half4 _RimColor;
                half _RimTintBySaber;
                half _RimBias;
                half _RimScale;
                half _RimPower;
                half _RimAlpha;
                half _Refraction;
                float _DistortionStrength;
                half _ProceduralNoise;
                float4 _PanSpeed;
                half4 _SceneTint;
                half _ReflectionStrength;
                half _AlphaTest;
                half _Cutoff;
                half _SrcBlend;
                half _DstBlend;
                half _SrcBlendA;
                half _DstBlendA;
                half _ZWrite;
                half _Cull;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 tangentWS : TEXCOORD2;
                float3 viewDirWS : TEXCOORD3;
                float2 distortionUV : TEXCOORD4;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.distortionUV = TRANSFORM_TEX(input.uv, _DistortionMap) + _PanSpeed.xy * _Time.y;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.tangentWS = float4(TransformObjectToWorldDir(input.tangentOS.xyz), input.tangentOS.w * GetOddNegativeScale());
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                output.color = input.color;
                return output;
            }

            // Cheap value noise for shaders whose distortion was procedural (Surface Rain)
            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _AlbedoColor;
                albedo *= lerp(half4(1, 1, 1, 1), input.color, _UseVertexColor);
                albedo.rgb *= lerp(half3(1, 1, 1), _Color.rgb, _CustomColorsAlbedo);
                if (_AlphaTest > 0.5) clip(albedo.a - _Cutoff);

                // Normal (tangent-space map only when one is assigned; the default "bump" is flat)
                float3 normalWS = normalize(input.normalWS);
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                float3 bitangentWS = cross(normalWS, input.tangentWS.xyz) * input.tangentWS.w;
                normalWS = normalize(normalTS.x * input.tangentWS.xyz + normalTS.y * bitangentWS + normalTS.z * normalWS);
                float3 viewDirWS = normalize(input.viewDirWS);
                half ndv = saturate(abs(dot(normalWS, viewDirWS)));

                half metallic = _Metallic;
                half smoothness = _Smoothness;
                if (_UseMetallicGlossMap > 0.5)
                {
                    half4 mg = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                    metallic = mg.r;
                    smoothness *= mg.a;
                }
                half occlusion = lerp(1.0h, SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g, _OcclusionStrength);

                // Fake light: Lambert diffuse plus a Blinn-Phong highlight
                half3 color = albedo.rgb;
                if (_Lit > 0.5)
                {
                    float3 lightDir = normalize(_LightDir.xyz + float3(0, 0, 1e-5));
                    half ndl = saturate(dot(normalWS, lightDir));
                    half3 diffuse = albedo.rgb * (1.0h - metallic) * (_AmbientLight.rgb + _LightColor.rgb * ndl) * occlusion;
                    half specPower = exp2(10.0h * smoothness + 1.0h);
                    half ndh = saturate(dot(normalWS, normalize(lightDir + viewDirWS)));
                    half3 specColor = lerp(half3(0.04h, 0.04h, 0.04h), albedo.rgb, metallic);
                    half3 specular = specColor * _LightColor.rgb * pow(ndh, specPower) * smoothness * ndl;
                    // Metals mostly show their surroundings; give them the ambient tinted by the albedo
                    color = diffuse + specular + albedo.rgb * metallic * _AmbientLight.rgb * occlusion;
                }

                half3 emission = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;
                emission *= lerp(half3(1, 1, 1), _Color.rgb, _CustomColorsEmissive);
                color += emission;

                half alpha = albedo.a;

                // Refraction: the scene behind, offset by a distortion map (or procedural noise), under the surface
                if (_Refraction > 0.5)
                {
                    half2 offset = SAMPLE_TEXTURE2D(_DistortionMap, sampler_DistortionMap, input.distortionUV).rg * 2.0h - 1.0h;
                    if (_ProceduralNoise > 0.5)
                    {
                        float2 p = input.distortionUV * 8.0;
                        offset = half2(ValueNoise(p), ValueNoise(p + 17.3)) * 2.0h - 1.0h;
                    }
                    offset += normalTS.xy;
                    float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                    float depthScale = 1.0 / max(input.positionCS.w, 0.5);
                    half3 scene = SampleSceneColor(saturate(screenUV + offset * _DistortionStrength * depthScale)) * _SceneTint.rgb;
                    half3 reflection = SAMPLE_TEXTURECUBE(_Cubemap, sampler_Cubemap, reflect(-viewDirWS, normalWS)).rgb;
                    scene += reflection * _ReflectionStrength * (1.0h - ndv);
                    color = lerp(scene, color, alpha);
                    alpha = 1.0h;
                }

                half rim = saturate(_RimBias + _RimScale * pow(1.0h - ndv, _RimPower));
                color += _RimColor.rgb * lerp(half3(1, 1, 1), _Color.rgb, _RimTintBySaber) * rim;
                alpha = lerp(alpha, alpha * rim, _RimAlpha);

                // Opaque passes write the glow into alpha for the bloom; blended ones use alpha for blending
                half glow = _Glow * lerp(1.0h, saturate(max(emission.r, max(emission.g, emission.b))), _GlowFromEmission);
                half outAlpha = _DstBlend < 0.5 ? glow : alpha;
                return half4(color, saturate(outAlpha));
            }
            ENDHLSL
        }
    }
}
