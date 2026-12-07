// "Invisible" Unity Occlusion Shader. Useful for AR, Masking, etc

Shader "Custom/DepthMaskAlpha"
{
    Properties
    {
        _Color ("Color (with alpha)", Color) = (1,1,1,1)
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Transparent" }
        LOD 200

        Cull Off
        ZWrite On
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _UNITY_SINGLE_PASS_STEREO
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Standard vertex transform
                o.pos = UnityObjectToClipPos(v.vertex);

                // Stereo correction for single-pass VR
                #ifdef UNITY_SINGLE_PASS_STEREO
                    o.pos = UnityStereoTransformScreenSpace(o.pos);
                #endif

                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Always write depth (ZWrite On)
                // Return the same color and alpha provided by the script/LineRenderer
                return _Color;
            }
            ENDCG
        }
    }

    FallBack Off
}