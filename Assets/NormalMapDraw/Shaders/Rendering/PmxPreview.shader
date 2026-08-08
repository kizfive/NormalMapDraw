Shader "NormalMapDraw/PmxPreview"
{
    Properties
    {
        _BaseMap("Base Map", 2D) = "white" {}
        _BumpMap("Normal Map", 2D) = "bump" {}
        _HeightMap("Height Map", 2D) = "gray" {}
        _SphereMap("SPH/SPA/SubTex", 2D) = "white" {}
        _ToonMap("Toon Ramp", 2D) = "white" {}
        _BaseColor("Diffuse", Color) = (1,1,1,1)
        _SpecColor("Specular", Color) = (0,0,0,1)
        _AmbientColor("Ambient", Color) = (0,0,0,1)
        _Shininess("Shininess", Float) = 1
        _Roughness("Roughness", Range(0,1)) = 0.5
        _Metallic("Metallic", Range(0,1)) = 0
        [HideInInspector] _BumpScale("Bump Scale", Float) = 1
        _NormalStrength("Normal Strength", Float) = 1
        _SphereStrength("Sphere Strength", Float) = 1
        _Exposure("Exposure", Float) = 0
        [HideInInspector] _PreviewMode("Preview Mode", Float) = 0
        [HideInInspector] _SphereMode("Sphere Mode", Float) = 0
        [HideInInspector] _Surface("Surface", Float) = 0
        [HideInInspector] _SrcBlend("Source Blend", Float) = 1
        [HideInInspector] _DstBlend("Destination Blend", Float) = 0
        [HideInInspector] _ZWrite("Z Write", Float) = 1
        [HideInInspector] _Cull("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma shader_feature_local_fragment _ _NMD_SPHERE_MULTIPLY _NMD_SPHERE_ADD _NMD_SPHERE_SUBTEX
            #pragma shader_feature_local_fragment _ _NMD_PREVIEW_MODE_UNLIT _NMD_PREVIEW_MODE_CLAY _NMD_PREVIEW_MODE_NORMAL_RGB _NMD_PREVIEW_MODE_HEIGHT _NMD_PREVIEW_MODE_UV_WIREFRAME
            #pragma shader_feature_local_fragment _ _NMD_DOUBLE_SIDED
            #pragma shader_feature_local_fragment _ _SURFACE_TYPE_TRANSPARENT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../Shared/NormalMapDrawCommon.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_HeightMap); SAMPLER(sampler_HeightMap);
            TEXTURE2D(_SphereMap); SAMPLER(sampler_SphereMap);
            TEXTURE2D(_ToonMap); SAMPLER(sampler_ToonMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _SpecColor;
                half4 _AmbientColor;
                half _Shininess;
                half _Roughness;
                half _Metallic;
                half _BumpScale;
                half _NormalStrength;
                half _SphereStrength;
                half _Exposure;
                half _PreviewMode;
                half _SphereMode;
                half _Surface;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float2 uv0 : TEXCOORD3;
                float4 uv1 : TEXCOORD4;
                float4 shadowCoord : TEXCOORD5;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normals = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = normals.normalWS;
                output.tangentWS = half4(normals.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv0 = TRANSFORM_TEX(input.uv0, _BaseMap);
                output.uv1 = input.uv1;
                output.shadowCoord = GetShadowCoord(positions);
                return output;
            }

            half3 ResolveNormal(Varyings input, bool frontFace)
            {
                half3 geometric = normalize(input.normalWS);
                #if defined(_NMD_DOUBLE_SIDED)
                    geometric *= frontFace ? 1.0h : -1.0h;
                #endif
                half3 tangent = normalize(input.tangentWS.xyz);
                half3 bitangent = normalize(cross(geometric, tangent) * input.tangentWS.w);
                half3 tangentNormal = NmdDecodeNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv0).xyz, 0.0);
                tangentNormal.xy *= max(_NormalStrength, 0.0h);
                tangentNormal = normalize(tangentNormal);
                return normalize(mul(tangentNormal, half3x3(tangent, bitangent, geometric)));
            }

            half3 EvaluateLight(half3 albedo, half3 normalWS, half3 viewDirection, Light light)
            {
                half3 lightDirection = normalize(light.direction);
                half3 halfDirection = normalize(lightDirection + viewDirection);
                half ndotl = saturate(dot(normalWS, lightDirection));
                half ndotv = max(saturate(dot(normalWS, viewDirection)), 1e-4h);
                half ndoth = saturate(dot(normalWS, halfDirection));
                half vdoth = saturate(dot(viewDirection, halfDirection));
                half roughness = max(_Roughness, 0.045h);
                half alpha = roughness * roughness;
                half alpha2 = alpha * alpha;
                half denominator = ndoth * ndoth * (alpha2 - 1.0h) + 1.0h;
                half distribution = alpha2 / max(PI * denominator * denominator, 1e-4h);
                half k = (roughness + 1.0h) * (roughness + 1.0h) * 0.125h;
                half geometryV = ndotv / lerp(ndotv, 1.0h, k);
                half geometryL = ndotl / lerp(ndotl, 1.0h, k);
                half3 dielectricF0 = max(_SpecColor.rgb, 0.04h.xxx);
                half3 f0 = lerp(dielectricF0, albedo, saturate(_Metallic));
                half3 fresnel = f0 + (1.0h - f0) * pow(1.0h - vdoth, 5.0h);
                half3 specular = distribution * geometryV * geometryL * fresnel / max(4.0h * ndotv * max(ndotl, 1e-4h), 1e-4h);
                half3 diffuse = (1.0h - fresnel) * (1.0h - saturate(_Metallic)) * albedo / PI;
                return (diffuse + specular) * light.color * (light.distanceAttenuation * light.shadowAttenuation * ndotl);
            }

            half UvGrid(float2 uv)
            {
                float2 scaled = uv * 16.0;
                float2 edge = abs(frac(scaled) - 0.5) / max(fwidth(scaled), 1e-5);
                return 1.0h - saturate(min(edge.x, edge.y));
            }

            half4 Frag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                bool frontFace = IS_FRONT_VFACE(face, true, false);
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv0) * _BaseColor;
                half3 normalWS = ResolveNormal(input, frontFace);

                #if defined(_NMD_PREVIEW_MODE_UNLIT)
                    return half4(baseSample.rgb, baseSample.a);
                #elif defined(_NMD_PREVIEW_MODE_NORMAL_RGB)
                    half3 viewNormal = TransformWorldToViewDir(normalWS, true);
                    return half4(viewNormal * 0.5h + 0.5h, 1.0h);
                #elif defined(_NMD_PREVIEW_MODE_HEIGHT)
                    half height = SAMPLE_TEXTURE2D(_HeightMap, sampler_HeightMap, input.uv0).r + 0.5h;
                    return half4(height.xxx, 1.0h);
                #elif defined(_NMD_PREVIEW_MODE_UV_WIREFRAME)
                    half line = UvGrid(input.uv0);
                    return half4(lerp(0.08h.xxx, half3(0.1h, 0.85h, 1.0h), line), 1.0h);
                #endif

                half3 albedo = baseSample.rgb;
                #if defined(_NMD_PREVIEW_MODE_CLAY)
                    albedo = 0.55h.xxx;
                #endif

                half3 viewDirection = SafeNormalize(GetWorldSpaceViewDir(input.positionWS));
                Light mainLight = GetMainLight(input.shadowCoord);
                half3 color = EvaluateLight(albedo, normalWS, viewDirection, mainLight);
                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light light = GetAdditionalLight(lightIndex, input.positionWS);
                        color += EvaluateLight(albedo, normalWS, viewDirection, light);
                    LIGHT_LOOP_END
                #endif
                color += (SampleSH(normalWS) * albedo + _AmbientColor.rgb * albedo) * (1.0h - saturate(_Metallic));
                half toonCoordinate = saturate(dot(normalWS, normalize(mainLight.direction)) * 0.5h + 0.5h);
                color *= SAMPLE_TEXTURE2D(_ToonMap, sampler_ToonMap, half2(0.5h, toonCoordinate)).rgb;

                #if defined(_NMD_SPHERE_SUBTEX)
                    half3 sphere = SAMPLE_TEXTURE2D(_SphereMap, sampler_SphereMap, input.uv1.xy).rgb;
                    color *= lerp(1.0h.xxx, sphere, saturate(_SphereStrength));
                #elif defined(_NMD_SPHERE_MULTIPLY) || defined(_NMD_SPHERE_ADD)
                    half3 viewNormal = TransformWorldToViewDir(normalWS, true);
                    half2 sphereUv = NmdSphereUvFromViewNormal(viewNormal);
                    half3 sphere = SAMPLE_TEXTURE2D(_SphereMap, sampler_SphereMap, sphereUv).rgb;
                    color = NmdApplySphereTexture(color, sphere, _SphereMode, _SphereStrength);
                #endif

                color *= exp2(_Exposure);
                return half4(color, baseSample.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
