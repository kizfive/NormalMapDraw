Shader "Hidden/NormalMapDraw/UvSurfaceBake"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionOS : TEXCOORD0; float3 normalOS : TEXCOORD1; };
            struct Output { float4 position : SV_Target0; float4 normal : SV_Target1; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = float4(input.uv * 2.0 - 1.0, 0.5, 1.0);
                output.positionOS = input.positionOS.xyz;
                output.normalOS = input.normalOS;
                return output;
            }

            Output Frag(Varyings input)
            {
                Output output;
                output.position = float4(input.positionOS, 1.0);
                output.normal = float4(normalize(input.normalOS), 1.0);
                return output;
            }
            ENDHLSL
        }
    }
}
