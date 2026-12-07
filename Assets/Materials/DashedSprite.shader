/*Shader "Custom/DashedSprite"
{
    Properties
    {
        [PerRendererData]_MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _DashLength("Dash Length", Range(0,1)) = 0.5
        _Smoothness("Smooth Edge", Range(0.0, 0.2)) = 0.05
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float2 texcoord : TEXCOORD0;
                fixed4 color    : COLOR;
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                float2 uv       : TEXCOORD0;
                fixed4 color    : COLOR;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _DashLength;
            float _Smoothness;

            v2f vert (appdata_t IN)
            {
                v2f OUT;
                OUT.vertex = UnityObjectToClipPos(IN.vertex);
                OUT.uv = TRANSFORM_TEX(IN.texcoord, _MainTex);
                OUT.color = IN.color * _Color; // combine vertex color (LineRenderer start/end colors) with tint
                return OUT;
            }

            fixed4 frag (v2f IN) : SV_Target
            {
                // Sample base texture AND apply vertex color tint (preserves the LineRenderer color + alpha)
                fixed4 texCol = tex2D(_MainTex, IN.uv) * IN.color;

                // Compute position inside the dash cycle (frac of scaled UV.x)
                float dashPos = frac(IN.uv.x);

                // Smooth mask: 1 inside the dash portion (dashPos <= _DashLength), 0 outside.
                float smooth = max(_Smoothness, 1e-5);
                float mask = 1.0 - smoothstep(_DashLength - smooth, _DashLength, dashPos);
                mask = saturate(mask);

                // Apply mask to both color and alpha, preserving the vertex color contribution
                texCol.rgb *= mask;
                texCol.a *= mask;

                return texCol;
            }
            ENDCG
        }
    }
}*/

Shader "Custom/DashedSprite"
{
    Properties
    {
        [PerRendererData]_MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _DashLength("Dash Length", Range(0,1)) = 0.5
        _Smoothness("Smooth Edge", Range(0.0, 0.2)) = 0.05
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _UNITY_SINGLE_PASS_STEREO

            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float2 texcoord : TEXCOORD0;
                fixed4 color    : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                float2 uv       : TEXCOORD0;
                fixed4 color    : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _DashLength;
            float _Smoothness;

            v2f vert (appdata_t IN)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_OUTPUT(v2f, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.vertex = UnityObjectToClipPos(IN.vertex);

                #ifdef UNITY_SINGLE_PASS_STEREO
                    OUT.vertex = UnityStereoTransformScreenSpace(OUT.vertex);
                #endif

                OUT.uv = TRANSFORM_TEX(IN.texcoord, _MainTex);
                OUT.color = IN.color * _Color; // combine vertex color with tint
                return OUT;
            }

            fixed4 frag (v2f IN) : SV_Target
            {
                // Sample base texture AND apply vertex color tint
                fixed4 texCol = tex2D(_MainTex, IN.uv) * IN.color;

                // Compute position inside the dash cycle
                float dashPos = frac(IN.uv.x);

                // Smooth mask for dashes
                float smooth = max(_Smoothness, 1e-5);
                float mask = 1.0 - smoothstep(_DashLength - smooth, _DashLength, dashPos);
                mask = saturate(mask);

                // Apply mask to color and alpha
                texCol.rgb *= mask;
                texCol.a *= mask;

                return texCol;
            }
            ENDCG
        }
    }
}
