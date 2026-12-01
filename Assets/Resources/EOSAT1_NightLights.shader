// EOSAT1 (1 Dec 2026): city lights on the night side of the Earth. Drawn on a copy of the Earth's mesh just above
// the surface, added on top, faded in across the day/night line from the Sun direction that
// NightLights.cs sets every frame (_EosatSunDir, world axes, towards the Sun); the night side is also darkened (_NightDarkness). The texture is NASA's Black Marble
// (Assets/Resources/EarthNight.jpg); its dark land is cut off so only the lights add.
Shader "EOSAT1/NightLights"
{
    Properties
    {
        _MainTex ("Night lights (Black Marble)", 2D) = "black" {}
        _Tint ("Light colour", Color) = (1, 0.82, 0.55, 1)
        _Intensity ("Brightness", Float) = 1.6
        _Floor ("Cut-off (dark land)", Range(0, 0.5)) = 0.08
        _NightDarkness ("Night side darkness", Range(0, 1)) = 0.6
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+1" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "NightLights"
            Tags { "LightMode" = "UniversalForward" }
            Blend One SrcAlpha          // result = lights + what is behind x alpha: alpha below 1 darkens the night side
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Tint;
                float _Intensity;
                float _Floor;
                float _NightDarkness;
            CBUFFER_END
            float4 _EosatSunDir;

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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.uv = TRANSFORM_TEX(i.uv, _MainTex);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float d = dot(normalize(i.normalWS), normalize(_EosatSunDir.xyz));
                float night = saturate((0.05 - d) / 0.25);            // 0 in daylight, 1 a little past the terminator
                half3 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                half lum = dot(t, half3(0.3, 0.59, 0.11));
                half v = saturate((lum - _Floor) / (1.0 - _Floor));
                half3 c = _Tint.rgb * sqrt(v) * _Intensity * night;     // sqrt: small towns show too, not only big cities
                return half4(c, 1.0 - _NightDarkness * night);
            }
            ENDHLSL
        }
    }
}
