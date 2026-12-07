/*Shader "Custom/VertexColorAlphaFlow"
{
    Properties
    {
        _FlowSpeed ("Flow Speed", Range(0, 10)) = 1
        _FlowScale ("Flow Scale", Range(0, 10)) = 2
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        LOD 100

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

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
                float4 color  : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float4 color : COLOR;
                float3 worldPos : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // User properties
            float _FlowSpeed;
            float _FlowScale;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Base vertex color
                fixed4 col = i.color;

                // Flowing pattern: based on world position and time
                float flow = sin((i.worldPos.x + i.worldPos.y + _Time.y * _FlowSpeed) * _FlowScale);

                // Apply flow to color (brighten RGB but preserve alpha)
                float flowFactor = saturate(flow * 0.5 + 0.5);
                col.rgb *= (1 + flowFactor);

                return col;
            }
            ENDCG
        }
    }
}*/

Shader "Custom/VertexColorAlphaFlow"
{
    Properties
    {
        _FlowSpeed ("Flow Speed", Range(0, 10)) = 1
        _FlowScale ("Flow Scale", Range(0, 10)) = 2
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        LOD 100

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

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
                float4 color  : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float4 color : COLOR;
                float3 worldPos : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // User properties
            float _FlowSpeed;
            float _FlowScale;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 col = i.color;

                // Use constant flow speed from inspector
                float flow = sin((i.worldPos.x + i.worldPos.y + _Time.y * _FlowSpeed) * _FlowScale);

                // Convert flow to 0..1
                float flowFactor = saturate(flow * 0.5 + 0.5);

                // Apply flow to RGB
                col.rgb *= (1 + flowFactor);

                // Preserve alpha
                col.a = i.color.a;

                return col;
            }
            ENDCG
        }
    }
}


