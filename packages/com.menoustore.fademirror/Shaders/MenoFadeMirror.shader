Shader "Menou/World/Fade Mirror"
{
    Properties
    {
        _Opacity ("Opacity", Range(0, 1)) = 0.3
        [HideInInspector] _ReflectionTex0 ("", 2D) = "black" {}
        [HideInInspector] _ReflectionTex1 ("", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "UnityInstancing.cginc"

            sampler2D _ReflectionTex0;
            sampler2D _ReflectionTex1;
            half _Opacity;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 refl : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                // VRC supplies a separate texture per eye, not a packed stereo texture.
                o.refl = ComputeNonStereoScreenPos(o.pos);
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 reflection = unity_StereoEyeIndex == 0
                    ? tex2Dproj(_ReflectionTex0, UNITY_PROJ_COORD(i.refl))
                    : tex2Dproj(_ReflectionTex1, UNITY_PROJ_COORD(i.refl));
                // Full-scene mirrors use RGB even when the sky/background alpha is zero.
                return half4(reflection.rgb, saturate(_Opacity));
            }
            ENDCG
        }
    }
    Fallback Off
}
